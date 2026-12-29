// HTTP API over the particle data folder. Used by the standalone server (server/index.mjs)
// and mounted into the Vite dev server (vite.config.ts).
//
//   GET    /api/state                 every document (raw text + hash) and texture
//   PUT    /api/doc                   { path, text, baseHash } write a document
//   DELETE /api/doc                   { path, baseHash } delete an effect file
//   GET    /api/texture/<path>        PNG bytes (path is relative to textures/)
//   PUT    /api/texture/<name>.png    raw PNG body; ?overwrite=1 to replace
//   DELETE /api/texture/<path>        delete a PNG
//   GET    /api/events                server-sent events: "change" when files change on disk,
//                                     "game" when the running client's status changes
//   GET    /api/game                  the running client's status (see ParticleEditorLink.cs)
//   POST   /api/game/command          { action: play|stop|fire|hide, effect?, height?, binding?, tiles?,
//                                       hidden?: ["effect/emitter"], hiddenLights?: ["effect"] }
//
// Writes are guarded by baseHash: the hash the client last saw (null for "must not exist").
// When the file changed in between, the server answers 409 with the current text and hash,
// so edits made in a text editor (or another tab) are never silently overwritten.
//
// The server binds to 127.0.0.1. Requests must carry a localhost Host header (blocks DNS
// rebinding) and writes need a JSON or PNG content type, which a cross-site page cannot send
// without a CORS preflight that this API never approves.

import { mkdirSync, promises as fs, watch } from 'node:fs';
import { relative, sep } from 'node:path';
import {
  MAX_JSON_BYTES,
  MAX_PNG_BYTES,
  MAX_TEXTURE_SIZE,
  hashOf,
  inside,
  isValidName,
  pngSize,
  readIfExists,
  writeAtomic
} from './files.mjs';

class HttpError extends Error {
  constructor(status, message, body) {
    super(message);
    this.status = status;
    this.body = body;
  }
}

/** Folder shared with the game client (ParticleEditorLink.cs); ignored by data listings. */
export const LINK_FOLDER = '.editor';
const GAME_STALE_MS = 5000;

const LOCAL_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]', '::1']);

export function isLocalHost(host) {
  if (!host) {
    return false;
  }

  const name = host.startsWith('[') ? host.slice(0, host.indexOf(']') + 1) : host.split(':')[0];

  return LOCAL_HOSTS.has(name.toLowerCase());
}

/** Splits a document path like "effects/spells/fire.json" and checks every segment. */
export function classifyDocPath(path) {
  if (typeof path !== 'string') {
    return null;
  }

  if (path === 'config.json') {
    return { kind: 'config', id: 'config' };
  }

  if (path === 'bindings.json') {
    return { kind: 'bindings', id: 'bindings' };
  }

  const parts = path.split('/');

  if (parts.length < 2 || parts.length > 4 || parts[0] !== 'effects') {
    return null;
  }

  const file = parts[parts.length - 1];

  if (!file.toLowerCase().endsWith('.json')) {
    return null;
  }

  const id = file.slice(0, -5);

  if (!isValidName(id) || !parts.slice(1, -1).every(isValidName)) {
    return null;
  }

  return { kind: 'effect', id };
}

function texturePathOk(path) {
  const parts = path.split('/');

  return (
    parts.length >= 1 &&
    parts.length <= 3 &&
    parts[parts.length - 1].toLowerCase().endsWith('.png') &&
    parts.every((p, i) => isValidName(i === parts.length - 1 ? p.slice(0, -4) : p))
  );
}

async function walk(root, dir, ext, out) {
  let entries;

  try {
    entries = await fs.readdir(dir, { withFileTypes: true });
  } catch (err) {
    if (err.code === 'ENOENT') {
      return out;
    }

    throw err;
  }

  for (const entry of entries) {
    if (entry.name.startsWith('.')) {
      continue;
    }

    const full = inside(dir, entry.name);

    if (entry.isDirectory()) {
      await walk(root, full, ext, out);
    } else if (entry.isFile() && entry.name.toLowerCase().endsWith(ext)) {
      out.push(relative(root, full).split(sep).join('/'));
    }
  }

  return out;
}

async function readBody(req, limit) {
  const chunks = [];
  let size = 0;

  for await (const chunk of req) {
    size += chunk.length;

    if (size > limit) {
      throw new HttpError(413, `body larger than ${limit} bytes`);
    }

    chunks.push(chunk);
  }

  return Buffer.concat(chunks);
}

async function readJson(req) {
  requireType(req, 'application/json');

  try {
    return JSON.parse((await readBody(req, MAX_JSON_BYTES * 2)).toString('utf8'));
  } catch (err) {
    if (err instanceof HttpError) {
      throw err;
    }

    throw new HttpError(400, 'body is not JSON');
  }
}

function requireType(req, type) {
  const actual = (req.headers['content-type'] || '').split(';')[0].trim().toLowerCase();

  if (actual !== type) {
    throw new HttpError(415, `expected content-type ${type}`);
  }
}

function send(res, status, body) {
  const text = JSON.stringify(body);
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff'
  });
  res.end(text);
}

export function createApi({ dataDir, log = () => {} }) {
  const root = inside(dataDir);
  const clients = new Set();
  let watcher = null;
  let timer = null;
  let changeSeq = 0;
  let gameTimer = null;
  let gamePoll = null;
  let lastGame = '';
  let commandSeq = 0;

  // The client only starts its heartbeat once this folder exists.
  try {
    mkdirSync(inside(root, LINK_FOLDER), { recursive: true });
  } catch (err) {
    log(`cannot create ${LINK_FOLDER}: ${err.message}`);
  }

  async function gameStatus() {
    const bytes = await readIfExists(inside(root, LINK_FOLDER, 'client.json'));
    let s = null;

    try {
      s = bytes ? JSON.parse(bytes.toString('utf8')) : null;
    } catch {
      // half-written; the next heartbeat fixes it
    }

    if (!s || typeof s !== 'object') {
      return { connected: false };
    }

    return {
      connected: Date.now() - Number(s.time ?? 0) < GAME_STALE_MS,
      pid: s.pid ?? null,
      inGame: !!s.inGame,
      player: s.player ?? null,
      version: s.version ?? 0,
      effects: s.effects ?? 0,
      warnings: s.warnings ?? 0,
      particles: s.particles ?? 0,
      buffs: Array.isArray(s.buffs) ? s.buffs.filter((b) => typeof b === 'string').slice(0, 256) : [],
      detectedBuffs: Array.isArray(s.detectedBuffs) ? s.detectedBuffs.filter((b) => typeof b === 'string').slice(0, 16) : [],
      ack: s.ack ?? null
    };
  }

  /** Sends the game status to every browser when it differs from the last one sent. */
  async function pushGame(force = false) {
    const status = await gameStatus();
    // Particle counts change every heartbeat; only connection, player and acks matter here.
    const key = JSON.stringify({ ...status, particles: undefined });

    if (!force && key === lastGame) {
      return;
    }

    lastGame = key;

    for (const res of clients) {
      res.write(`event: game\ndata: ${JSON.stringify(status)}\n\n`);
    }
  }

  function scheduleGame() {
    clearTimeout(gameTimer);
    gameTimer = setTimeout(() => void pushGame(), 30);
  }

  function notify() {
    clearTimeout(timer);
    timer = setTimeout(() => {
      changeSeq++;

      for (const res of clients) {
        res.write(`event: change\ndata: ${changeSeq}\n\n`);
      }
    }, 150);
  }

  function startWatching() {
    if (watcher) {
      return;
    }

    try {
      watcher = watch(root, { recursive: true }, (_event, name) => {
        const rel = String(name ?? '').replace(/\\/g, '/');

        if (rel === LINK_FOLDER || rel.startsWith(LINK_FOLDER + '/')) {
          if (rel === `${LINK_FOLDER}/client.json`) {
            scheduleGame();
          }

          return;
        }

        // Our own temp files appear and vanish on every save; the rename that follows is
        // reported under the real name.
        if (name && /(^|[\\/])\.[^\\/]*\.tmp$/.test(name)) {
          return;
        }

        notify();
      });
      watcher.on('error', (err) => log(`watch error: ${err.message}`));
    } catch (err) {
      log(`cannot watch ${root}: ${err.message}`);
    }
  }

  async function state() {
    const docs = [];
    const paths = ['config.json', 'bindings.json', ...(await walk(root, inside(root, 'effects'), '.json', [])).sort()];

    for (const path of paths) {
      const info = classifyDocPath(path);

      if (!info) {
        continue;
      }

      const bytes = await readIfExists(inside(root, path));

      if (bytes === null) {
        continue;
      }

      docs.push({ path, kind: info.kind, id: info.id, text: bytes.toString('utf8').replace(/^\uFEFF/, ''), hash: hashOf(bytes) });
    }

    const textures = [];

    for (const path of (await walk(root, inside(root, 'textures'), '.png', [])).sort()) {
      const bytes = await readIfExists(inside(root, path));

      if (bytes === null) {
        continue;
      }

      const size = pngSize(bytes);
      const file = path.split('/').pop();
      textures.push({
        path,
        name: file.slice(0, -4),
        width: size?.width ?? 0,
        height: size?.height ?? 0,
        bytes: bytes.length,
        hash: hashOf(bytes)
      });
    }

    return { dir: root, docs, textures };
  }

  async function putDoc(req, res) {
    const { path, text, baseHash } = await readJson(req);
    const info = classifyDocPath(path);

    if (!info) {
      throw new HttpError(400, `'${path}' is not a config, bindings or effects/*.json path`);
    }

    if (typeof text !== 'string') {
      throw new HttpError(400, 'text must be a string');
    }

    const bytes = Buffer.from(text, 'utf8');

    if (bytes.length > MAX_JSON_BYTES) {
      throw new HttpError(413, 'document is larger than 1 MB');
    }

    const full = inside(root, path);

    if (info.kind === 'effect' && baseHash == null) {
      // A new effect must not share an id with an existing one in another folder: the game
      // would load only one of them.
      const existing = (await walk(root, inside(root, 'effects'), '.json', [])).find(
        (p) => p !== path && classifyDocPath(p)?.id.toLowerCase() === info.id.toLowerCase()
      );

      if (existing) {
        throw new HttpError(409, `an effect named '${info.id}' already exists (${existing})`, { path: existing });
      }
    }

    const current = await readIfExists(full);
    const currentHash = current === null ? null : hashOf(current);

    if ((baseHash ?? null) !== currentHash) {
      throw new HttpError(409, `${path} changed on disk`, {
        conflict: true,
        path,
        text: current === null ? null : current.toString('utf8'),
        hash: currentHash
      });
    }

    await writeAtomic(full, bytes);
    log(`saved ${path}`);

    return send(res, 200, { path, hash: hashOf(bytes) });
  }

  async function deleteDoc(req, res) {
    const { path, baseHash } = await readJson(req);
    const info = classifyDocPath(path);

    if (!info || info.kind !== 'effect') {
      throw new HttpError(400, 'only effect files can be deleted');
    }

    const full = inside(root, path);
    const current = await readIfExists(full);

    if (current === null) {
      return send(res, 200, { path, deleted: false });
    }

    if (baseHash !== hashOf(current)) {
      throw new HttpError(409, `${path} changed on disk`, {
        conflict: true,
        path,
        text: current.toString('utf8'),
        hash: hashOf(current)
      });
    }

    await fs.rm(full);
    log(`deleted ${path}`);

    return send(res, 200, { path, deleted: true });
  }

  async function getTexture(res, rel) {
    if (!texturePathOk(rel)) {
      throw new HttpError(400, 'bad texture path');
    }

    const bytes = await readIfExists(inside(root, 'textures', rel));

    if (bytes === null) {
      throw new HttpError(404, 'no such texture');
    }

    res.writeHead(200, {
      'Content-Type': 'image/png',
      'Cache-Control': 'no-cache',
      ETag: `"${hashOf(bytes)}"`,
      'X-Content-Type-Options': 'nosniff'
    });
    res.end(bytes);
  }

  async function putTexture(req, res, rel, overwrite) {
    if (!texturePathOk(rel) || rel.includes('/')) {
      throw new HttpError(400, 'texture names may use letters, digits, _ - . and must end in .png');
    }

    requireType(req, 'image/png');
    const bytes = await readBody(req, MAX_PNG_BYTES);
    const size = pngSize(bytes);

    if (!size) {
      throw new HttpError(400, 'not a PNG file');
    }

    if (size.width < 1 || size.height < 1 || size.width > MAX_TEXTURE_SIZE || size.height > MAX_TEXTURE_SIZE) {
      throw new HttpError(400, `${size.width}x${size.height} is outside 1..${MAX_TEXTURE_SIZE} pixels`);
    }

    const full = inside(root, 'textures', rel);

    if (!overwrite && (await readIfExists(full)) !== null) {
      throw new HttpError(409, `textures/${rel} already exists`, { exists: true });
    }

    await writeAtomic(full, bytes);
    log(`saved textures/${rel}`);

    return send(res, 200, { path: `textures/${rel}`, width: size.width, height: size.height });
  }

  async function deleteTexture(req, res, rel) {
    requireType(req, 'application/json');

    if (!texturePathOk(rel)) {
      throw new HttpError(400, 'bad texture path');
    }

    await fs.rm(inside(root, 'textures', rel), { force: true });
    log(`deleted textures/${rel}`);

    return send(res, 200, { path: `textures/${rel}`, deleted: true });
  }

  const MAX_HIDDEN = 2048;

  async function command(req, res) {
    const body = await readJson(req);
    const action = String(body.action ?? '');
    const cmd = { action };

    if (action === 'play') {
      if (!isValidName(body.effect)) {
        throw new HttpError(400, 'effect must be an effect id');
      }

      cmd.effect = body.effect;

      if (body.height !== undefined && body.height !== null) {
        const h = Number(body.height);

        if (!Number.isFinite(h) || Math.abs(h) > 200) {
          throw new HttpError(400, 'height must be a number between -200 and 200');
        }

        cmd.height = h;
      }
    } else if (action === 'fire') {
      if (typeof body.binding !== 'string' || !body.binding.trim() || body.binding.length > 128) {
        throw new HttpError(400, 'binding must be a binding name');
      }

      cmd.binding = body.binding.trim();

      if (body.tiles !== undefined && body.tiles !== null) {
        const t = Number(body.tiles);

        if (!Number.isInteger(t) || t < 1 || t > 18) {
          throw new HttpError(400, 'tiles must be a whole number from 1 to 18');
        }

        cmd.tiles = t;
      }
    } else if (action !== 'stop' && action !== 'hide') {
      throw new HttpError(400, 'action must be play, stop, fire or hide');
    }

    // The editor's hidden emitters and lights ride along on any command (see ParticleEditorLink.cs).
    for (const key of ['hidden', 'hiddenLights']) {
      const list = body[key];

      if (list === undefined || list === null) {
        continue;
      }

      if (!Array.isArray(list) || list.length > MAX_HIDDEN || !list.every((s) => typeof s === 'string' && s.length > 0 && s.length <= 300)) {
        throw new HttpError(400, `${key} must be a list of up to ${MAX_HIDDEN} names`);
      }

      cmd[key] = list;
    }

    commandSeq = Math.max(Date.now(), commandSeq + 1);
    const file = { seq: commandSeq, time: Date.now(), ...cmd };
    await writeAtomic(inside(root, LINK_FOLDER, 'command.json'), Buffer.from(JSON.stringify(file)));

    return send(res, 200, { seq: commandSeq, game: await gameStatus() });
  }

  function events(req, res) {
    startWatching();

    // Notice when the client stops sending heartbeats.
    gamePoll ??= setInterval(() => void pushGame(), 1000);
    res.writeHead(200, {
      'Content-Type': 'text/event-stream',
      'Cache-Control': 'no-store',
      Connection: 'keep-alive'
    });
    res.write(`retry: 1000\nevent: hello\ndata: ${changeSeq}\n\n`);
    clients.add(res);
    void gameStatus().then((status) => res.write(`event: game\ndata: ${JSON.stringify(status)}\n\n`));

    const ping = setInterval(() => res.write(': ping\n\n'), 25000);
    req.on('close', () => {
      clearInterval(ping);
      clients.delete(res);

      if (clients.size === 0) {
        clearInterval(gamePoll);
        gamePoll = null;
      }
    });
  }

  /** Handles /api/* requests; resolves to false for anything else so the caller can serve it. */
  async function handle(req, res) {
    const url = new URL(req.url, 'http://localhost');

    if (!url.pathname.startsWith('/api/')) {
      return false;
    }

    try {
      if (!isLocalHost(req.headers.host)) {
        throw new HttpError(403, 'the editor only answers requests addressed to localhost');
      }

      const origin = req.headers.origin;

      if (origin && origin !== 'null') {
        let originHost = null;

        try {
          originHost = new URL(origin).host;
        } catch {
          // falls through to the refusal below
        }

        if (!isLocalHost(originHost)) {
          throw new HttpError(403, 'cross-site request refused');
        }
      }

      const method = req.method;
      const path = url.pathname;

      if (method === 'GET' && path === '/api/state') {
        send(res, 200, await state());
      } else if (method === 'GET' && path === '/api/events') {
        events(req, res);
      } else if (method === 'GET' && path === '/api/game') {
        send(res, 200, await gameStatus());
      } else if (method === 'POST' && path === '/api/game/command') {
        await command(req, res);
      } else if (method === 'PUT' && path === '/api/doc') {
        await putDoc(req, res);
      } else if (method === 'DELETE' && path === '/api/doc') {
        await deleteDoc(req, res);
      } else if (path.startsWith('/api/texture/')) {
        const rel = decodeURIComponent(path.slice('/api/texture/'.length));

        if (method === 'GET') {
          await getTexture(res, rel);
        } else if (method === 'PUT') {
          await putTexture(req, res, rel, url.searchParams.get('overwrite') === '1');
        } else if (method === 'DELETE') {
          await deleteTexture(req, res, rel);
        } else {
          throw new HttpError(405, 'method not allowed');
        }
      } else {
        throw new HttpError(404, 'not found');
      }
    } catch (err) {
      if (err instanceof HttpError) {
        send(res, err.status, { error: err.message, ...(err.body || {}) });
      } else {
        log(`error: ${err.stack || err.message}`);
        send(res, 500, { error: err.message });
      }
    }

    return true;
  }

  function close() {
    clearTimeout(timer);
    clearTimeout(gameTimer);
    clearInterval(gamePoll);
    gamePoll = null;
    watcher?.close();
    watcher = null;

    for (const res of clients) {
      res.end();
    }

    clients.clear();
  }

  return { handle, close, root };
}
