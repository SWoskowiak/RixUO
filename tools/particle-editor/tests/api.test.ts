import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync, existsSync } from 'node:fs';
import { createServer, request, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { classifyDocPath, createApi, isLocalHost, type ParticleApi } from '../server/api.mjs';

// A 2x1 RGBA PNG.
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAYAAAD0In+KAAAAEUlEQVR42mP8z8DwnwEIGAEAHwQCAX0x0KcAAAAASUVORK5CYII=', 'base64');

let dir: string;
let api: ParticleApi;
let server: Server;
let port: number;

interface Res {
  status: number;
  body: any;
}

function call(method: string, path: string, body?: unknown, headers: Record<string, string> = {}): Promise<Res> {
  return new Promise((resolve, reject) => {
    const raw = body === undefined ? undefined : Buffer.isBuffer(body) ? body : Buffer.from(JSON.stringify(body));
    const req = request(
      {
        host: '127.0.0.1',
        port,
        method,
        path,
        headers: {
          Host: `localhost:${port}`,
          ...(raw ? { 'Content-Type': Buffer.isBuffer(body) ? 'image/png' : 'application/json', 'Content-Length': raw.length } : {}),
          ...headers
        }
      },
      (res) => {
        const chunks: Buffer[] = [];
        res.on('data', (c) => chunks.push(c));
        res.on('end', () => {
          const text = Buffer.concat(chunks);
          let parsed: any = text;

          if ((res.headers['content-type'] ?? '').startsWith('application/json')) {
            parsed = JSON.parse(text.toString('utf8'));
          }

          resolve({ status: res.statusCode ?? 0, body: parsed });
        });
      }
    );
    req.on('error', reject);
    req.end(raw);
  });
}

beforeEach(async () => {
  dir = mkdtempSync(join(tmpdir(), 'particle-editor-'));
  mkdirSync(join(dir, 'effects'));
  writeFileSync(join(dir, 'config.json'), '{ "enabled": true }');
  writeFileSync(join(dir, 'effects', 'spark.json'), '{ "emitters": [] }');
  api = createApi({ dataDir: dir });
  server = createServer(async (req, res) => {
    if (!(await api.handle(req, res))) {
      res.writeHead(404).end();
    }
  });
  await new Promise<void>((r) => server.listen(0, '127.0.0.1', r));
  port = (server.address() as AddressInfo).port;
});

afterEach(async () => {
  api.close();
  await new Promise((r) => server.close(r));
  rmSync(dir, { recursive: true, force: true });
});

describe('path rules', () => {
  it('accepts only data documents', () => {
    expect(classifyDocPath('config.json')?.kind).toBe('config');
    expect(classifyDocPath('effects/a.json')).toEqual({ kind: 'effect', id: 'a' });
    expect(classifyDocPath('effects/spells/fire_1.json')).toEqual({ kind: 'effect', id: 'fire_1' });
    expect(classifyDocPath('effects/../config.json')).toBeNull();
    expect(classifyDocPath('../x.json')).toBeNull();
    expect(classifyDocPath('effects/a.txt')).toBeNull();
    expect(classifyDocPath('effects\\a.json')).toBeNull();
    expect(classifyDocPath('textures/a.json')).toBeNull();
  });

  it('recognises local hosts only', () => {
    expect(isLocalHost('localhost:5178')).toBe(true);
    expect(isLocalHost('127.0.0.1:5178')).toBe(true);
    expect(isLocalHost('[::1]:5178')).toBe(true);
    expect(isLocalHost('evil.example:5178')).toBe(false);
    expect(isLocalHost('localhost.evil.example')).toBe(false);
    expect(isLocalHost(undefined)).toBe(false);
  });
});

describe('api', () => {
  it('lists documents and textures', async () => {
    mkdirSync(join(dir, 'textures'));
    writeFileSync(join(dir, 'textures', 'dot.png'), PNG);

    const { status, body } = await call('GET', '/api/state');

    expect(status).toBe(200);
    expect(body.docs.map((d: any) => d.path)).toEqual(['config.json', 'effects/spark.json']);
    expect(body.textures).toMatchObject([{ path: 'textures/dot.png', name: 'dot', width: 2, height: 1 }]);
  });

  it('saves with a matching hash and refuses a stale one', async () => {
    const state = (await call('GET', '/api/state')).body;
    const spark = state.docs.find((d: any) => d.id === 'spark');

    const ok = await call('PUT', '/api/doc', { path: 'effects/spark.json', text: '{ "duration": 1 }', baseHash: spark.hash });
    expect(ok.status).toBe(200);
    expect(readFileSync(join(dir, 'effects', 'spark.json'), 'utf8')).toBe('{ "duration": 1 }');

    const stale = await call('PUT', '/api/doc', { path: 'effects/spark.json', text: '{}', baseHash: spark.hash });
    expect(stale.status).toBe(409);
    expect(stale.body).toMatchObject({ conflict: true, text: '{ "duration": 1 }', hash: ok.body.hash });
  });

  it('creates new effects only when they do not exist', async () => {
    expect((await call('PUT', '/api/doc', { path: 'effects/new.json', text: '{}', baseHash: null })).status).toBe(200);
    expect((await call('PUT', '/api/doc', { path: 'effects/new.json', text: '{}', baseHash: null })).status).toBe(409);

    // same id in another folder
    const dup = await call('PUT', '/api/doc', { path: 'effects/sub/spark.json', text: '{}', baseHash: null });
    expect(dup.status).toBe(409);
    expect(dup.body.error).toContain('already exists');
  });

  it('deletes effects with the current hash', async () => {
    const spark = (await call('GET', '/api/state')).body.docs.find((d: any) => d.id === 'spark');

    expect((await call('DELETE', '/api/doc', { path: 'effects/spark.json', baseHash: 'nope' })).status).toBe(409);
    expect((await call('DELETE', '/api/doc', { path: 'effects/spark.json', baseHash: spark.hash })).status).toBe(200);
    expect(existsSync(join(dir, 'effects', 'spark.json'))).toBe(false);
    expect((await call('DELETE', '/api/doc', { path: 'config.json', baseHash: null })).status).toBe(400);
  });

  it('refuses traversal, foreign hosts, cross-site origins and form posts', async () => {
    expect((await call('PUT', '/api/doc', { path: '../evil.json', text: '{}', baseHash: null })).status).toBe(400);
    expect((await call('GET', '/api/state', undefined, { Host: 'evil.example' })).status).toBe(403);
    expect((await call('GET', '/api/state', undefined, { Origin: 'http://evil.example' })).status).toBe(403);
    expect((await call('GET', '/api/state', undefined, { Origin: `http://localhost:${port}` })).status).toBe(200);
    expect(
      (await call('PUT', '/api/doc', { path: 'effects/x.json', text: '{}', baseHash: null }, { 'Content-Type': 'text/plain' })).status
    ).toBe(415);
    expect((await call('GET', '/api/texture/..%2F..%2Fconfig.json')).status).toBe(400);
  });

  it('uploads, serves and deletes PNG textures', async () => {
    expect((await call('PUT', '/api/texture/dot.png', PNG)).status).toBe(200);
    expect((await call('PUT', '/api/texture/dot.png', PNG)).status).toBe(409);
    expect((await call('PUT', '/api/texture/dot.png?overwrite=1', PNG)).status).toBe(200);
    expect((await call('PUT', '/api/texture/bad.png', Buffer.from('not a png'))).status).toBe(400);
    expect((await call('PUT', '/api/texture/..%2Fevil.png', PNG)).status).toBe(400);

    const got = await call('GET', '/api/texture/dot.png');
    expect(got.status).toBe(200);
    expect(Buffer.compare(got.body, PNG)).toBe(0);

    expect((await call('DELETE', '/api/texture/dot.png', {})).status).toBe(200);
    expect(existsSync(join(dir, 'textures', 'dot.png'))).toBe(false);
  });

  it('writes game commands with increasing sequence numbers', async () => {
    const a = await call('POST', '/api/game/command', { action: 'play', effect: 'spark', height: 4 });
    const b = await call('POST', '/api/game/command', { action: 'fire', binding: 'fireball', tiles: 5 });

    expect(a.status).toBe(200);
    expect(b.body.seq).toBeGreaterThan(a.body.seq);

    const file = JSON.parse(readFileSync(join(dir, '.editor', 'command.json'), 'utf8'));
    expect(file).toMatchObject({ seq: b.body.seq, action: 'fire', binding: 'fireball', tiles: 5 });
    expect(Math.abs(file.time - Date.now())).toBeLessThan(5000);

    // the link folder never shows up as data
    const state = (await call('GET', '/api/state')).body;
    expect(state.docs.map((d: any) => d.path)).not.toContain('.editor/command.json');
  });

  it('passes the hidden emitters and lights along on any command', async () => {
    const res = await call('POST', '/api/game/command', { action: 'play', effect: 'spark', hidden: ['spark/glow', 'spark/smoke'], hiddenLights: ['spark'] });
    expect(res.status).toBe(200);
    expect(JSON.parse(readFileSync(join(dir, '.editor', 'command.json'), 'utf8'))).toMatchObject({ action: 'play', hidden: ['spark/glow', 'spark/smoke'], hiddenLights: ['spark'] });

    expect((await call('POST', '/api/game/command', { action: 'hide', hidden: [] })).status).toBe(200);
    const file = JSON.parse(readFileSync(join(dir, '.editor', 'command.json'), 'utf8'));
    expect(file).toMatchObject({ action: 'hide', hidden: [] });
    expect(file).not.toHaveProperty('hiddenLights');
  });

  it('validates game commands', async () => {
    expect((await call('POST', '/api/game/command', { action: 'explode' })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'play', effect: '../x' })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'play', effect: 'a', height: 'high' })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'fire', binding: 'x', tiles: 40 })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'hide', hidden: 'fx/sparks' })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'hide', hiddenLights: [3] })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'hide', hidden: [''] })).status).toBe(400);
    expect((await call('POST', '/api/game/command', { action: 'stop' }, { 'Content-Type': 'text/plain' })).status).toBe(415);
    expect((await call('POST', '/api/game/command', { action: 'stop' }, { Origin: 'http://evil.example' })).status).toBe(403);
  });

  it('reports the game as connected only while its heartbeat is fresh', async () => {
    expect((await call('GET', '/api/game')).body).toEqual({ connected: false });

    const ack = { seq: 7, ok: true, message: 'Playing spark.' };
    writeFileSync(join(dir, '.editor', 'client.json'), JSON.stringify({ pid: 1, time: Date.now(), inGame: true, player: 'Rix', buffs: ['Bless', 7], ack }));
    expect((await call('GET', '/api/game')).body).toMatchObject({ connected: true, inGame: true, player: 'Rix', buffs: ['Bless'], ack });

    writeFileSync(join(dir, '.editor', 'client.json'), JSON.stringify({ pid: 1, time: Date.now() - 60000 }));
    expect((await call('GET', '/api/game')).body.connected).toBe(false);
  });
});
