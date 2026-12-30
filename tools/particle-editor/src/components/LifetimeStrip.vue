<script setup lang="ts">
import { onMounted, ref, watch } from 'vue';
import { api } from '../lib/api';
import { builtinDataUrl } from '../lib/builtins';
import { evaluateCurve, gradientLut } from '../lib/lut';
import { store } from '../store';
import type { EmitterFile } from '../types';

// One particle drawn at evenly spaced points of its life: texture frame, colour gradient,
// alpha and size curves, blend mode. A quick look, not a simulation: test motion in game.

const props = defineProps<{ emitter: EmitterFile }>();

const SAMPLES = 10;
const ZOOM = 3;
const CELL = 40;

const canvas = ref<HTMLCanvasElement | null>(null);
const images = new Map<string, HTMLImageElement>();

function imageFor(name: string): HTMLImageElement | null {
  const custom = store.textures.find((t) => t.name.toLowerCase() === name.toLowerCase());
  const url = custom ? api.textureUrl(custom) : builtinDataUrl(name);

  if (!url) {
    return null;
  }

  let img = images.get(url);

  if (!img) {
    img = new Image();
    img.onload = draw;
    img.src = url;
    images.set(url, img);
  }

  return img.complete && img.naturalWidth > 0 ? img : null;
}

function mid(r: number[] | undefined, fallback: number): number {
  if (!Array.isArray(r) || r.length === 0) {
    return fallback;
  }

  return r.length > 1 ? (r[0] + r[1]) / 2 : r[0];
}

function draw(): void {
  const c = canvas.value;

  if (!c) {
    return;
  }

  const e = props.emitter ?? {};
  const ctx = c.getContext('2d')!;
  ctx.globalCompositeOperation = 'source-over';
  ctx.globalAlpha = 1;
  ctx.fillStyle = '#0d0f12';
  ctx.fillRect(0, 0, c.width, c.height);

  const img = imageFor((typeof e.texture === 'string' && e.texture.trim()) || 'px2');

  if (!img) {
    return;
  }

  const frames = Math.max(1, Math.min(256, Math.floor(Number(e.frames) || 1)));
  const fw = Math.floor(img.naturalWidth / frames) || img.naturalWidth;
  const fh = img.naturalHeight;
  const lut = gradientLut(e.color, Number(e.colorSteps) || 0);
  const size = mid(e.size, 1);
  const tmp = document.createElement('canvas');
  const tctx = tmp.getContext('2d')!;

  for (let i = 0; i < SAMPLES; i++) {
    const t = i / (SAMPLES - 1);
    const col = lut[Math.round(t * 63)];
    const alpha = (col.a / 255) * Math.min(1, Math.max(0, evaluateCurve(e.alphaOverLife, t)));
    const scale = Math.max(0, size * evaluateCurve(e.sizeOverLife, t));
    const frame = e.frameMode === 'random' || e.frameMode === 'fps' ? i % frames : Math.min(frames - 1, Math.floor(t * frames));
    const w = Math.max(1, Math.round(fw * scale)) * ZOOM;
    const h = Math.max(1, Math.round(fh * scale)) * ZOOM;
    // Rising out of the ground: only the top rows show, above a bottom edge that stays put.
    const rows = Math.round(fh * Math.min(1, Math.max(0, evaluateCurve(e.riseOverLife, t))));

    if (rows <= 0) {
      continue;
    }

    const shown = Math.max(1, Math.round((h * rows) / fh));

    // Tint the frame: copy it, then fill its opaque pixels with the colour.
    tmp.width = w;
    tmp.height = shown;
    tctx.imageSmoothingEnabled = false;
    tctx.globalCompositeOperation = 'source-over';
    tctx.drawImage(img, frame * fw, 0, fw, rows, 0, 0, w, shown);
    tctx.globalCompositeOperation = 'source-in';
    const b = Math.max(0, Number(e.brightness ?? 1));
    tctx.fillStyle = `rgb(${Math.min(255, col.r * b)}, ${Math.min(255, col.g * b)}, ${Math.min(255, col.b * b)})`;
    tctx.fillRect(0, 0, w, shown);

    ctx.globalAlpha = alpha;
    ctx.globalCompositeOperation = e.blend === 'alpha' || (e.blend as string) === 'normal' ? 'source-over' : 'lighter';
    ctx.imageSmoothingEnabled = false;
    const cx = i * CELL + CELL / 2;
    const cy = CELL / 2;
    ctx.drawImage(tmp, Math.round(cx - w / 2), Math.round(cy + h / 2 - shown));
  }
}

onMounted(draw);
watch(() => [JSON.stringify(props.emitter), store.revision], draw);
</script>

<template>
  <div class="strip">
    <canvas ref="canvas" :width="SAMPLES * CELL" :height="CELL" />
    <div class="strip-axis small dim"><span>birth</span><span>death</span></div>
  </div>
</template>
