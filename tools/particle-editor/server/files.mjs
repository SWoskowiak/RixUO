// File access for the particle data folder. Everything goes through these helpers so that
// names are validated (no path traversal) and writes are atomic (the game never reads a
// half-written file: it sees a rename of a complete file).

import { createHash, randomBytes } from 'node:crypto';
import { promises as fs } from 'node:fs';
import { join, resolve, sep } from 'node:path';

/** Effect ids and texture names: letters, digits, _ - . ; no path separators, no leading dot. */
export const NAME_PATTERN = /^[A-Za-z0-9_-][A-Za-z0-9_.-]{0,63}$/;

export const MAX_JSON_BYTES = 1024 * 1024;
export const MAX_PNG_BYTES = 4 * 1024 * 1024;
export const MAX_TEXTURE_SIZE = 1024;

export function isValidName(name) {
  return typeof name === 'string' && NAME_PATTERN.test(name) && !name.includes('..');
}

export function hashOf(buffer) {
  return createHash('sha1').update(buffer).digest('hex').slice(0, 16);
}

/** Resolves a path inside root and refuses anything that escapes it. */
export function inside(root, ...parts) {
  const base = resolve(root);
  const full = resolve(base, ...parts);

  if (full !== base && !full.startsWith(base + sep)) {
    throw new Error('path escapes the data folder');
  }

  return full;
}

export async function readIfExists(path) {
  try {
    return await fs.readFile(path);
  } catch (err) {
    if (err.code === 'ENOENT') {
      return null;
    }

    throw err;
  }
}

/** Writes via a temporary file in the same folder, then renames it over the target. */
export async function writeAtomic(path, data) {
  const dir = resolve(path, '..');
  await fs.mkdir(dir, { recursive: true });

  const tmp = join(dir, `.${randomBytes(6).toString('hex')}.tmp`);

  try {
    await fs.writeFile(tmp, data);
    await renameWithRetry(tmp, path);
  } catch (err) {
    await fs.rm(tmp, { force: true });
    throw err;
  }
}

// Windows can briefly refuse a rename while another process (the game's watcher, an
// antivirus scan) has the target open.
async function renameWithRetry(from, to) {
  for (let attempt = 0; ; attempt++) {
    try {
      await fs.rename(from, to);

      return;
    } catch (err) {
      if (attempt >= 8 || !['EPERM', 'EBUSY', 'EACCES'].includes(err.code)) {
        throw err;
      }

      await new Promise((r) => setTimeout(r, 25 * (attempt + 1)));
    }
  }
}

/** Width and height from a PNG's IHDR chunk, or null if the bytes are not a PNG. */
export function pngSize(buffer) {
  const signature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

  if (!buffer || buffer.length < 24 || !signature.every((b, i) => buffer[i] === b)) {
    return null;
  }

  if (buffer.toString('ascii', 12, 16) !== 'IHDR') {
    return null;
  }

  return { width: buffer.readUInt32BE(16), height: buffer.readUInt32BE(20) };
}
