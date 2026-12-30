<script setup lang="ts">
import { computed } from 'vue';
import { addBiome, byKey, counts, store, ui } from '../store';
import { NO_BIOME } from '../types';

const total = computed(() => store.doc!.map.width * store.doc!.map.height);
const share = (key: string) => {
  const part = ((counts.value.get(key) ?? 0) / total.value) * 100;

  return part && part < 1 ? '<1%' : `${Math.round(part)}%`;
};
</script>

<template>
  <aside class="list">
    <h4>Biomes <span class="dim">share of the map</span></h4>
    <button v-for="b in store.doc!.biomes" :key="b.id" class="list-item" :class="{ sel: ui.biome === b.id }" @click="ui.biome = b.id">
      <span class="swatch" :style="{ background: b.color }" />
      <span class="grow">{{ b.name }}</span>
      <span class="dim small">{{ share(b.key) }}</span>
    </button>
    <button class="list-item" :class="{ sel: ui.biome === '' }" title="Paint with this to leave a place without weather" @click="ui.biome = ''">
      <span class="swatch none" />
      <span class="grow">No weather</span>
      <span class="dim small">{{ share(NO_BIOME) }}</span>
    </button>
    <button class="add" :disabled="byKey.size >= 60" title="Starts as a copy of the selected biome's weather" @click="addBiome">+ Add a biome</button>
  </aside>
</template>
