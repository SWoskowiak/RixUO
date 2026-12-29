// Same sampling as CurveLut / GradientLut in ParticleDefinitions.cs, so previews match the game.

import type { Curve, GradientKey } from '../types';

export const LUT_SIZE = 64;

export interface Rgba {
  r: number;
  g: number;
  b: number;
  a: number;
}

const HEX = /^#?([0-9a-f]{6}|[0-9a-f]{8})$/i;

export function isColor(s: unknown): s is string {
  return typeof s === 'string' && HEX.test(s.trim());
}

/** "#rrggbb" or "#rrggbbaa" to 0..255 channels; null when malformed. */
export function parseColor(s: string | undefined | null): Rgba | null {
  if (s == null || s.trim() === '') {
    return { r: 255, g: 255, b: 255, a: 255 };
  }

  const m = HEX.exec(s.trim());

  if (!m) {
    return null;
  }

  const hex = m[1];
  const v = (i: number) => parseInt(hex.slice(i, i + 2), 16);

  return { r: v(0), g: v(2), b: v(4), a: hex.length === 8 ? v(6) : 255 };
}

const h2 = (n: number) => Math.round(Math.min(255, Math.max(0, n))).toString(16).padStart(2, '0');

export function formatColor(c: Rgba): string {
  return `#${h2(c.r)}${h2(c.g)}${h2(c.b)}${c.a >= 255 ? '' : h2(c.a)}`;
}

export function cssColor(c: Rgba): string {
  return `rgba(${c.r}, ${c.g}, ${c.b}, ${(c.a / 255).toFixed(3)})`;
}

function validKeys(keys: Curve | undefined): [number, number][] {
  return (keys ?? [])
    .filter((k) => Array.isArray(k) && k.length === 2 && k.every((n) => typeof n === 'number' && isFinite(n)))
    .map((k) => [Math.min(1, Math.max(0, k[0])), k[1]] as [number, number])
    .sort((a, b) => a[0] - b[0]);
}

/** Piecewise-linear value at t, holding the end values outside the keys. Missing curve = 1. */
export function evaluateCurve(keys: Curve | undefined, t: number): number {
  const k = validKeys(keys);

  if (k.length === 0) {
    return 1;
  }

  if (t <= k[0][0]) {
    return k[0][1];
  }

  for (let i = 1; i < k.length; i++) {
    if (t <= k[i][0]) {
      const span = k[i][0] - k[i - 1][0];
      const f = span <= 0 ? 1 : (t - k[i - 1][0]) / span;

      return k[i - 1][1] + (k[i][1] - k[i - 1][1]) * f;
    }
  }

  return k[k.length - 1][1];
}

/** The 64 colours the game bakes for a gradient (steps > 1 posterises the lifetime). */
export function gradientLut(keys: GradientKey[] | undefined, steps = 0): Rgba[] {
  const sorted = (keys ?? [])
    .filter((k) => k && typeof k.t === 'number')
    .map((k) => ({ t: Math.min(1, Math.max(0, k.t)), c: parseColor(k.c) ?? { r: 255, g: 0, b: 255, a: 255 } }))
    .sort((a, b) => a.t - b.t);

  const white = { r: 255, g: 255, b: 255, a: 255 };
  const out: Rgba[] = [];

  for (let i = 0; i < LUT_SIZE; i++) {
    let t = i / (LUT_SIZE - 1);

    if (sorted.length === 0) {
      out.push(white);
      continue;
    }

    if (steps > 1) {
      t = Math.min(Math.floor(t * steps) / (steps - 1), 1);
    }

    out.push(evaluateGradient(sorted, t));
  }

  return out;
}

function evaluateGradient(keys: { t: number; c: Rgba }[], t: number): Rgba {
  if (t <= keys[0].t) {
    return keys[0].c;
  }

  for (let i = 1; i < keys.length; i++) {
    if (t <= keys[i].t) {
      const a = keys[i - 1];
      const b = keys[i];
      const span = b.t - a.t;
      const f = span <= 0 ? 1 : (t - a.t) / span;
      const lerp = (x: number, y: number) => x + (y - x) * f;

      return { r: lerp(a.c.r, b.c.r), g: lerp(a.c.g, b.c.g), b: lerp(a.c.b, b.c.b), a: lerp(a.c.a, b.c.a) };
    }
  }

  return keys[keys.length - 1].c;
}
