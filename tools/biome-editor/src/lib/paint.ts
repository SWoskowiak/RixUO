import { NO_WATER, WATER_SQUARES, type BiomeDoc } from '../types';

type Map = BiomeDoc['map'];

/** Tiles along one side of the squares that the waters are kept in now. */
export const waterCell = (map: Map) => map.waterCell ?? map.cell;

/** The same once they are painted on: the smallest there are, if that goes into what there is. */
const finest = (map: Map) => (waterCell(map) % WATER_SQUARES[0] ? waterCell(map) : WATER_SQUARES[0]);

/** The sizes of square to paint water in on this map. */
export function waterSquares(map: Map): number[] {
  const sizes = WATER_SQUARES.filter((s) => s % finest(map) === 0);

  return sizes.length ? sizes : [finest(map)];
}

/** The painted waters as a map of their own, to paint on, in the smallest squares; made when there are none yet. */
export function waterLayer(map: Map): Map {
  const cell = finest(map);
  const times = waterCell(map) / cell;
  const width = (map.width * map.cell) / cell;
  const height = (map.height * map.cell) / cell;

  if (!map.waters || times !== 1) {
    const rows = map.waters?.flatMap((r) => Array<string>(times).fill(r.replace(/./g, (c) => c.repeat(times))));
    // After the rest, in this order.
    delete map.waters;
    delete map.waterCell;
    map.waterCell = cell;
    map.waters = rows ?? Array<string>(height).fill(NO_WATER.repeat(width));
  }

  return { cell, width, height, rows: map.waters };
}

/** Leaves the waters out again when nothing is painted. */
export function dropEmptyWaters(map: Map): void {
  if (map.waters?.every((r) => r === NO_WATER.repeat(r.length))) {
    delete map.waters;
    delete map.waterCell;
  }
}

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

/** The same in squares that are each so many of the map's a side. */
export function fillSquares(map: Map, x0: number, y0: number, x1: number, y1: number, key: string, each: number): boolean {
  const from = (a: number, b: number) => Math.min(a, b) * each;
  const to = (a: number, b: number) => (Math.max(a, b) + 1) * each - 1;

  return fillRect(map, from(x0, x1), from(y0, y1), to(x0, x1), to(y0, y1), key);
}

/** The squares a brush covers when the pointer is over a square; even sizes reach right and down. */
export function brushRect(x: number, y: number, size: number): [number, number, number, number] {
  const before = (size - 1) >> 1;

  return [x - before, y - before, x - before + size - 1, y - before + size - 1];
}

/** Drags the brush from one square to another without leaving gaps. The squares can each be several of the map's a side. */
export function stroke(map: Map, from: [number, number], to: [number, number], size: number, key: string, each = 1): boolean {
  const steps = Math.max(Math.abs(to[0] - from[0]), Math.abs(to[1] - from[1]), 1);
  let changed = false;

  for (let i = 0; i <= steps; i++) {
    const x = Math.round(from[0] + ((to[0] - from[0]) * i) / steps);
    const y = Math.round(from[1] + ((to[1] - from[1]) * i) / steps);
    changed = fillSquares(map, ...brushRect(x, y, size), key, each) || changed;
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
