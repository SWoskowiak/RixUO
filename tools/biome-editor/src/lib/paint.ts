import type { BiomeDoc } from '../types';

type Map = BiomeDoc['map'];

/** Sets every square of the rectangle (any two corners, clipped to the map). True if any changed. */
export function fillRect(map: Map, x0: number, y0: number, x1: number, y1: number, key: string): boolean {
  const left = Math.max(0, Math.min(x0, x1));
  const right = Math.min(map.width - 1, Math.max(x0, x1));
  const bottom = Math.min(map.height - 1, Math.max(y0, y1));
  let changed = false;

  if (left > right) {
    return false;
  }

  for (let y = Math.max(0, Math.min(y0, y1)); y <= bottom; y++) {
    const row = map.rows[y].slice(0, left) + key.repeat(right - left + 1) + map.rows[y].slice(right + 1);

    if (row !== map.rows[y]) {
      map.rows[y] = row;
      changed = true;
    }
  }

  return changed;
}

/** The squares a brush covers when the pointer is over a square; even sizes reach right and down. */
export function brushRect(x: number, y: number, size: number): [number, number, number, number] {
  const before = (size - 1) >> 1;

  return [x - before, y - before, x - before + size - 1, y - before + size - 1];
}

/** Drags the brush from one square to another without leaving gaps. */
export function stroke(map: Map, from: [number, number], to: [number, number], size: number, key: string): boolean {
  const steps = Math.max(Math.abs(to[0] - from[0]), Math.abs(to[1] - from[1]), 1);
  let changed = false;

  for (let i = 0; i <= steps; i++) {
    const x = Math.round(from[0] + ((to[0] - from[0]) * i) / steps);
    const y = Math.round(from[1] + ((to[1] - from[1]) * i) / steps);
    changed = fillRect(map, ...brushRect(x, y, size), key) || changed;
  }

  return changed;
}

/** Replaces the listed squares, for example a whole area. */
export function fillCells(map: Map, cells: number[], key: string): boolean {
  const rows = map.rows.map((r) => r.split(''));
  let changed = false;

  for (const c of cells) {
    const row = rows[(c / map.width) | 0];
    changed ||= row[c % map.width] !== key;
    row[c % map.width] = key;
  }

  rows.forEach((r, y) => (map.rows[y] = r.join('')));

  return changed;
}
