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
    case 'leaf':
      // Shades in the game; here only its outline.
      return alphaDigits(
        30,
        ('00099' + '99000' + '00000' + '00000' + '00900' + '00900' +
          '08790' + '09780' + '09990' + '00000' + '09700' + '00790' +
          '87800' + '00878' + '67779' + '99886' + '08800' + '00880' +
          '60000' + '00006' + '08880' + '00000' + '06000' + '00060').replace(/[1-9]/g, '9')
      );
    case 'chunk':
      // Shades in the game; here only its outline.
      return alphaDigits(
        20,
        ('00980' + '00000' + '09900' + '00000' +
          '09875' + '09980' + '98800' + '00980' +
          '98765' + '98776' + '08750' + '09865' +
          '08654' + '07654' + '00754' + '00754' +
          '00540' + '00000' + '00040' + '00000').replace(/[1-9]/g, '9')
      );
    case 'gust':
      return alphaDigits(
        56,
        '00000000000000' + '00000000000000' + '00000000066000' + '00000000003000' +
          '00000000000000' + '00000000077000' + '00000000600600' + '00000000000300' +
          '00000000000000' + '00000000000700' + '00000000060060' + '00000000000030' +
          '36799900000000' + '03679999999900' + '00003677999600' + '00000000036300' +
          '00000000000000' + '00000000000000' + '00000000000000' + '00000000000000' +
          '00036790000000' + '00000036799000' + '00000000036760' + '00000000000000'
      );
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
