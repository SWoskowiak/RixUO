<script setup lang="ts">
import { computed, ref } from 'vue';
import { BUILTIN_NAMES, builtinSize } from '../lib/builtins';
import { store } from '../store';
import TextureThumb from './TextureThumb.vue';

const props = withDefaults(defineProps<{ modelValue: string | undefined; fallback?: string; frames?: number }>(), {
  fallback: 'px2',
  frames: 1
});

const emit = defineEmits<{ 'update:modelValue': [value: string | undefined] }>();

const open = ref(false);
const current = computed(() => props.modelValue || props.fallback);

const options = computed(() => [
  ...store.textures.map((t) => ({ name: t.name, width: t.width, height: t.height, builtin: false })),
  ...BUILTIN_NAMES.map((n) => ({ name: n, ...builtinSize(n)!, builtin: true }))
]);

const size = computed(() => options.value.find((o) => o.name.toLowerCase() === current.value.toLowerCase()));

function pick(name: string): void {
  emit('update:modelValue', name === props.fallback && !props.modelValue ? undefined : name);
  open.value = false;
}
</script>

<template>
  <div class="picker">
    <button class="picker-current" :title="open ? 'close' : 'choose a texture'" @click="open = !open">
      <TextureThumb :name="current" :size="40" :frames="frames" />
      <span>
        <b>{{ current }}</b>
        <span v-if="!modelValue" class="dim"> (default)</span>
        <br />
        <span v-if="size" class="dim small">{{ size.width }}×{{ size.height }}{{ size.builtin ? ', built in' : '' }}</span>
        <span v-else class="warn small">not found</span>
      </span>
    </button>
    <div v-if="open" class="picker-grid">
      <button
        v-for="o in options"
        :key="o.name"
        class="picker-item"
        :class="{ sel: o.name.toLowerCase() === current.toLowerCase() }"
        :title="`${o.name} ${o.width}×${o.height}`"
        @click="pick(o.name)"
      >
        <TextureThumb :name="o.name" :size="36" />
        <span class="small">{{ o.name }}</span>
      </button>
    </div>
  </div>
</template>
