// Warnings the game would log for these files (ParticleCompiler.cs and ParticleLibrary.Apply),
// plus type errors that would make System.Text.Json reject a file outright.

import type { Doc, Issue } from '../types';
import { isBuff } from './buffs';
import { isColor } from './lut';
import { BUILTIN_TEXTURES } from './schema';

type Report = (at: string, message: string) => void;

const isNum = (v: unknown): v is number => typeof v === 'number' && isFinite(v);

function checkNumber(o: any, key: string, at: string, report: Report): void {
  if (o?.[key] !== undefined && o[key] !== null && !isNum(o[key])) {
    report(`${at}${key}`, 'must be a number');
  }
}

function checkString(o: any, key: string, at: string, report: Report): void {
  if (o?.[key] !== undefined && o[key] !== null && typeof o[key] !== 'string') {
    report(`${at}${key}`, 'must be a string');
  }
}

function checkBool(o: any, key: string, at: string, report: Report): void {
  if (o?.[key] !== undefined && o[key] !== null && typeof o[key] !== 'boolean') {
    report(`${at}${key}`, 'must be true or false');
  }
}

function checkRange(o: any, key: string, at: string, report: Report): void {
  const v = o?.[key];

  if (v === undefined || v === null) {
    return;
  }

  if (!Array.isArray(v) || !v.every(isNum)) {
    report(`${at}${key}`, 'must be [value] or [min, max]');
  } else if (v.length > 2) {
    report(`${at}${key}`, 'expected [value] or [min, max], extra values ignored');
  }
}

function checkCurve(o: any, key: string, at: string, report: Report): void {
  const v = o?.[key];

  if (v === undefined || v === null) {
    return;
  }

  if (!Array.isArray(v) || !v.every((k) => Array.isArray(k) && k.every(isNum))) {
    report(`${at}${key}`, 'must be a list of [t, value] keys');
  } else if (v.some((k: number[]) => k.length !== 2)) {
    report(`${at}${key}`, 'each key must be [t, value]');
  }
}

function checkColor(o: any, key: string, at: string, report: Report): void {
  const v = o?.[key];

  if (v !== undefined && v !== null && v !== '' && !isColor(v)) {
    report(`${at}${key}`, `colour '${v}' should look like #rrggbb or #rrggbbaa`);
  }
}

function checkEnum(o: any, key: string, values: string[], at: string, report: Report): void {
  const v = o?.[key];

  if (v === undefined || v === null) {
    return;
  }

  if (typeof v !== 'string' || !values.includes(v.trim().toLowerCase())) {
    report(`${at}${key}`, `unknown '${v}', expected ${values.join(' | ')}`);
  }
}

export interface TextureSizes {
  [name: string]: { width: number; height: number };
}

export function textureSizes(textures: { name: string; width: number; height: number }[]): TextureSizes {
  const map: TextureSizes = {};

  for (const t of textures) {
    map[t.name.toLowerCase()] = { width: t.width, height: t.height };
  }

  return map;
}

function textureKnown(name: string, textures: TextureSizes): boolean {
  return (BUILTIN_TEXTURES as readonly string[]).includes(name) || name.toLowerCase() in textures;
}

export function validateEffect(data: any, textures: TextureSizes, report: Report): void {
  if (data === null || typeof data !== 'object' || Array.isArray(data)) {
    report('', 'an effect file must be a JSON object');

    return;
  }

  checkString(data, 'id', '', report);
  checkString(data, 'description', '', report);
  checkNumber(data, 'duration', '', report);

  const light = data.light;

  if (light !== undefined && light !== null) {
    if (typeof light !== 'object' || Array.isArray(light)) {
      report('light', 'must be an object');
    } else {
      for (const k of ['radius', 'intensity', 'life', 'flicker', 'flickerSpeed', 'fadeOut', 'fadeIn', 'z']) {
        checkNumber(light, k, 'light.', report);
      }

      checkColor(light, 'color', 'light.', report);
      checkCurve(light, 'intensityOverLife', 'light.', report);
      checkString(light, 'texture', 'light.', report);

      const flame = light.flame;

      if (flame !== undefined && flame !== null) {
        if (typeof flame !== 'object' || Array.isArray(flame)) {
          report('light.flame', 'must be an object');
        } else {
          for (const [k, most] of [['softness', 2], ['sway', 0.15], ['rim', 0.5], ['speed', Infinity]] as const) {
            checkNumber(flame, k, 'light.flame.', report);

            if (isNum(flame[k]) && (flame[k] < 0 || flame[k] > most)) {
              report(`light.flame.${k}`, most === Infinity ? 'must be 0 or more' : `must be from 0 to ${most}`);
            }
          }
        }
      }

      const interior = light.interior;

      if (interior !== undefined && interior !== null) {
        if (typeof interior !== 'object' || Array.isArray(interior)) {
          report('light.interior', 'must be an object');
        } else {
          for (const k of ['radius', 'intensity']) {
            checkNumber(interior, k, 'light.interior.', report);

            if (isNum(interior[k]) && interior[k] < 0) {
              report(`light.interior.${k}`, 'must be 0 or more');
            }
          }
        }
      }

      if (typeof light.texture === 'string' && light.texture.trim() && !textureKnown(light.texture.trim(), textures)) {
        report('light.texture', `texture '${light.texture}' not found, using 'light'`);
      }
    }
  }

  if (data.emitters === undefined || data.emitters === null) {
    return;
  }

  if (!Array.isArray(data.emitters)) {
    report('emitters', 'must be a list');

    return;
  }

  const names = new Set<string>();

  data.emitters.forEach((e: any, i: number) => {
    const at = `emitters[${i}].`;

    if (e === null || typeof e !== 'object' || Array.isArray(e)) {
      report(`emitters[${i}]`, 'must be an object');

      return;
    }

    const name = typeof e.name === 'string' && e.name.trim() ? e.name.trim() : `emitter${i}`;

    if (names.has(name)) {
      report(`${at}name`, `'${name}' is used by more than one emitter; live reload keeps their particles apart only by name`);
    }

    names.add(name);

    for (const k of ['frames', 'fps', 'delay', 'duration', 'rate', 'ratePerTile', 'gravity', 'drag', 'turbulence', 'flutter', 'colorSteps', 'brightness', 'depthBias']) {
      checkNumber(e, k, at, report);
    }

    if (!isNum(e.burstEvery)) {
      checkRange(e, 'burstEvery', at, report);
    }

    const every = isNum(e.burstEvery) ? [e.burstEvery] : Array.isArray(e.burstEvery) ? e.burstEvery : [];

    if (every.some((v: unknown) => isNum(v) && v < 0)) {
      report(`${at}burstEvery`, 'must be 0 or more');
    }

    for (const k of ['burst', 'life', 'size', 'rotation', 'spin']) {
      checkRange(e, k, at, report);
    }

    checkCurve(e, 'sizeOverLife', at, report);
    checkCurve(e, 'riseOverLife', at, report);
    checkCurve(e, 'alphaOverLife', at, report);
    checkString(e, 'name', at, report);
    checkString(e, 'texture', at, report);
    checkColor(e, 'tint', at, report);
    checkBool(e, 'along', at, report);
    checkEnum(e, 'frameMode', ['life', 'fps', 'random'], at, report);
    checkEnum(e, 'blend', ['additive', 'add', 'alpha', 'normal'], at, report);
    checkEnum(e, 'fade', ['smooth', 'dither'], at, report);

    if (isNum(e.frames) && !Number.isInteger(e.frames)) {
      report(`${at}frames`, 'must be a whole number');
    }

    if (isNum(e.colorSteps) && !Number.isInteger(e.colorSteps)) {
      report(`${at}colorSteps`, 'must be a whole number');
    }

    for (const [obj, keys] of [
      ['spawn', ['radius', 'z']],
      ['velocity', ['speed', 'angle', 'up', 'orbit']]
    ] as const) {
      const o = e[obj];

      if (o === undefined || o === null) {
        continue;
      }

      if (typeof o !== 'object' || Array.isArray(o)) {
        report(`${at}${obj}`, 'must be an object');
        continue;
      }

      for (const k of keys) {
        checkRange(o, k, `${at}${obj}.`, report);
      }
    }

    checkNumber(e.velocity, 'inherit', `${at}velocity.`, report);
    checkNumber(e.spawn, 'across', `${at}spawn.`, report);
    checkNumber(e.spawn, 'behind', `${at}spawn.`, report);
    checkBool(e.velocity, 'radial', `${at}velocity.`, report);

    if (e.spawn && typeof e.spawn === 'object') {
      checkEnum(e.spawn, 'shape', ['point', 'view', 'area', 'edge', 'tiles'], `${at}spawn.`, report);
    }

    if (e.color !== undefined && e.color !== null) {
      if (!Array.isArray(e.color)) {
        report(`${at}color`, 'must be a list of { "t": 0..1, "c": "#rrggbb" } keys');
      } else {
        e.color.forEach((k: any, j: number) => {
          if (k === null || typeof k !== 'object') {
            report(`${at}color[${j}]`, 'must be { "t": 0..1, "c": "#rrggbb" }');

            return;
          }

          checkNumber(k, 't', `${at}color[${j}].`, report);
          checkColor(k, 'c', `${at}color[${j}].`, report);
        });
      }
    }

    if (e.collision !== undefined && e.collision !== null) {
      for (const k of ['bounce', 'friction', 'restSpeed', 'stirs']) {
        checkNumber(e.collision, k, `${at}collision.`, report);
      }

      checkBool(e.collision, 'enabled', `${at}collision.`, report);
      checkBool(e.collision, 'walls', `${at}collision.`, report);
      checkEnum(e.collision, 'onGround', ['bounce', 'die', 'stick'], `${at}collision.`, report);
    }

    if (e.light !== undefined && e.light !== null) {
      for (const k of ['chance', 'radius', 'intensity']) {
        checkNumber(e.light, k, `${at}light.`, report);
      }

      checkColor(e.light, 'color', `${at}light.`, report);
    }

    const life = Array.isArray(e.life) && e.life.every(isNum) && e.life.length > 0 ? e.life : [0.5];

    if (life[0] <= 0) {
      report(`${at}life`, 'must be greater than 0');
    }

    const burstMax = Array.isArray(e.burst) && e.burst.length > 0 ? Number(e.burst[e.burst.length > 1 ? 1 : 0]) : 0;

    if (!(Number(e.rate) > 0) && !(Number(e.ratePerTile) > 0) && !(burstMax > 0)) {
      report(`emitters[${i}]`, 'emits nothing (set rate, ratePerTile or burst)');
    }

    const texture = typeof e.texture === 'string' && e.texture.trim() ? e.texture.trim() : 'px2';

    if (!textureKnown(texture, textures)) {
      report(`${at}texture`, `texture '${texture}' not found, using 'px2'`);
    } else {
      const frames = isNum(e.frames) ? Math.min(256, Math.max(1, Math.floor(e.frames))) : 1;
      const size = textures[texture.toLowerCase()];

      if (size && frames > 1) {
        if (size.width < frames) {
          report(`${at}frames`, `texture '${texture}' is narrower than ${frames} frames`);
        } else if (size.width % frames !== 0) {
          report(`${at}frames`, `texture '${texture}' is ${size.width} px wide, which does not split evenly into ${frames} frames`);
        }
      }
    }
  });

  if (Array.isArray(data.emitters)) {
    checkOnHit(data.emitters, report);
  }
}

/** Mirrors ParticleCompiler.LinkSubEmitters. */
function checkOnHit(emitters: any[], report: Report): void {
  const list = emitters.map((e, i) => ({ e, i })).filter(({ e }) => e !== null && typeof e === 'object');
  const nameOf = (e: any, i: number) => (typeof e.name === 'string' && e.name.trim() ? e.name : `emitter${i}`);
  const subs = new Set<any>();

  for (const { e, i } of list) {
    if (e.onHit === undefined || e.onHit === null) {
      continue;
    }

    const at = `emitters[${i}].onHit`;

    if (typeof e.onHit !== 'object' || Array.isArray(e.onHit)) {
      report(at, 'must be an object like { "emitter": "splash", "chance": 0.5 }');
      continue;
    }

    checkString(e.onHit, 'emitter', `${at}.`, report);
    checkNumber(e.onHit, 'chance', `${at}.`, report);
    const name = typeof e.onHit.emitter === 'string' ? e.onHit.emitter.trim() : '';

    if (!name) {
      continue;
    }

    const child = list.find(({ e: c, i: j }) => nameOf(c, j).toLowerCase() === name.toLowerCase());

    if (!child) {
      report(at, `no emitter named '${name}' in this effect`);
      continue;
    }

    if (child.e === e) {
      report(at, 'an emitter cannot spawn itself');
      continue;
    }

    subs.add(child.e);

    const collision = e.collision;

    if (!collision || typeof collision !== 'object' || collision.enabled === false) {
      report(at, `'${nameOf(e, i)}' needs collision to hit the ground`);
    }
  }

  for (const { e, i } of list) {
    if (!subs.has(e)) {
      continue;
    }

    if (e.onHit && typeof e.onHit === 'object' && typeof e.onHit.emitter === 'string' && e.onHit.emitter.trim()) {
      report(`emitters[${i}].onHit`, `'${nameOf(e, i)}' is spawned on hits, so its own onHit is ignored`);
    }

    const burstMax = Array.isArray(e.burst) && e.burst.length > 0 ? Number(e.burst[e.burst.length > 1 ? 1 : 0]) : 0;

    if (!(burstMax > 0)) {
      report(`emitters[${i}].burst`, `'${nameOf(e, i)}' is spawned on hits but has no burst (particles per hit)`);
    }
  }
}

/** Names of the emitters that another emitter's onHit spawns (they emit only on hits). */
export function subEmitterNames(emitters: any[] | undefined): Set<string> {
  const result = new Set<string>();

  for (const e of emitters ?? []) {
    const name = e && typeof e === 'object' && e.onHit && typeof e.onHit.emitter === 'string' ? e.onHit.emitter.trim().toLowerCase() : '';

    if (name) {
      result.add(name);
    }
  }

  return result;
}

const GRAPHIC = /^\s*(0x[0-9a-f]+|\d+)\s*$/i;

/** A number from 0 to 0xFFFF written like 0x1F2 or 498 (graphics, sounds). */
function isUShort(s: string): boolean {
  const m = GRAPHIC.exec(s);
  const value = m ? parseInt(m[1], m[1].toLowerCase().startsWith('0x') ? 16 : 10) : NaN;

  return value >= 0 && value <= 0xffff;
}

export function validateBindings(data: any, effectIds: Set<string>, report: Report): void {
  if (data === null || typeof data !== 'object' || Array.isArray(data)) {
    report('', 'bindings.json must be an object with a "bindings" list');

    return;
  }

  if (data.bindings === undefined || data.bindings === null) {
    return;
  }

  if (!Array.isArray(data.bindings)) {
    report('bindings', 'must be a list');

    return;
  }

  data.bindings.forEach((b: any, i: number) => {
    if (b === null || typeof b !== 'object') {
      return;
    }

    const at = `bindings[${i}].`;
    checkString(b, 'name', at, report);
    checkNumber(b, 'height', at, report);
    checkNumber(b, 'impactHeight', at, report);
    checkRange(b, 'offset', at, report);
    checkBool(b, 'hideSprite', at, report);
    checkBool(b, 'chimney', at, report);
    checkBool(b, 'held', at, report);

    if (b.held === true && b.chimney === true) {
      report(`${at}chimney`, 'a held item has no chimney, so it is ignored');
    }
    checkEnum(b, 'type', ['moving', 'fixed', 'drag', 'lightning', 'any', ''], at, report);

    if (b.particle !== undefined && b.particle !== null && !(isNum(b.particle) && Number.isInteger(b.particle))) {
      report(`${at}particle`, 'must be a whole number');
    }

    const hasGraphic = typeof b.graphic === 'string' && b.graphic.trim() !== '';

    if (hasGraphic) {
      const m = GRAPHIC.exec(b.graphic);
      const value = m ? parseInt(m[1], m[1].toLowerCase().startsWith('0x') ? 16 : 10) : NaN;

      if (!(value >= 0 && value <= 0xffff)) {
        report(`${at}graphic`, `graphic '${b.graphic}' is not a number like 0x36D4`);
      }
    } else if (b.graphic !== undefined && b.graphic !== null && typeof b.graphic !== 'string') {
      report(`${at}graphic`, 'must be a string like "0x36D4"');
    }

    const attach = typeof b.attach === 'string' ? b.attach.trim() : '';
    let impact = typeof b.impact === 'string' ? b.impact.trim() : '';
    const buff = typeof b.buff === 'string' ? b.buff.trim() : '';
    const sound = typeof b.sound === 'string' ? b.sound.trim() : '';
    const items: unknown[] = Array.isArray(b.items) ? b.items : [];
    const row = `bindings[${i}]`;

    if (b.buff !== undefined && b.buff !== null && typeof b.buff !== 'string') {
      report(`${at}buff`, 'must be a buff name like "Bless"');
    }

    if (b.sound !== undefined && b.sound !== null && typeof b.sound !== 'string') {
      report(`${at}sound`, 'must be a string like "0x1F2"');
    } else if (sound && !isUShort(sound)) {
      report(`${at}sound`, `sound '${sound}' is not a number like 0x1F2`);
    }

    if (b.items !== undefined && b.items !== null && !Array.isArray(b.items)) {
      report(`${at}items`, 'must be a list of graphics like ["0x398C"]');
    }

    checkEnum(b, 'caster', ['any', 'self', 'others', ''], at, report);

    if (b.area !== undefined && b.area !== null) {
      if (typeof b.area !== 'object' || Array.isArray(b.area)) {
        report(`${at}area`, 'must be { "base": 1, "perMagery": 15 }');
      } else {
        checkNumber(b.area, 'base', `${at}area.`, report);
        checkNumber(b.area, 'perMagery', `${at}area.`, report);
      }
    }

    const unused = (keys: string[], why: string) => {
      for (const k of keys) {
        const v = b[k];

        if (v !== undefined && v !== null && v !== '' && !(Array.isArray(v) && v.length === 0)) {
          report(`${at}${k}`, why);
        }
      }
    };

    if (buff) {
      // A buff binding keeps its attach effect on the character while the buff is up.
      if (!isBuff(buff)) {
        report(`${at}buff`, `unknown buff '${buff}' (use a buff icon name like Bless, or its number)`);
      }

      if (isNum(b.particle) || hasGraphic) {
        report(row, "a buff binding matches the buff, so 'particle' and 'graphic' are ignored");
      }

      unused(['sound', 'caster', 'area', 'items'], 'does not apply to a buff binding and is ignored');

      if (impact) {
        report(`${at}impact`, "a buff binding only uses 'attach', so 'impact' is ignored");
        impact = '';
      }

      if (!attach) {
        report(row, "a buff binding needs an 'attach' effect");
      }
    } else if (items.length) {
      // An item binding keeps its attach effect on every ground item with one of its graphics.
      items.forEach((g, n) => {
        if (typeof g !== 'string' || !isUShort(g)) {
          report(`${at}items[${n}]`, `'${g}' is not a graphic like 0x398C`);
        }
      });

      if (isNum(b.particle) || hasGraphic) {
        report(row, "an item binding matches its items, so 'particle' and 'graphic' are ignored");
      }

      unused(['sound', 'caster', 'area'], 'does not apply to an item binding and is ignored');

      if (impact) {
        report(`${at}impact`, "an item binding only uses 'attach', so 'impact' is ignored");
        impact = '';
      }

      if (!attach) {
        report(row, "an item binding needs an 'attach' effect");
      }
    } else if (!isNum(b.particle) && !hasGraphic) {
      if (sound) {
        // A sound-only binding plays its impact effect where the sound plays.
        if (!impact) {
          report(row, "a sound binding plays its 'impact' effect where the sound plays; it needs one");
        }

        if (attach) {
          report(`${at}attach`, "a sound binding only uses 'impact', so 'attach' is ignored");
        }

        const caster = typeof b.caster === 'string' ? b.caster.trim().toLowerCase() : '';

        if (b.area && caster !== 'self') {
          report(`${at}area`, "needs caster 'self' (only your own Magery is known), so it is ignored");
        }
      } else {
        report(row, "needs a 'particle', 'graphic', 'sound', 'buff' or 'items' to match");
      }
    } else {
      unused(['caster', 'area'], 'only applies to sound-only bindings and is ignored');

      if (!attach && !impact) {
        report(row, "needs an 'attach' or 'impact' effect");
      }
    }

    const lowerIds = new Set([...effectIds].map((id) => id.toLowerCase()));

    if (attach && !(sound && !buff && !items.length && !isNum(b.particle) && !hasGraphic) && !lowerIds.has(attach.toLowerCase())) {
      report(`${at}attach`, `attach effect '${attach}' not found`);
    }

    if (impact && !lowerIds.has(impact.toLowerCase())) {
      report(`${at}impact`, `impact effect '${impact}' not found`);
    }
  });
}

export function validateConfig(data: any, report: Report): void {
  if (data === null || typeof data !== 'object' || Array.isArray(data)) {
    report('', 'config.json must be an object');

    return;
  }

  for (const k of ['maxParticles', 'maxLights', 'daylightIntensity', 'interiorScale', 'interiorIntensity', 'lightBands']) {
    checkNumber(data, k, '', report);
  }

  for (const k of ['enabled', 'pixelSnap', 'logStats']) {
    checkBool(data, k, '', report);
  }
}

/** The id the game uses for an effect document: "id" in the file, else the file name. */
export function effectId(doc: Pick<Doc, 'id' | 'data'>): string {
  const id = doc.data && typeof doc.data.id === 'string' ? doc.data.id.trim() : '';

  return id || doc.id;
}

export function validateAll(docs: Doc[], textures: TextureSizes): Issue[] {
  const issues: Issue[] = [];
  const effects = docs.filter((d) => d.kind === 'effect');
  const ids = new Map<string, string[]>();

  for (const d of effects) {
    const id = effectId(d);
    const key = id.toLowerCase();
    ids.set(key, [...(ids.get(key) ?? []), d.path]);
  }

  for (const d of docs) {
    const report: Report = (at, message) => issues.push({ doc: d.path, at, message });

    if (d.parseError) {
      report('', d.parseError);
      continue;
    }

    if (d.kind === 'effect') {
      validateEffect(d.data, textures, report);

      const same = ids.get(effectId(d).toLowerCase()) ?? [];

      if (same.length > 1) {
        report('id', `effect id '${effectId(d)}' is defined more than once (${same.join(', ')}); the game keeps the last one`);
      }
    } else if (d.kind === 'bindings') {
      validateBindings(d.data, new Set(effects.map(effectId)), report);
    } else {
      validateConfig(d.data, report);
    }
  }

  return issues;
}
