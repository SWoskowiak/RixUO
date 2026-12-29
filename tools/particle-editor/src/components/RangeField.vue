<script setup lang="ts">
import { computed } from 'vue';
import NumField from './NumField.vue';

// A [value] or [min, max] range. Leaving max empty stores [min]; clearing both removes it.
const props = withDefaults(
  defineProps<{
    modelValue: number[] | undefined;
    placeholder?: number[];
    step?: number;
    min?: number;
    max?: number;
    integer?: boolean;
  }>(),
  { placeholder: () => [], step: 0.1, min: -Infinity, max: Infinity, integer: false }
);

const emit = defineEmits<{ 'update:modelValue': [value: number[] | undefined] }>();

const lo = computed(() => (Array.isArray(props.modelValue) ? props.modelValue[0] : undefined));
const hi = computed(() => (Array.isArray(props.modelValue) && props.modelValue.length > 1 ? props.modelValue[1] : undefined));

function set(a: number | undefined, b: number | undefined): void {
  if (a === undefined && b === undefined) {
    emit('update:modelValue', undefined);
  } else if (b === undefined) {
    emit('update:modelValue', [a!]);
  } else {
    emit('update:modelValue', [a ?? b, b]);
  }
}
</script>

<template>
  <span class="range">
    <NumField
      :model-value="lo"
      :placeholder="placeholder[0] ?? ''"
      :step="step"
      :min="min"
      :max="max"
      :integer="integer"
      title="min (or the only value)"
      @update:model-value="set($event, hi)"
    />
    <span class="dim">–</span>
    <NumField
      :model-value="hi"
      :placeholder="placeholder.length > 1 ? placeholder[1] : ''"
      :step="step"
      :min="min"
      :max="max"
      :integer="integer"
      title="max (optional: leave empty for a fixed value)"
      @update:model-value="set(lo, $event)"
    />
  </span>
</template>
