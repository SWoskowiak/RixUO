// HTTP API over Data/Weather/biomes.json. Used by the standalone server (server/index.mjs)
// and mounted into the Vite dev server (vite.config.ts).
//
//   GET /api/doc      { file, text, hash }; text and hash are null when there is no file
//   PUT /api/doc      { text, baseHash } write it; 409 with the current text and hash when the
//                     file is not the one baseHash names, so other edits are never overwritten
//   GET /api/events   server-sent events: "change" when the file changes on disk
//
// Only for this computer: the Host (and Origin) must be localhost, which blocks other websites
// and DNS rebinding, and writes need a JSON content type.

import { mkdirSync, watch } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { isLocalHost } from '../../particle-editor/server/api.mjs';
import { MAX_JSON_BYTES, hashOf, inside, readIfExists, writeAtomic } from '../../particle-editor/server/files.mjs';

const FILE = 'biomes.json';

export function defaultDataDir() {
  const here = dirname(fileURLToPath(import.meta.url));

  return process.env.RIXUO_WEATHER_DIR || resolve(here, '..', '..', '..', 'src', 'ClassicUO.Client', 'Data', 'Weather');
}

function send(res, status, body) {
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
    'X-Content-Type-Options': 'nosniff'
  });
  res.end(JSON.stringify(body));
}

function localOrigin(origin) {
  try {
    return !origin || isLocalHost(new URL(origin).host);
  } catch {
    return false;
  }
}

async function readBody(req) {
  const chunks = [];
  let size = 0;

  for await (const chunk of req) {
    size += chunk.length;

    if (size > MAX_JSON_BYTES * 2) {
      return null;
    }

    chunks.push(chunk);
  }

  return Buffer.concat(chunks).toString('utf8');
}

export function createApi({ dataDir, log = () => {} }) {
  const root = inside(dataDir);
  const file = inside(root, FILE);
  const clients = new Set();
  let timer = null;

  let watcher = null;

  function startWatching() {
    mkdirSync(root, { recursive: true });
    watcher = watch(root, (_event, name) => {
      if (name && name !== FILE) {
        return;
      }

      clearTimeout(timer);
      timer = setTimeout(() => {
        for (const res of clients) {
          res.write('event: change\ndata: 1\n\n');
        }
      }, 150);
    });
    watcher.on('error', (err) => log(`watch error: ${err.message}`));
  }

  async function current() {
    const bytes = await readIfExists(file);

    return { file, text: bytes === null ? null : bytes.toString('utf8').replace(/^\uFEFF/, ''), hash: bytes === null ? null : hashOf(bytes) };
  }

  // One write at a time: two at once could both pass the hash check.
  let queue = Promise.resolve();

  async function put(req, res) {
    if ((req.headers['content-type'] || '').split(';')[0].trim().toLowerCase() !== 'application/json') {
      return send(res, 415, { error: 'expected content-type application/json' });
    }

    const raw = await readBody(req);
    let body = null;

    if (raw === null) {
      return send(res, 413, { error: 'the file is too large' });
    }

    try {
      body = JSON.parse(raw);
      JSON.parse(body.text);
    } catch {
      return send(res, 400, { error: 'not JSON' });
    }

    const work = queue.then(async () => {
      const now = await current();

      if ((body.baseHash ?? null) !== now.hash) {
        return send(res, 409, { error: `${FILE} changed on disk`, ...now });
      }

      const bytes = Buffer.from(body.text, 'utf8');
      await writeAtomic(file, bytes);
      log(`saved ${FILE}`);

      return send(res, 200, { hash: hashOf(bytes) });
    });

    queue = work.catch(() => {});

    return work;
  }

  function events(req, res) {
    if (!watcher) {
      startWatching();
    }

    res.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-store', Connection: 'keep-alive' });
    res.write('event: hello\ndata: 1\n\n');
    clients.add(res);
    req.on('close', () => clients.delete(res));
  }

  return {
    file,
    async handle(req, res) {
      const path = new URL(req.url, 'http://localhost').pathname;

      if (!path.startsWith('/api/')) {
        return false;
      }

      try {
        if (!isLocalHost(req.headers.host) || !localOrigin(req.headers.origin)) {
          send(res, 403, { error: 'only available on this computer' });
        } else if (path === '/api/doc' && req.method === 'GET') {
          send(res, 200, await current());
        } else if (path === '/api/doc' && req.method === 'PUT') {
          await put(req, res);
        } else if (path === '/api/events' && req.method === 'GET') {
          events(req, res);
        } else {
          send(res, 404, { error: 'not found' });
        }
      } catch (err) {
        log(`error: ${err.message}`);

        if (!res.headersSent) {
          send(res, 500, { error: err.message });
        }
      }

      return true;
    },
    close() {
      clearTimeout(timer);
      watcher?.close();

      for (const res of clients) {
        res.end();
      }
    }
  };
}
