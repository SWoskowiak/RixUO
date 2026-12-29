// Writes JSON the way the hand-written files look: two-space indent, with short numeric
// arrays ([0.2, 0.4], [[0, 1], [1, 0]]) and small flat objects ({ "t": 0, "c": "#fff" })
// kept on one line. Output always parses with JSON.parse.

const MAX_INLINE = 96;

function isScalar(v: unknown): boolean {
  return v === null || ['number', 'string', 'boolean'].includes(typeof v);
}

function inline(value: unknown): string | null {
  if (isScalar(value)) {
    return JSON.stringify(value);
  }

  if (Array.isArray(value)) {
    // Numbers, or arrays of number pairs (curves).
    if (value.every((v) => typeof v === 'number' || (Array.isArray(v) && v.every((n) => typeof n === 'number')))) {
      return `[${value.map((v) => JSON.stringify(v).replace(/,/g, ', ')).join(', ')}]`;
    }

    return null;
  }

  if (typeof value === 'object') {
    const entries = Object.entries(value as Record<string, unknown>).filter(([, v]) => v !== undefined);

    if (entries.length === 0) {
      return '{}';
    }

    if (entries.length <= 4 && entries.every(([, v]) => isScalar(v) || (Array.isArray(v) && v.every((n) => typeof n === 'number')))) {
      return `{ ${entries.map(([k, v]) => `${JSON.stringify(k)}: ${inline(v)}`).join(', ')} }`;
    }
  }

  return null;
}

function write(value: unknown, indent: string, keyLength: number): string {
  const one = inline(value);

  if (one !== null && indent.length + keyLength + one.length <= MAX_INLINE) {
    return one;
  }

  const inner = indent + '  ';

  if (Array.isArray(value)) {
    if (value.length === 0) {
      return '[]';
    }

    return `[\n${value.map((v) => inner + write(v === undefined ? null : v, inner, 0)).join(',\n')}\n${indent}]`;
  }

  if (value !== null && typeof value === 'object') {
    const entries = Object.entries(value as Record<string, unknown>).filter(([, v]) => v !== undefined);

    if (entries.length === 0) {
      return '{}';
    }

    return `{\n${entries
      .map(([k, v]) => {
        const key = JSON.stringify(k);

        return `${inner}${key}: ${write(v, inner, key.length + 2)}`;
      })
      .join(',\n')}\n${indent}}`;
  }

  return JSON.stringify(value) ?? 'null';
}

export function formatJson(value: unknown): string {
  return write(value, '', 0) + '\n';
}
