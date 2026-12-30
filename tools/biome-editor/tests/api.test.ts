import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer, request, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, expect, it } from 'vitest';
import { createApi, type WeatherApi } from '../server/api.mjs';

let dir: string;
let api: WeatherApi;
let server: Server;
let port: number;

beforeEach(async () => {
  dir = mkdtempSync(join(tmpdir(), 'biomes-'));
  api = createApi({ dataDir: dir });
  server = createServer(async (req, res) => {
    if (!(await api.handle(req, res))) {
      res.writeHead(404).end();
    }
  });
  await new Promise<void>((done) => server.listen(0, '127.0.0.1', done));
  port = (server.address() as AddressInfo).port;
});

afterEach(async () => {
  api.close();
  server.closeAllConnections();
  await new Promise((done) => server.close(done));
  rmSync(dir, { recursive: true, force: true });
});

function call(method: string, path: string, body?: unknown, headers: Record<string, string> = {}): Promise<{ status: number; body: any }> {
  return new Promise((done, fail) => {
    const req = request({ host: '127.0.0.1', port, method, path, headers: { 'Content-Type': 'application/json', ...headers } }, (res) => {
      let text = '';
      res.on('data', (c) => (text += c));
      res.on('end', () => done({ status: res.statusCode!, body: JSON.parse(text) }));
    });
    req.on('error', fail);
    req.end(body === undefined ? undefined : JSON.stringify(body));
  });
}

const disk = () => readFileSync(join(dir, 'biomes.json'), 'utf8');

it('reads, creates and replaces the file', async () => {
  expect((await call('GET', '/api/doc')).body).toMatchObject({ text: null, hash: null });
  const first = await call('PUT', '/api/doc', { text: '{"a":1}', baseHash: null });
  expect(first.status).toBe(200);
  expect((await call('GET', '/api/doc')).body).toMatchObject({ text: '{"a":1}', hash: first.body.hash });
  expect((await call('PUT', '/api/doc', { text: '{"a":2}', baseHash: first.body.hash })).status).toBe(200);
  expect(disk()).toBe('{"a":2}');
});

it('never writes over a change it has not seen', async () => {
  const { hash } = (await call('PUT', '/api/doc', { text: '{"a":1}', baseHash: null })).body;
  writeFileSync(join(dir, 'biomes.json'), '{"mine":1}');
  const answer = await call('PUT', '/api/doc', { text: '{"a":2}', baseHash: hash });
  expect(answer.status).toBe(409);
  expect(answer.body.text).toBe('{"mine":1}');
  expect(disk()).toBe('{"mine":1}');
});

it('lets only one of two writes at the same time through', async () => {
  const both = await Promise.all([1, 2].map((n) => call('PUT', '/api/doc', { text: `{"a":${n}}`, baseHash: null })));
  expect(both.map((r) => r.status).sort()).toEqual([200, 409]);
});

it('refuses other websites and anything but JSON', async () => {
  const body = { text: '{}', baseHash: null };
  expect((await call('PUT', '/api/doc', body, { Origin: 'https://example.com' })).status).toBe(403);
  expect((await call('PUT', '/api/doc', body, { Origin: 'null' })).status).toBe(403);
  expect((await call('GET', '/api/doc', undefined, { Host: 'example.com' })).status).toBe(403);
  expect((await call('PUT', '/api/doc', body, { 'Content-Type': 'text/plain' })).status).toBe(415);
  expect((await call('PUT', '/api/doc', { text: 'nope', baseHash: null })).status).toBe(400);
  expect((await call('GET', '/api/doc')).body.text).toBeNull();
});
