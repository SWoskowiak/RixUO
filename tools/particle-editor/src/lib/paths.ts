import { computed, type WritableComputedRef } from 'vue';

function isEmptyObject(v: unknown): boolean {
  return v !== null && typeof v === 'object' && !Array.isArray(v) && Object.keys(v as object).length === 0;
}

export function getPath(root: any, path: string): any {
  let o = root;

  for (const key of path.split('.')) {
    if (o === null || typeof o !== 'object') {
      return undefined;
    }

    o = o[key];
  }

  return o;
}

/**
 * Sets a dotted path, creating parent objects as needed. Setting undefined (or '') removes
 * the key, and parents left empty are removed too, so cleared fields fall back to defaults
 * instead of leaving "spawn": {} behind.
 */
export function setPath(root: any, path: string, value: unknown): void {
  const keys = path.split('.');
  const parents: any[] = [];
  let o = root;

  for (let i = 0; i < keys.length - 1; i++) {
    if (o[keys[i]] === null || typeof o[keys[i]] !== 'object') {
      if (value === undefined || value === '') {
        return;
      }

      o[keys[i]] = {};
    }

    parents.push(o);
    o = o[keys[i]];
  }

  const last = keys[keys.length - 1];

  if (value === undefined || value === '') {
    if (!(last in o)) {
      return;
    }

    delete o[last];

    for (let i = parents.length - 1; i >= 0 && isEmptyObject(parents[i][keys[i]]); i--) {
      delete parents[i][keys[i]];
    }
  } else {
    o[last] = value;
  }
}

/** A v-model-able ref for a dotted path inside whatever object getRoot returns. */
export function field<T = any>(getRoot: () => any, path: string): WritableComputedRef<T | undefined> {
  return computed({
    get: () => getPath(getRoot(), path) as T | undefined,
    set: (v) => {
      const root = getRoot();

      if (root && typeof root === 'object') {
        setPath(root, path, v);
      }
    }
  });
}

/**
 * Like field, for a value the file may hold as a number or as [min, max]: reads a number as
 * [number] for a RangeField, and writes [value] back as a plain number so fixed values stay
 * as they were written.
 */
export function numberOrRangeField(getRoot: () => any, path: string): WritableComputedRef<number[] | undefined> {
  const raw = field<number | number[]>(getRoot, path);

  return computed({
    get: () => toRange(raw.value),
    set: (v) => {
      raw.value = fromRange(v);
    }
  });
}

/** A number or [min, max] as a range: 2 becomes [2]. */
export function toRange(v: number | number[] | undefined): number[] | undefined {
  return typeof v === 'number' ? [v] : v;
}

/** A range as written to a file: [2] becomes 2, [1, 3] stays. */
export function fromRange(v: number[] | undefined): number | number[] | undefined {
  return Array.isArray(v) && v.length === 1 ? v[0] : v;
}
