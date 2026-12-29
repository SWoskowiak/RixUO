// Draws the built-in textures the way ParticleImage.CreateBuiltins does, for thumbnails.

import { BUILTIN_TEXTURES } from './schema';

type Pixels = { width: number; height: number; alpha: (x: number, y: number) => number };

function square(n: number): Pixels {
  return { width: n, height: n, alpha: () => 255 };
}

function mask(n: number, bits: string): Pixels {
  return { width: n, height: n, alpha: (x, y) => (bits[y * n + x] === '1' ? 255 : 0) };
}

/** Rows of alpha digits, 0 (clear) to 9 (opaque), `width` per row. */
function alphaDigits(width: number, digits: string): Pixels {
  return {
    width,
    height: digits.length / width,
    alpha: (x, y) => Math.floor(((digits.charCodeAt(y * width + x) - 48) * 255) / 9)
  };
}

function radial(n: number, bands: number, power: number): Pixels {
  const c = (n - 1) * 0.5;

  return {
    width: n,
    height: n,
    alpha: (x, y) => {
      const dx = (x - c) / (c + 0.5);
      const dy = (y - c) / (c + 0.5);
      let f = Math.pow(Math.max(0, 1 - Math.sqrt(dx * dx + dy * dy)), power);

      if (bands > 0) {
        f = Math.ceil(f * bands) / bands;
      }

      return Math.round(Math.min(1, Math.max(0, f)) * 255);
    }
  };
}

function builtin(name: string, lightBands: number): Pixels | null {
  switch (name) {
    case 'px1':
      return square(1);
    case 'px2':
      return square(2);
    case 'px3':
      return square(3);
    case 'px4':
      return square(4);
    case 'plus3':
      return mask(3, '010111010');
    case 'plus5':
      return mask(5, '0010000100111110010000100');
    case 'diamond5':
      return mask(5, '0010001110111110111000100');
    case 'streak6':
      return alphaDigits(2, '02' + '04' + '06' + '70' + '80' + '90');
    case 'streak10':
      return alphaDigits(2, '01' + '02' + '03' + '04' + '06' + '70' + '70' + '80' + '90' + '90');
    case 'ripple':
      return alphaDigits(21, '0000000' + '0066600' + '0333330' + '0099900' + '0600060' + '3000003' + '0000000' + '0066600' + '0333330');
    case 'soft8':
      return radial(8, 0, 1.5);
    case 'soft16':
      return radial(16, 0, 1.5);
    case 'light':
      return radial(128, lightBands, 2);
    default:
      return null;
  }
}

const cache = new Map<string, string>();

/** A PNG data URL of a built-in texture (white with alpha), or null if the name is not built in. */
export function builtinDataUrl(name: string, lightBands = 0): string | null {
  const key = `${name}:${lightBands}`;
  const hit = cache.get(key);

  if (hit) {
    return hit;
  }

  const px = builtin(name, lightBands);

  if (!px || typeof document === 'undefined') {
    return null;
  }

  const canvas = document.createElement('canvas');
  canvas.width = px.width;
  canvas.height = px.height;
  const ctx = canvas.getContext('2d')!;
  const img = ctx.createImageData(px.width, px.height);

  for (let y = 0; y < px.height; y++) {
    for (let x = 0; x < px.width; x++) {
      const i = (y * px.width + x) * 4;
      img.data[i] = 255;
      img.data[i + 1] = 255;
      img.data[i + 2] = 255;
      img.data[i + 3] = px.alpha(x, y);
    }
  }

  ctx.putImageData(img, 0, 0);
  const url = canvas.toDataURL('image/png');
  cache.set(key, url);

  return url;
}

export function builtinSize(name: string): { width: number; height: number } | null {
  const px = builtin(name, 0);

  return px ? { width: px.width, height: px.height } : null;
}

export const BUILTIN_NAMES: readonly string[] = BUILTIN_TEXTURES;
