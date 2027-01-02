import { readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { parse } from 'jsonc-parser';
import { describe, expect, it } from 'vitest';
import { BUFF_NAMES, isBuff } from '../src/lib/buffs';
import { formatJson } from '../src/lib/format';
import { evaluateCurve, formatColor, gradientLut, parseColor } from '../src/lib/lut';
import { fromRange, getPath, setPath, toRange } from '../src/lib/paths';
import { textureSizes, validateAll, validateBindings, validateEffect } from '../src/lib/validate';
import * as vis from '../src/lib/visibility';
import type { Doc, Issue } from '../src/types';

const SHIPPED = resolve(__dirname, '..', '..', '..', 'src', 'ClassicUO.Client', 'Data', 'Particles');

function collect(fn: (report: (at: string, message: string) => void) => void): Issue[] {
  const out: Issue[] = [];
  fn((at, message) => out.push({ doc: 'x', at, message }));

  return out;
}

function doc(path: string, kind: Doc['kind'], id: string, data: unknown): Doc {
  return { path, kind, id, text: '', data, hash: 'h', status: 'saved', parseError: null, error: null, conflict: null };
}

describe('formatJson', () => {
  it('keeps short numeric arrays and small objects on one line', () => {
    const text = formatJson({
      life: [0.2, 0.4],
      sizeOverLife: [
        [0, 1],
        [1, 0.4]
      ],
      color: [
        { t: 0, c: '#ffffff' },
        { t: 1, c: '#ff000000' }
      ],
      spawn: { radius: [0, 0.1], z: [-1, 1] }
    });

    expect(text).toContain('"life": [0.2, 0.4]');
    expect(text).toContain('"sizeOverLife": [[0, 1], [1, 0.4]]');
    expect(text).toContain('{ "t": 0, "c": "#ffffff" }');
    expect(text).toContain('"spawn": { "radius": [0, 0.1], "z": [-1, 1] }');
  });

  it('round-trips through JSON.parse and drops undefined', () => {
    const value = { a: 1, b: undefined, c: { d: [1, 2, 3], e: 'x' }, f: [], g: {}, h: [{ i: true }] };
    const parsed = JSON.parse(formatJson(value));

    expect(parsed).toEqual({ a: 1, c: { d: [1, 2, 3], e: 'x' }, f: [], g: {}, h: [{ i: true }] });
  });

  it('breaks long lines', () => {
    const long = Array.from({ length: 40 }, (_, i) => i);
    const text = formatJson({ values: long });

    expect(text.split('\n').length).toBeGreaterThan(3);
    expect(JSON.parse(text)).toEqual({ values: long });
  });
});

describe('lut', () => {
  it('parses and formats colours like the game', () => {
    expect(parseColor('#ff8000')).toEqual({ r: 255, g: 128, b: 0, a: 255 });
    expect(parseColor('#ff800080')).toEqual({ r: 255, g: 128, b: 0, a: 128 });
    expect(parseColor('nope')).toBeNull();
    expect(formatColor({ r: 255, g: 128, b: 0, a: 255 })).toBe('#ff8000');
    expect(formatColor({ r: 255, g: 128, b: 0, a: 0 })).toBe('#ff800000');
  });

  it('evaluates curves with held ends and a default of 1', () => {
    const keys = [
      [0.2, 0],
      [0.6, 1]
    ];

    expect(evaluateCurve(undefined, 0.5)).toBe(1);
    expect(evaluateCurve(keys, 0)).toBe(0);
    expect(evaluateCurve(keys, 0.4)).toBeCloseTo(0.5);
    expect(evaluateCurve(keys, 1)).toBe(1);
  });

  it('posterises gradients into steps', () => {
    const keys = [
      { t: 0, c: '#000000' },
      { t: 1, c: '#ffffff' }
    ];
    const smooth = new Set(gradientLut(keys, 0).map((c) => Math.round(c.r)));
    const stepped = new Set(gradientLut(keys, 4).map((c) => Math.round(c.r)));

    expect(smooth.size).toBe(64);
    expect([...stepped].sort((a, b) => a - b)).toEqual([0, 85, 170, 255]);
  });
});

describe('paths', () => {
  it('creates parents and prunes empty ones', () => {
    const o: any = {};
    setPath(o, 'velocity.speed', [1, 2]);
    expect(o).toEqual({ velocity: { speed: [1, 2] } });
    expect(getPath(o, 'velocity.speed')).toEqual([1, 2]);

    setPath(o, 'velocity.speed', undefined);
    expect(o).toEqual({});

    setPath(o, 'a.b', undefined);
    expect(o).toEqual({});
  });

  it('reads a number as a range and writes a fixed range back as a number', () => {
    expect(toRange(2.5)).toEqual([2.5]);
    expect(toRange([1, 3])).toEqual([1, 3]);
    expect(toRange(undefined)).toBeUndefined();
    expect(fromRange([2.5])).toBe(2.5);
    expect(fromRange([1, 3])).toEqual([1, 3]);
    expect(fromRange(undefined)).toBeUndefined();
  });
});

describe('validate', () => {
  it('reports what the game compiler reports', () => {
    const issues = collect((r) =>
      validateEffect(
        {
          light: { color: 'orange', flame: { sway: 3 }, interior: { radius: -1, intensity: 'dim' } },
          emitters: [
            { name: 'a', life: [0], blend: 'glow', texture: 'missing' },
            { name: 'a', rate: 'fast', burst: [1, 2, 3], frames: 4, texture: 'tiny' }
          ]
        },
        textureSizes([{ name: 'tiny', width: 3, height: 3 }]),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).toContain("light.color: colour 'orange'");
    expect(text).toContain('light.flame.sway: must be from 0 to 0.15');
    expect(text).toContain('light.interior.radius: must be 0 or more');
    expect(text).toContain('light.interior.intensity: must be a number');
    expect(text).toContain('emitters[0].life: must be greater than 0');
    expect(text).toContain('emitters[0]: emits nothing');
    expect(text).toContain("emitters[0].blend: unknown 'glow'");
    expect(text).toContain("emitters[0].texture: texture 'missing' not found");
    expect(text).toContain('emitters[1].rate: must be a number');
    expect(text).toContain('emitters[1].burst: expected [value] or [min, max]');
    expect(text).toContain("emitters[1].frames: texture 'tiny' is narrower than 4 frames");
    expect(text).toContain("emitters[1].name: 'a' is used by more than one emitter");
  });

  it('takes burstEvery as a number or [min, max]', () => {
    const issues = collect((r) =>
      validateEffect(
        {
          emitters: [
            { name: 'a', burst: [1], burstEvery: 2.5 },
            { name: 'b', burst: [1], burstEvery: [1, 3] },
            { name: 'c', burst: [1], burstEvery: [-1, 3] },
            { name: 'd', burst: [1], burstEvery: 'often' }
          ]
        },
        textureSizes([]),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).not.toContain('emitters[0].burstEvery');
    expect(text).not.toContain('emitters[1].burstEvery');
    expect(text).toContain('emitters[2].burstEvery: must be 0 or more');
    expect(text).toContain('emitters[3].burstEvery: must be [value] or [min, max]');
  });

  it('checks bindings against effect ids', () => {
    const issues = collect((r) =>
      validateBindings(
        {
          bindings: [
            { name: 'ok', particle: 9502, attach: 'Trail' },
            { name: 'no match', attach: 'trail' },
            { name: 'bad graphic', graphic: 'big', impact: 'nope' },
            { name: 'nothing', particle: 1 }
          ]
        },
        new Set(['trail']),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).not.toContain('bindings[0]');
    expect(text).toContain("bindings[1]: needs a 'particle', 'graphic', 'sound', 'buff' or 'items' to match");
    expect(text).toContain("bindings[2].graphic: graphic 'big'");
    expect(text).toContain("bindings[2].impact: impact effect 'nope' not found");
    expect(text).toContain("bindings[3]: needs an 'attach' or 'impact'");
  });

  it('checks buff bindings like the game', () => {
    const issues = collect((r) =>
      validateBindings(
        {
          bindings: [
            { name: 'ok', buff: 'bless', attach: 'aura' },
            { name: 'number', buff: '0x41A', attach: 'aura' },
            { name: 'typo', buff: 'Blesss', attach: 'aura' },
            { name: 'no attach', buff: 'Bless', impact: 'aura' },
            { name: 'extras', buff: 'Curse', attach: 'aura', graphic: '0x36D4', impact: 'missing' }
          ]
        },
        new Set(['aura']),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).not.toMatch(/bindings\[[01]\]/);
    expect(text).toContain("bindings[2].buff: unknown buff 'Blesss'");
    expect(text).toContain("bindings[3]: a buff binding needs an 'attach' effect");
    expect(text).not.toContain("bindings[3]: needs a 'particle'");
    expect(text).toContain("bindings[4]: a buff binding matches the buff, so 'particle' and 'graphic' are ignored");
    expect(text).toContain("bindings[4].impact: a buff binding only uses 'attach'");
    expect(text).not.toContain("impact effect 'missing' not found");
  });

  it('checks sound and item bindings like the game', () => {
    const issues = collect((r) =>
      validateBindings(
        {
          bindings: [
            { name: 'heal', graphic: '0x376A', type: 'fixed', sound: '0x1F2', impact: 'fx' },
            { name: 'quake', sound: '0x220', caster: 'self', area: { base: 1, perMagery: 15 }, impact: 'fx' },
            { name: 'fields', items: ['0x398C', '0x3996'], attach: 'fx' },
            { name: 'bad sound', graphic: '0x376A', sound: 'loud', impact: 'fx' },
            { name: 'no impact', sound: '0x1FC', attach: 'fx' },
            { name: 'area for others', sound: '0x220', caster: 'others', area: { base: 1 }, impact: 'fx' },
            { name: 'bad item', items: ['0x398C', 'field'], impact: 'fx' },
            { name: 'effect with caster', graphic: '0x376A', caster: 'self', impact: 'fx' },
            { name: 'bad caster', sound: '0x1FC', caster: 'me', impact: 'fx' }
          ]
        },
        new Set(['fx']),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).not.toMatch(/bindings\[[012]\]/);
    expect(text).toContain("bindings[3].sound: sound 'loud' is not a number like 0x1F2");
    expect(text).toContain("bindings[4]: a sound binding plays its 'impact' effect where the sound plays; it needs one");
    expect(text).toContain("bindings[4].attach: a sound binding only uses 'impact'");
    expect(text).toContain("bindings[5].area: needs caster 'self'");
    expect(text).toContain("bindings[6].items[1]: 'field' is not a graphic like 0x398C");
    expect(text).toContain("bindings[6]: an item binding needs an 'attach' effect");
    expect(text).toContain("bindings[6].impact: an item binding only uses 'attach'");
    expect(text).toContain('bindings[7].caster: only applies to sound-only bindings');
    expect(text).toMatch(/bindings\[8\]\.caster: .*me/);
  });

  it('knows every buff name the game knows', () => {
    const cs = readFileSync(resolve(__dirname, '..', '..', '..', 'src', 'ClassicUO.Client', 'Game', 'Data', 'BuffTable.cs'), 'utf8');
    const body = cs.slice(cs.indexOf('enum BuffIconType'));
    const block = body.slice(body.indexOf('{') + 1, body.indexOf('}'));
    const names = block
      .split(/\r?\n/)
      .map((l) => l.replace(/\/\/.*$/, '').replace(/[=,].*$/, '').trim())
      .filter(Boolean);

    expect(names).toContain('Bless');
    expect([...BUFF_NAMES]).toEqual(names);
    expect(isBuff('BLESS')).toBe(true);
    expect(isBuff(' 1050 ')).toBe(true);
    expect(isBuff('Bless,Curse')).toBe(false);
    expect(isBuff('99999')).toBe(false);
  });

  it('flags duplicate effect ids across files', () => {
    const issues = validateAll(
      [doc('effects/a.json', 'effect', 'a', { emitters: [] }), doc('effects/sub/b.json', 'effect', 'b', { id: 'A', emitters: [] })],
      {}
    );

    expect(issues.filter((i) => i.at === 'id')).toHaveLength(2);
  });

  it('knows the tiles shape and the rise curve', () => {
    const check = (emitter: any) => collect((r) => validateEffect({ emitters: [{ name: 'a', burst: [1], ...emitter }] }, textureSizes([]), r));

    expect(check({ spawn: { shape: 'tiles' }, riseOverLife: [[0, 0], [0.1, 1], [1, 0]] })).toEqual([]);
    expect(check({ riseOverLife: [0, 1] }).map((i) => i.at)).toContain('emitters[0].riseOverLife');
  });

  it('reports bad spawn shapes and onHit links like the game', () => {
    const issues = collect((r) =>
      validateEffect(
        {
          emitters: [
            { name: 'a', rate: 1, spawn: { shape: 'cube' }, onHit: { emitter: 'nope' } },
            { name: 'b', rate: 1, onHit: { emitter: 'B' } },
            { name: 'c', rate: 1, onHit: { emitter: 'd' } },
            { name: 'd', rate: 1, collision: {}, onHit: { emitter: 'a' } },
            { name: 'e', rate: 1, spawn: { shape: 'view' }, collision: {}, onHit: { emitter: 'f', chance: 0.5 } },
            { name: 'f', burst: [1] }
          ]
        },
        textureSizes([]),
        r
      )
    );
    const text = issues.map((i) => `${i.at}: ${i.message}`).join('\n');

    expect(text).toContain("emitters[0].spawn.shape: unknown 'cube'");
    expect(text).toContain("emitters[0].onHit: no emitter named 'nope'");
    expect(text).toContain('emitters[1].onHit: an emitter cannot spawn itself');
    expect(text).toContain("emitters[2].onHit: 'c' needs collision");
    expect(text).toContain("emitters[3].onHit: 'd' is spawned on hits, so its own onHit is ignored");
    expect(text).toContain("emitters[3].burst: 'd' is spawned on hits but has no burst");
    expect(text).not.toContain('emitters[4]');
    expect(text).not.toContain('emitters[5]');
  });

  it('finds no problems in the shipped data', () => {
    const docs: Doc[] = [];
    const read = (rel: string) => parse(readFileSync(join(SHIPPED, rel), 'utf8'));

    docs.push(doc('config.json', 'config', 'config', read('config.json')));
    docs.push(doc('bindings.json', 'bindings', 'bindings', read('bindings.json')));

    for (const file of readdirSync(join(SHIPPED, 'effects'))) {
      docs.push(doc(`effects/${file}`, 'effect', file.replace(/\.json$/, ''), read(`effects/${file}`)));
    }

    const textures = readdirSync(join(SHIPPED, 'textures')).map((f) => {
      const b = readFileSync(join(SHIPPED, 'textures', f));

      return { name: f.replace(/\.png$/, ''), width: b.readUInt32BE(16), height: b.readUInt32BE(20) };
    });

    expect(validateAll(docs, textureSizes(textures))).toEqual([]);
  });
});

describe('emitter visibility', () => {
  const names = ['flames', 'sparks', 'smoke'];
  const fresh = (): vis.Hidden => ({ emitters: {}, lights: {} });

  it('toggles emitters and lights by name, without regard to case', () => {
    const h = fresh();
    vis.setEmitterHidden(h, 'Fireball_Trail', 'Sparks', true);
    vis.setLightHidden(h, 'Fireball_Trail', true);

    expect(vis.isEmitterHidden(h, 'fireball_trail', 'sparks')).toBe(true);
    expect(vis.isEmitterHidden(h, 'fireball_trail', 'smoke')).toBe(false);
    expect(vis.hiddenCount(h, 'fireball_trail', names)).toBe(2);
    expect(vis.hiddenLists(h)).toEqual({ hidden: ['fireball_trail/sparks'], hiddenLights: ['fireball_trail'] });

    vis.setEmitterHidden(h, 'fireball_trail', 'sparks', false);
    expect(vis.hiddenLists(h).hidden).toEqual([]);
  });

  it('solo shows one emitter alone, and again shows everything', () => {
    const h = fresh();
    vis.setEmitterHidden(h, 'other', 'x', true);

    vis.solo(h, 'fx', names, 'sparks');
    expect(names.filter((n) => vis.isEmitterHidden(h, 'fx', n))).toEqual(['flames', 'smoke']);
    expect(vis.isLightHidden(h, 'fx')).toBe(true);

    // Solo a different one switches to it.
    vis.solo(h, 'fx', names, 'smoke');
    expect(names.filter((n) => vis.isEmitterHidden(h, 'fx', n))).toEqual(['flames', 'sparks']);

    vis.solo(h, 'fx', names, 'smoke');
    expect(vis.hiddenCount(h, 'fx', names)).toBe(0);

    vis.setEmitterHidden(h, 'fx', 'flames', true);
    vis.showAll(h, 'fx', names);
    expect(vis.hiddenCount(h, 'fx', names)).toBe(0);
    expect(vis.isEmitterHidden(h, 'other', 'x')).toBe(true); // other effects are left alone
  });
});
