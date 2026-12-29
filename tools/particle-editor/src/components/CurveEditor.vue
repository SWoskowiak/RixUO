<script setup lang="ts">
import { computed, ref } from 'vue';
import { evaluateCurve, LUT_SIZE } from '../lib/lut';

// Keys are [t, value] with t in 0..1 over the particle's life. Click to add a key, drag to
// move it, double-click (or right-click) to remove it. The line is drawn from the same
// 64-entry table the game samples.

const props = withDefaults(
  defineProps<{
    modelValue: number[][] | undefined;
    /** Value range shown when the keys fit inside it. */
    yMin?: number;
    yMax?: number;
    label?: string;
  }>(),
  { yMin: 0, yMax: 1, label: '' }
);

const emit = defineEmits<{ 'update:modelValue': [value: number[][] | undefined] }>();

const W = 260;
const H = 96;
const PAD = 8;

const svg = ref<SVGSVGElement | null>(null);
const dragging = ref(-1);
const held = ref<[number, number] | null>(null);
const hover = ref(-1);

const keys = computed<number[][]>(() =>
  Array.isArray(props.modelValue) ? props.modelValue.filter((k) => Array.isArray(k) && k.length === 2) : []
);

const yRange = computed<[number, number]>(() => {
  if (held.value) {
    return held.value;
  }

  const values = keys.value.map((k) => k[1]);
  let lo = Math.min(props.yMin, ...values);
  let hi = Math.max(props.yMax, ...values);

  if (hi - lo < 1e-6) {
    hi = lo + 1;
  }

  return [lo, hi];
});

const x = (t: number) => PAD + t * (W - PAD * 2);
const y = (v: number) => H - PAD - ((v - yRange.value[0]) / (yRange.value[1] - yRange.value[0])) * (H - PAD * 2);

const line = computed(() => {
  const pts: string[] = [];

  for (let i = 0; i < LUT_SIZE; i++) {
    const t = i / (LUT_SIZE - 1);
    pts.push(`${x(t).toFixed(1)},${y(evaluateCurve(props.modelValue, t)).toFixed(1)}`);
  }

  return pts.join(' ');
});

function toValue(e: PointerEvent | MouseEvent): [number, number] {
  const r = svg.value!.getBoundingClientRect();
  const sx = ((e.clientX - r.left) / r.width) * W;
  const sy = ((e.clientY - r.top) / r.height) * H;
  const t = Math.min(1, Math.max(0, (sx - PAD) / (W - PAD * 2)));
  const [lo, hi] = yRange.value;
  const v = lo + ((H - PAD - sy) / (H - PAD * 2)) * (hi - lo);
  const round = (n: number, d: number) => Math.round(n * 10 ** d) / 10 ** d;

  return [round(t, 3), round(v, 3)];
}

function commit(next: number[][]): void {
  emit('update:modelValue', next.length ? next : undefined);
}

function onDown(e: PointerEvent): void {
  if (e.button !== 0) {
    return;
  }

  const [t, v] = toValue(e);
  const list = keys.value.map((k) => [k[0], k[1]]);

  if (list.length === 0) {
    // Start from the default constant 1 so a first click does not flatten the curve.
    list.push([0, 1], [1, 1]);
  }

  list.push([t, v]);
  list.sort((a, b) => a[0] - b[0]);
  commit(list);
  startDrag(list.findIndex((k) => k[0] === t && k[1] === v), e);
}

function startDrag(i: number, e: PointerEvent): void {
  dragging.value = i;
  held.value = [...yRange.value] as [number, number];
  svg.value!.setPointerCapture(e.pointerId);
}

// Pressing a key captures the pointer for dragging, which sends the browser's dblclick to the
// <svg> instead of the key, so double-clicks are detected from the presses themselves.
const DOUBLE_CLICK_MS = 400;
let lastPress = { index: -1, time: 0, x: 0, y: 0 };

function onKeyDown(i: number, e: PointerEvent): void {
  if (e.button !== 0) {
    return;
  }

  e.stopPropagation();
  const now = performance.now();
  const second = lastPress.index === i && now - lastPress.time < DOUBLE_CLICK_MS && Math.hypot(e.clientX - lastPress.x, e.clientY - lastPress.y) < 6;

  if (second) {
    lastPress.index = -1;
    remove(i);

    return;
  }

  lastPress = { index: i, time: now, x: e.clientX, y: e.clientY };
  startDrag(i, e);
}

function onMove(e: PointerEvent): void {
  if (dragging.value < 0) {
    return;
  }

  const list = keys.value.map((k) => [k[0], k[1]]);
  const i = dragging.value;

  if (!list[i]) {
    return;
  }

  let [t, v] = toValue(e);

  // Keep the key between its neighbours so dragging never reorders keys.
  const lo = i > 0 ? list[i - 1][0] : 0;
  const hi = i < list.length - 1 ? list[i + 1][0] : 1;
  t = Math.min(hi, Math.max(lo, t));
  list[i] = [t, v];
  commit(list);
}

function onUp(): void {
  dragging.value = -1;
  held.value = null;
}

function remove(i: number): void {
  const list = keys.value.map((k) => [k[0], k[1]]);
  list.splice(i, 1);
  commit(list);
}

function setKey(i: number, part: 0 | 1, value: string): void {
  const n = Number(value);

  if (!isFinite(n) || value.trim() === '') {
    return;
  }

  const list = keys.value.map((k) => [k[0], k[1]]);
  list[i][part] = part === 0 ? Math.min(1, Math.max(0, n)) : n;
  list.sort((a, b) => a[0] - b[0]);
  commit(list);
}

const showTable = ref(false);
</script>

<template>
  <div class="curve">
    <svg
      ref="svg"
      :viewBox="`0 0 ${W} ${H}`"
      :width="W"
      :height="H"
      @pointerdown="onDown"
      @pointermove="onMove"
      @pointerup="onUp"
      @pointercancel="onUp"
    >
      <rect :x="PAD" :y="PAD" :width="W - PAD * 2" :height="H - PAD * 2" class="bg" />
      <line v-if="yRange[0] < 0 && yRange[1] > 0" :x1="PAD" :x2="W - PAD" :y1="y(0)" :y2="y(0)" class="axis" />
      <line :x1="PAD" :x2="W - PAD" :y1="y(1)" :y2="y(1)" class="axis one" />
      <polyline :points="line" class="line" :class="{ default: !keys.length }" />
      <g v-for="(k, i) in keys" :key="i">
        <circle :cx="x(k[0])" :cy="y(k[1])" :r="hover === i || dragging === i ? 5 : 4" class="key" />
        <!-- Larger invisible target so keys are easy to grab, double-click or right-click. -->
        <circle
          :cx="x(k[0])"
          :cy="y(k[1])"
          r="9"
          class="key-hit"
          @pointerdown="onKeyDown(i, $event)"
          @pointerenter="hover = i"
          @pointerleave="hover = -1"
          @contextmenu.prevent.stop="remove(i)"
        >
          <title>t {{ k[0] }}, value {{ k[1] }} (drag to move; double-click or right-click to remove)</title>
        </circle>
      </g>
      <text :x="W - PAD - 2" :y="PAD + 10" class="tick" text-anchor="end">{{ +yRange[1].toFixed(2) }}</text>
      <text :x="W - PAD - 2" :y="H - PAD - 3" class="tick" text-anchor="end">{{ +yRange[0].toFixed(2) }}</text>
    </svg>
    <div class="curve-tools">
      <span v-if="!keys.length" class="dim">constant 1 (click to add keys)</span>
      <button v-if="keys.length" class="link" @click="showTable = !showTable">{{ showTable ? 'hide keys' : 'edit keys' }}</button>
      <button v-if="keys.length" class="link" @click="commit([])">clear</button>
    </div>
    <table v-if="showTable && keys.length" class="keys">
      <tr><th>t</th><th>value</th><th></th></tr>
      <tr v-for="(k, i) in keys" :key="i">
        <td><input class="num" :value="k[0]" @change="setKey(i, 0, ($event.target as HTMLInputElement).value)" /></td>
        <td><input class="num" :value="k[1]" @change="setKey(i, 1, ($event.target as HTMLInputElement).value)" /></td>
        <td><button class="link" @click="remove(i)">remove</button></td>
      </tr>
    </table>
  </div>
</template>
