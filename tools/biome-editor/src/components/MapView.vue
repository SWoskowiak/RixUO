<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { brushRect, fillRect, stroke } from '../lib/paint';
import { PLACES } from '../places';
import { areaMap, byKey, changed, currentKey, fillArea, spells, store, ui } from '../store';
import { KIND_INFO, NO_BIOME } from '../types';

type Cell = [number, number];

const MAX_SCALE = 4;
const host = ref<HTMLDivElement>();
const canvas = ref<HTMLCanvasElement>();
const hover = ref<{ tile: Cell; cell: Cell } | null>(null);
const cursor = ref('crosshair');

const map = computed(() => store.doc!.map);
const image = new Image();
let small: ImageBitmap | null = null;
// Screen pixels per tile, and the tile in the top left corner.
let scale = 0;
let fitted = 0;
let left = 0;
let top = 0;
let frame = 0;
let drag: { kind: 'pan'; x: number; y: number } | { kind: 'paint' | 'rect'; key: string; from: Cell; at: Cell } | null = null;
let space = false;
let sizes: ResizeObserver | null = null;

// One pixel per square, stretched over the map.
const tint = document.createElement('canvas');

function paintTint(): void {
  const { width, height, rows } = map.value;
  tint.width = width;
  tint.height = height;
  const g = tint.getContext('2d')!;
  g.clearRect(0, 0, width, height);

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const biome = byKey.value.get(rows[y][x]);

      if (!biome) {
        continue;
      }

      if (ui.view === 'weather') {
        const kind = spells.value[areaMap.value.of[y * width + x]]?.kind;

        if (!kind) {
          continue;
        }

        g.fillStyle = KIND_INFO[kind].color;
      } else {
        g.fillStyle = biome.color;
      }

      g.fillRect(x, y, 1, 1);
    }
  }
}

function draw(): void {
  frame = 0;
  const c = canvas.value;

  if (!c || !scale) {
    return;
  }

  const g = c.getContext('2d')!;
  const ratio = devicePixelRatio;
  const { cell, width, height } = map.value;
  const s = cell * scale;
  const px = (tile: number) => (tile - left) * scale;
  const py = (tile: number) => (tile - top) * scale;

  g.setTransform(ratio, 0, 0, ratio, 0, 0);
  g.fillStyle = '#0c0e11';
  g.fillRect(0, 0, c.width, c.height);

  if (image.complete && image.naturalWidth) {
    const source = small && scale * ratio < 0.4 ? small : image;
    g.imageSmoothingEnabled = scale * ratio < 1;
    g.drawImage(source, px(0), py(0), image.naturalWidth * scale, image.naturalHeight * scale);
  }

  g.imageSmoothingEnabled = false;
  g.globalAlpha = ui.opacity;
  g.drawImage(tint, px(0), py(0), width * s, height * s);
  g.globalAlpha = 1;

  // Grid, then the borders between areas on top of it.
  if (s >= 14) {
    g.strokeStyle = 'rgba(255,255,255,0.10)';
    g.lineWidth = 1;
    g.beginPath();

    for (let x = 0; x <= width; x++) {
      g.moveTo(px(x * cell), py(0));
      g.lineTo(px(x * cell), py(height * cell));
    }

    for (let y = 0; y <= height; y++) {
      g.moveTo(px(0), py(y * cell));
      g.lineTo(px(width * cell), py(y * cell));
    }

    g.stroke();
  }

  const { of, areas } = areaMap.value;
  const looked = ui.cell >= 0 ? of[ui.cell] : -1;

  for (const strong of [false, true]) {
    g.strokeStyle = strong ? '#ffffff' : 'rgba(0,0,0,0.65)';
    g.lineWidth = strong ? 2.5 : 1;
    g.beginPath();

    for (let y = 0; y < height; y++) {
      for (let x = 0; x < width; x++) {
        const a = of[y * width + x];
        const r = x + 1 < width ? of[y * width + x + 1] : -1;
        const d = y + 1 < height ? of[(y + 1) * width + x] : -1;
        const show = (b: number) => a !== b && (!strong || (looked >= 0 && (a === looked || b === looked)));

        if (show(r)) {
          g.moveTo(px((x + 1) * cell), py(y * cell));
          g.lineTo(px((x + 1) * cell), py((y + 1) * cell));
        }

        if (show(d)) {
          g.moveTo(px(x * cell), py((y + 1) * cell));
          g.lineTo(px((x + 1) * cell), py((y + 1) * cell));
        }
      }
    }

    g.stroke();
  }

  g.textAlign = 'center';
  g.textBaseline = 'middle';

  if (ui.view === 'weather') {
    g.fillStyle = '#fff';

    areas.forEach((area, i) => {
      const kind = spells.value[i]?.kind;

      if (kind) {
        g.font = `${Math.round(Math.min(34, Math.max(14, s * 1.3)))}px system-ui, sans-serif`;
        g.fillText(KIND_INFO[kind].icon, px((area.midX + 0.5) * cell), py((area.midY + 0.5) * cell));
      }
    });
  }

  if (ui.names) {
    g.font = '600 12px system-ui, sans-serif';
    g.lineWidth = 3;
    g.lineJoin = 'round';
    g.strokeStyle = 'rgba(0,0,0,0.8)';
    g.fillStyle = '#fff';

    for (const [name, x, y] of PLACES) {
      g.strokeText(name, px(x), py(y));
      g.fillText(name, px(x), py(y));
    }
  }

  // What the tool would change.
  const at = hover.value?.cell;

  if (at && ui.tool !== 'look' && drag?.kind !== 'pan') {
    const rect =
      drag?.kind === 'rect'
        ? ([Math.min(drag.from[0], at[0]), Math.min(drag.from[1], at[1]), Math.max(drag.from[0], at[0]), Math.max(drag.from[1], at[1])] as const)
        : ui.tool === 'paint'
          ? brushRect(...at, ui.size)
          : ([...at, ...at] as const);
    const biome = byKey.value.get(drag?.key ?? currentKey.value);
    const box = [px(rect[0] * cell), py(rect[1] * cell), (rect[2] - rect[0] + 1) * s, (rect[3] - rect[1] + 1) * s] as const;
    g.fillStyle = biome?.color ?? '#000';
    g.globalAlpha = 0.5;
    g.fillRect(...box);
    g.globalAlpha = 1;
    g.strokeStyle = '#fff';
    g.lineWidth = 1.5;
    g.strokeRect(...box);
  }
}

function redraw(): void {
  frame ||= requestAnimationFrame(draw);
}

const fitScale = () => Math.min(host.value!.clientWidth / (map.value.width * map.value.cell), host.value!.clientHeight / (map.value.height * map.value.cell));

function clampView(): void {
  const { cell, width, height } = map.value;
  const limit = (at: number, size: number, view: number) =>
    size * scale <= view ? (size - view / scale) / 2 : Math.min(size - view / scale, Math.max(0, at));
  left = limit(left, width * cell, host.value!.clientWidth);
  top = limit(top, height * cell, host.value!.clientHeight);
}

function resize(): void {
  const c = canvas.value!;
  const wasFit = !scale || scale <= fitted * 1.001;
  c.width = Math.round(host.value!.clientWidth * devicePixelRatio);
  c.height = Math.round(host.value!.clientHeight * devicePixelRatio);
  fitted = fitScale();

  if (wasFit) {
    scale = fitted;
  }

  clampView();
  redraw();
}

function zoom(factor: number, x: number, y: number): void {
  const next = Math.min(MAX_SCALE, Math.max(fitted, scale * factor));
  left += x / scale - x / next;
  top += y / scale - y / next;
  scale = next;
  clampView();
  redraw();
}

function zoomButton(factor: number): void {
  if (factor) {
    zoom(factor, host.value!.clientWidth / 2, host.value!.clientHeight / 2);
  } else {
    zoom(0, 0, 0);
  }
}

function locate(e: PointerEvent): { tile: Cell; cell: Cell } | null {
  const box = canvas.value!.getBoundingClientRect();
  const x = Math.floor((e.clientX - box.left) / scale + left);
  const y = Math.floor((e.clientY - box.top) / scale + top);
  const { cell, width, height } = map.value;

  return x < 0 || y < 0 || x >= width * cell || y >= height * cell ? null : { tile: [x, y], cell: [Math.floor(x / cell), Math.floor(y / cell)] };
}

function onDown(e: PointerEvent): void {
  if (drag) {
    return;
  }

  canvas.value!.setPointerCapture(e.pointerId);

  if (e.button === 1 || (e.button === 0 && space)) {
    drag = { kind: 'pan', x: e.clientX, y: e.clientY };
    cursor.value = 'grabbing';

    return;
  }

  const at = locate(e)?.cell;

  if (!at || (e.button !== 0 && e.button !== 2)) {
    return;
  }

  const index = at[1] * map.value.width + at[0];

  if (e.button === 0 && e.altKey) {
    ui.biome = byKey.value.get(map.value.rows[at[1]][at[0]])?.id ?? '';

    return;
  }

  if (ui.tool === 'look') {
    ui.cell = index;
    ui.biome = byKey.value.get(map.value.rows[at[1]][at[0]])?.id ?? ui.biome;

    if (e.button === 0) {
      drag = { kind: 'pan', x: e.clientX, y: e.clientY };
    }

    return;
  }

  // The right button always rubs out.
  const key = e.button === 2 ? NO_BIOME : currentKey.value;

  if (ui.tool === 'fill' && e.button === 0) {
    fillArea(index);
  } else if (ui.tool === 'rect') {
    drag = { kind: 'rect', key, from: at, at };
  } else {
    drag = { kind: 'paint', key, from: at, at };
    stroke(map.value, at, at, ui.size, key);
  }
}

function onMove(e: PointerEvent): void {
  const at = locate(e);
  hover.value = at;

  if (drag?.kind === 'pan') {
    left -= (e.clientX - drag.x) / scale;
    top -= (e.clientY - drag.y) / scale;
    drag.x = e.clientX;
    drag.y = e.clientY;
    clampView();
  } else if (drag && at) {
    if (drag.kind === 'paint') {
      stroke(map.value, drag.at, at.cell, ui.size, drag.key);
    }

    drag.at = at.cell;
  }

  redraw();
}

function onUp(): void {
  if (drag?.kind === 'rect') {
    fillRect(map.value, ...drag.from, ...drag.at, drag.key);
  }

  if (drag && drag.kind !== 'pan') {
    changed();
  }

  drag = null;
  cursor.value = 'crosshair';
  redraw();
}

function onWheel(e: WheelEvent): void {
  const box = canvas.value!.getBoundingClientRect();
  zoom(Math.exp(-e.deltaY * 0.0015), e.clientX - box.left, e.clientY - box.top);
}

function onKey(e: KeyboardEvent): void {
  if (e.code !== 'Space' || (e.target as HTMLElement).closest('input, select, button')) {
    return;
  }

  space = e.type === 'keydown';
  cursor.value = space ? 'grab' : 'crosshair';
  e.preventDefault();
}

const hoverText = computed(() => {
  if (!hover.value) {
    return 'Wheel zooms · middle button or Space moves the map · right button erases · Alt+click picks a biome';
  }

  const [x, y] = hover.value.cell;
  const biome = byKey.value.get(map.value.rows[y][x]);
  const kind = spells.value[areaMap.value.of[y * map.value.width + x]]?.kind;

  return `${hover.value.tile.join(', ')} · ${biome?.name ?? 'No weather'}${biome ? ` · ${kind ? KIND_INFO[kind].name : 'Clear'}` : ''}`;
});

watch([() => map.value.rows.join(), byKey, spells, () => ui.view, () => store.doc?.biomes.map((b) => b.color).join()], () => {
  paintTint();
  redraw();
});
watch(() => [ui.opacity, ui.names, ui.cell, ui.tool, ui.size, ui.biome], redraw);

onMounted(() => {
  image.onload = async () => {
    redraw();
    small = await createImageBitmap(image, { resizeWidth: image.naturalWidth / 4, resizeHeight: image.naturalHeight / 4, resizeQuality: 'high' });
    redraw();
  };
  image.src = '/worldmap.webp';
  paintTint();
  sizes = new ResizeObserver(resize);
  sizes.observe(host.value!);
  window.addEventListener('keydown', onKey);
  window.addEventListener('keyup', onKey);
});

onBeforeUnmount(() => {
  sizes?.disconnect();
  small?.close();
  cancelAnimationFrame(frame);
  window.removeEventListener('keydown', onKey);
  window.removeEventListener('keyup', onKey);
});
</script>

<template>
  <div ref="host" class="map">
    <canvas
      ref="canvas"
      :style="{ cursor }"
      @pointerdown="onDown"
      @pointermove="onMove"
      @pointerup="onUp"
      @pointercancel="onUp"
      @pointerleave="((hover = null), redraw())"
      @wheel.prevent="onWheel"
      @contextmenu.prevent
      @mousedown.middle.prevent
    />
    <div class="map-info">{{ hoverText }}</div>
    <div class="map-zoom">
      <button title="Zoom in" @click="zoomButton(1.5)">+</button>
      <button title="Zoom out" @click="zoomButton(1 / 1.5)">−</button>
      <button title="Show the whole map" @click="zoomButton(0)">⤢</button>
    </div>
  </div>
</template>
