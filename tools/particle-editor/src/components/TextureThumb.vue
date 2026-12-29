<script setup lang="ts">
import { computed } from 'vue';
import { api } from '../lib/api';
import { builtinDataUrl, builtinSize } from '../lib/builtins';
import { store } from '../store';

// Pixelated preview of a texture by name: custom PNGs first, then the built-ins.
const props = withDefaults(defineProps<{ name: string | undefined; size?: number; frames?: number }>(), { size: 48, frames: 1 });

const custom = computed(() => store.textures.find((t) => t.name.toLowerCase() === (props.name ?? '').toLowerCase()));

const info = computed(() => {
  const name = props.name || 'px2';

  if (custom.value) {
    return { url: api.textureUrl(custom.value), width: custom.value.width, height: custom.value.height };
  }

  const size = builtinSize(name);
  const url = builtinDataUrl(name);

  return size && url ? { url, ...size } : null;
});

// Whole-number zoom so art pixels stay square.
const zoom = computed(() => {
  if (!info.value) {
    return 1;
  }

  const fit = props.size / Math.max(info.value.width, info.value.height);

  return fit >= 1 ? Math.floor(fit) : fit;
});

const frameLines = computed(() => {
  const f = Math.max(1, Math.floor(props.frames || 1));

  return f > 1 ? Array.from({ length: f - 1 }, (_, i) => ((i + 1) / f) * 100) : [];
});
</script>

<template>
  <span class="thumb checker" :style="{ width: `${size}px`, height: `${size}px` }">
    <span v-if="info" class="thumb-img" :style="{ width: `${info.width * zoom}px`, height: `${info.height * zoom}px` }">
      <img :src="info.url" :width="info.width * zoom" :height="info.height * zoom" alt="" draggable="false" />
      <span v-for="p in frameLines" :key="p" class="frame-line" :style="{ left: `${p}%` }" />
    </span>
    <span v-else class="missing" title="texture not found">?</span>
  </span>
</template>
