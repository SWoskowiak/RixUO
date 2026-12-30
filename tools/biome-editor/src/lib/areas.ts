import { NO_BIOME, type BiomeDoc } from '../types';

/** Squares of one biome that touch along their sides. Each area has weather of its own. */
export interface Area {
  key: string;
  /** Its first square: top row, then left. Names the area for the rolls. */
  x: number;
  y: number;
  /** The square closest to its middle. */
  midX: number;
  midY: number;
  cells: number[];
}

export interface AreaMap {
  areas: Area[];
  /** Index into areas for every square, -1 for none. */
  of: Int32Array;
}

export function findAreas(map: BiomeDoc['map']): AreaMap {
  const { width, height, rows } = map;
  const of = new Int32Array(width * height).fill(-1);
  const areas: Area[] = [];

  for (let start = 0; start < of.length; start++) {
    const key = rows[(start / width) | 0][start % width];

    if (key === NO_BIOME || of[start] >= 0) {
      continue;
    }

    const cells = [start];
    of[start] = areas.length;

    for (let i = 0; i < cells.length; i++) {
      const x = cells[i] % width;
      const y = (cells[i] / width) | 0;

      for (const [nx, ny] of [
        [x - 1, y],
        [x + 1, y],
        [x, y - 1],
        [x, y + 1]
      ]) {
        const n = ny * width + nx;

        if (nx >= 0 && ny >= 0 && nx < width && ny < height && of[n] < 0 && rows[ny][nx] === key) {
          of[n] = areas.length;
          cells.push(n);
        }
      }
    }

    const cx = cells.reduce((s, c) => s + (c % width), 0) / cells.length;
    const cy = cells.reduce((s, c) => s + ((c / width) | 0), 0) / cells.length;
    const far = (c: number) => ((c % width) - cx) ** 2 + (((c / width) | 0) - cy) ** 2;
    const mid = cells.reduce((best, c) => (far(c) < far(best) ? c : best));

    areas.push({ key, x: start % width, y: (start / width) | 0, midX: mid % width, midY: (mid / width) | 0, cells });
  }

  return { areas, of };
}
