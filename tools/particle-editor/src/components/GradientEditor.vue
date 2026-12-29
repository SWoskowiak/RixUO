<script setup lang="ts">
import { computed, ref } from 'vue';
import { cssColor, formatColor, gradientLut, parseColor } from '../lib/lut';
import type { GradientKey } from '../types';
import NumField from './NumField.vue';

// Colour over life. The bar shows the 64 colours the game bakes, posterised by "steps".
// Click the bar to add a stop, drag a stop's handle to move it.

const props = defineProps<{
  modelValue: GradientKey[] | undefined;
  steps: number | undefined;
}>();

const emit = defineEmits<{
  'update:modelValue': [value: GradientKey[] | undefined];
  'update:steps': [value: number | undefined];
}>();

const bar = ref<HTMLDivElement | null>(null);
const selected = ref(0);
const dragging = ref(-1);

const stops = computed<GradientKey[]>(() => (Array.isArray(props.modelValue) ? props.modelValue : []));
const lut = computed(() => gradientLut(props.modelValue, props.steps ?? 0));
const cells = computed(() => lut.value.map(cssColor));

const current = computed(() => stops.value[selected.value]);
const currentRgba = computed(() => parseColor(current.value?.c) ?? { r: 255, g: 0, b: 255, a: 255 });

function copy(): GradientKey[] {
  return stops.value.map((s) => ({ t: s.t, c: s.c }));
}

function commit(next: GradientKey[]): void {
  emit('update:modelValue', next.length ? next : undefined);
}

function tAt(e: PointerEvent | MouseEvent): number {
  const r = bar.value!.getBoundingClientRect();

  return Math.round(Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)) * 1000) / 1000;
}

function addAt(e: MouseEvent): void {
  const t = tAt(e);
  const c = gradientLut(props.modelValue, 0)[Math.round(t * 63)];
  const next = copy();
  next.push({ t, c: formatColor(c) });
  next.sort((a, b) => a.t - b.t);
  commit(next);
  selected.value = next.findIndex((s) => s.t === t);
}

function onHandleDown(i: number, e: PointerEvent): void {
  selected.value = i;
  dragging.value = i;
  (e.target as Element).setPointerCapture(e.pointerId);
}

function onHandleMove(e: PointerEvent): void {
  if (dragging.value < 0) {
    return;
  }

  const next = copy();
  next[dragging.value].t = tAt(e);
  commit(next);
}

function onHandleUp(): void {
  if (dragging.value >= 0) {
    // Sort once the drag ends and keep the same stop selected.
    const next = copy();
    const moved = next[dragging.value];
    next.sort((a, b) => a.t - b.t);
    commit(next);
    selected.value = next.indexOf(moved);
  }

  dragging.value = -1;
}

function setRgb(hex: string): void {
  const rgb = parseColor(hex);

  if (!rgb || !current.value) {
    return;
  }

  const next = copy();
  next[selected.value].c = formatColor({ ...rgb, a: currentRgba.value.a });
  commit(next);
}

function setAlpha(a: number): void {
  if (!current.value) {
    return;
  }

  const next = copy();
  next[selected.value].c = formatColor({ ...currentRgba.value, a });
  commit(next);
}

function setT(t: number | undefined): void {
  if (t === undefined || !current.value) {
    return;
  }

  const next = copy();
  const moved = next[selected.value];
  moved.t = Math.min(1, Math.max(0, t));
  next.sort((a, b) => a.t - b.t);
  commit(next);
  selected.value = next.indexOf(moved);
}

function setHex(hex: string): void {
  if (!current.value) {
    return;
  }

  const next = copy();
  next[selected.value].c = hex.trim();
  commit(next);
}

function remove(): void {
  const next = copy();
  next.splice(selected.value, 1);
  commit(next);
  selected.value = Math.max(0, selected.value - 1);
}

const rgbHex = computed(() => formatColor({ ...currentRgba.value, a: 255 }));
</script>

<template>
  <div class="gradient">
    <div ref="bar" class="gradient-bar checker" title="click to add a colour stop" @click="addAt">
      <div v-for="(c, i) in cells" :key="i" class="cell" :style="{ background: c }" />
    </div>
    <div class="gradient-handles">
      <div
        v-for="(s, i) in stops"
        :key="i"
        class="handle"
        :class="{ sel: i === selected }"
        :style="{ left: `${Math.min(1, Math.max(0, s.t)) * 100}%` }"
        :title="`${s.c} at ${s.t}`"
        @pointerdown="onHandleDown(i, $event)"
        @pointermove="onHandleMove"
        @pointerup="onHandleUp"
        @pointercancel="onHandleUp"
      >
        <span class="swatch checker"><span :style="{ background: cssColor(parseColor(s.c) ?? { r: 255, g: 0, b: 255, a: 255 }) }" /></span>
      </div>
    </div>
    <div v-if="current" class="gradient-stop row">
      <input type="color" :value="rgbHex" title="colour" @input="setRgb(($event.target as HTMLInputElement).value)" />
      <input
        class="hex"
        :value="current.c"
        spellcheck="false"
        title="#rrggbb or #rrggbbaa"
        @change="setHex(($event.target as HTMLInputElement).value)"
      />
      <label class="dim">alpha</label>
      <input
        type="range"
        min="0"
        max="255"
        :value="currentRgba.a"
        @input="setAlpha(Number(($event.target as HTMLInputElement).value))"
      />
      <label class="dim">at</label>
      <NumField :model-value="current.t" :step="0.05" :min="0" :max="1" width="4em" @update:model-value="setT" />
      <button class="link" @click="remove">remove</button>
    </div>
    <div v-else class="dim small">White. Click the bar to add colour stops.</div>
    <div class="row">
      <label class="dim" title="Quantise the gradient into this many colours over the particle's life (0 = smooth)">steps</label>
      <NumField :model-value="steps" placeholder="0" integer :min="0" :max="64" width="4em" @update:model-value="emit('update:steps', $event)" />
      <span class="dim small">0 = smooth; 4–8 gives a palette look</span>
    </div>
  </div>
</template>
