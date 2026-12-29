<script setup lang="ts">
import { ref, watch } from 'vue';

const props = withDefaults(
  defineProps<{
    modelValue: number | undefined;
    placeholder?: number | string;
    step?: number;
    min?: number;
    max?: number;
    integer?: boolean;
    width?: string;
  }>(),
  { placeholder: '', step: 0.1, min: -Infinity, max: Infinity, integer: false, width: '5.5em' }
);

const emit = defineEmits<{ 'update:modelValue': [value: number | undefined] }>();

const text = ref(show(props.modelValue));
const focused = ref(false);
const bad = ref(false);

function show(v: number | undefined): string {
  return v === undefined || v === null ? '' : String(v);
}

watch(
  () => props.modelValue,
  (v) => {
    if (!focused.value || Number(text.value) !== v) {
      text.value = show(v);
      bad.value = false;
    }
  }
);

function clamp(v: number): number {
  v = Math.min(props.max, Math.max(props.min, v));

  return props.integer ? Math.round(v) : Math.round(v * 10000) / 10000;
}

function onInput(): void {
  const s = text.value.trim();

  if (s === '') {
    bad.value = false;
    emit('update:modelValue', undefined);

    return;
  }

  const v = Number(s);
  bad.value = !isFinite(v) || (props.integer && !Number.isInteger(v));

  // Wait for "0." or "-" to become a number before committing.
  if (!bad.value && !/[.\-eE]$/.test(s)) {
    emit('update:modelValue', v);
  }
}

function onBlur(): void {
  focused.value = false;

  if (!bad.value && text.value.trim() !== '') {
    const v = clamp(Number(text.value));
    emit('update:modelValue', v);
    text.value = show(v);
  }
}

function nudge(e: KeyboardEvent, dir: number): void {
  const base = text.value.trim() === '' ? Number(props.placeholder) || 0 : Number(text.value);

  if (!isFinite(base)) {
    return;
  }

  const step = (props.integer ? 1 : props.step) * (e.shiftKey ? 10 : e.altKey ? 0.1 : 1);
  const v = clamp(base + dir * step);
  text.value = show(v);
  emit('update:modelValue', v);
  e.preventDefault();
}
</script>

<template>
  <input
    v-model="text"
    class="num"
    :class="{ bad }"
    :style="{ width }"
    inputmode="decimal"
    spellcheck="false"
    :placeholder="String(placeholder)"
    @input="onInput"
    @focus="focused = true"
    @blur="onBlur"
    @keydown.up="nudge($event, 1)"
    @keydown.down="nudge($event, -1)"
    @keydown.enter="($event.target as HTMLInputElement).blur()"
  />
</template>
