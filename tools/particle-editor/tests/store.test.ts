import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterAll, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import { createApi, type ParticleApi } from '../server/api.mjs';

// Drives the real store against the real API on a temp folder.

let dir: string;
let api: ParticleApi;
let server: Server;
let S: typeof import('../src/store');

beforeAll(async () => {
  dir = mkdtempSync(join(tmpdir(), 'particle-store-'));
  api = createApi({ dataDir: dir });
  server = createServer(async (req, res) => {
    if (!(await api.handle(req, res))) {
      res.writeHead(404).end();
    }
  });
  await new Promise<void>((r) => server.listen(0, '127.0.0.1', r));
  const base = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;

  const realFetch = globalThis.fetch;
  globalThis.fetch = ((url: string, init?: RequestInit) => realFetch(base + url, init)) as typeof fetch;
  const mem = new Map<string, string>([['particle-editor.autosave', 'false']]);
  (globalThis as any).localStorage = {
    getItem: (k: string) => mem.get(k) ?? null,
    setItem: (k: string, v: string) => mem.set(k, v)
  };

  S = await import('../src/store');
});

afterAll(async () => {
  api.close();
  await new Promise((r) => server.close(r));
  rmSync(dir, { recursive: true, force: true });
});

beforeEach(async () => {
  rmSync(join(dir, 'effects'), { recursive: true, force: true });
  mkdirSync(join(dir, 'effects'));
  writeFileSync(join(dir, 'bindings.json'), '{ "bindings": [{ "name": "b", "particle": 1, "attach": "spark" }] }');
  writeFileSync(join(dir, 'effects', 'spark.json'), '{\n  // a comment\n  "duration": 0.5\n}\n');
  await S.refresh();

  // Drop docs from earlier tests that no longer exist on disk.
  for (const d of [...S.store.docs]) {
    if (!existsSync(join(dir, d.path))) {
      S.store.docs.splice(S.store.docs.indexOf(d), 1);
    } else if (d.status !== 'saved') {
      S.useDisk(d);
      await S.revert(d);
    }
  }
});

const spark = () => S.findDoc('effects/spark.json')!;
const disk = (rel: string) => readFileSync(join(dir, rel), 'utf8');

describe('store', () => {
  it('loads documents and keeps comments until a form edit', async () => {
    expect(spark().data).toEqual({ duration: 0.5 });
    expect(spark().status).toBe('saved');

    spark().data.duration = 1;
    expect(spark().status).toBe('dirty');
    expect(spark().text).not.toContain('comment');

    await S.save(spark());
    expect(spark().status).toBe('saved');
    expect(JSON.parse(disk('effects/spark.json'))).toEqual({ duration: 1 });
  });

  it('raw text edits save only while the text parses', async () => {
    S.setText(spark(), '{ "duration": ');
    expect(spark().parseError).toMatch(/JSON error/);
    await S.save(spark());
    expect(disk('effects/spark.json')).toContain('// a comment');

    S.setText(spark(), '{\n  // kept\n  "duration": 2\n}\n');
    expect(spark().data).toEqual({ duration: 2 });
    await S.save(spark());
    expect(disk('effects/spark.json')).toContain('// kept');
  });

  it('takes outside changes when there are no local edits', async () => {
    writeFileSync(join(dir, 'effects', 'spark.json'), '{ "duration": 3 }');
    await S.refresh();
    expect(spark().data).toEqual({ duration: 3 });
    expect(spark().status).toBe('saved');
  });

  it('turns outside changes during local edits into a conflict', async () => {
    spark().data.duration = 4;
    writeFileSync(join(dir, 'effects', 'spark.json'), '{ "duration": 5 }');
    await S.refresh();

    expect(spark().status).toBe('conflict');
    expect(spark().conflict?.text).toBe('{ "duration": 5 }');

    S.keepMine(spark());
    await new Promise((r) => setTimeout(r, 50));
    expect(spark().status).toBe('saved');
    expect(JSON.parse(disk('effects/spark.json'))).toEqual({ duration: 4 });
  });

  it('reports a conflict from the server when the disk changed since the last refresh', async () => {
    spark().data.duration = 6;
    writeFileSync(join(dir, 'effects', 'spark.json'), '{ "duration": 7 }');
    await S.save(spark());

    expect(spark().status).toBe('conflict');
    S.useDisk(spark());
    expect(spark().data).toEqual({ duration: 7 });
    expect(spark().status).toBe('saved');
  });

  it('creates, renames and deletes effects', async () => {
    const created = S.createEffect('flare', { emitters: [] });
    await S.save(created);
    expect(existsSync(join(dir, 'effects', 'flare.json'))).toBe(true);
    expect(S.nameError('flare')).toMatch(/already exists/);
    expect(S.nameError('bad/name')).toMatch(/letters/);

    const renamed = await S.renameEffect(spark(), 'spark2');
    expect(renamed.path).toBe('effects/spark2.json');
    expect(existsSync(join(dir, 'effects', 'spark.json'))).toBe(false);

    // the binding now points at the new id
    const bindings = S.findDoc('bindings.json')!;
    expect(bindings.data.bindings[0].attach).toBe('spark2');
    await S.save(bindings);
    expect(JSON.parse(disk('bindings.json')).bindings[0].attach).toBe('spark2');

    await S.deleteEffect(S.findDoc('effects/flare.json')!);
    expect(existsSync(join(dir, 'effects', 'flare.json'))).toBe(false);
    expect(S.findDoc('effects/flare.json')).toBeUndefined();
  });

  it('drops documents deleted on disk', async () => {
    rmSync(join(dir, 'effects', 'spark.json'));
    await S.refresh();
    expect(S.findDoc('effects/spark.json')).toBeUndefined();
  });
});
