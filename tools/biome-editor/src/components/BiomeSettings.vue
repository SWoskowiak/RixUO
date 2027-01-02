<script setup lang="ts">
import { computed } from 'vue';
import { averages } from '../lib/weather';
import { areaMap, changed, counts, current, removeBiome, store } from '../store';
import { KINDS, KIND_INFO, type Biome, type Kind } from '../types';
import AreaPanel from './AreaPanel.vue';
import NumField from './NumField.vue';

type Field = 'minClear' | 'weatherChance' | 'minWeather' | 'clearChance';

const stats = computed(() => averages(current.value!, store.doc!.rollMinutes));
const areas = computed(() => areaMap.value.areas.filter((a) => a.key === current.value!.key).length);

const percent = (share: number) => `${(share * 100).toFixed(share > 0 && share < 0.1 ? 1 : 0)}%`;
const minutes = (m: number) => (m === Infinity ? 'forever' : m < 90 ? `${Math.round(m)} min` : `${(m / 60).toFixed(1)} h`);

function set(biome: Biome, field: Field, value: number | undefined): void {
  const chance = field === 'weatherChance' || field === 'clearChance';

  if (value === undefined || value < 0 || value > (chance ? 100 : 10080)) {
    return;
  }

  biome[field] = chance && value > 0 ? Math.max(0.01, value) : value;
  changed(`${biome.id}.${field}`);
}

function setWeight(biome: Biome, kind: Kind, value: number | undefined): void {
  if (value && value > 0) {
    biome.weather[kind] = Math.min(1000, value);
  } else {
    delete biome.weather[kind];
  }

  changed(`${biome.id}.${kind}`);
}

function setText(biome: Biome, field: 'name' | 'color', value: string): void {
  biome[field] = value;
  changed(`${biome.id}.${field}`);
}

function remove(biome: Biome): void {
  if (!counts.value.get(biome.key) || confirm(`Remove ${biome.name}? Its places on the map become "No weather". Ctrl+Z brings it back.`)) {
    removeBiome(biome);
  }
}
</script>

<template>
  <aside class="settings">
    <template v-if="current">
      <div class="row">
        <input type="color" :value="current.color" title="Colour on this map" @input="setText(current, 'color', ($event.target as HTMLInputElement).value)" />
        <input class="grow" type="text" :value="current.name" spellcheck="false" @input="setText(current, 'name', ($event.target as HTMLInputElement).value)" />
        <button class="danger" title="Remove this biome" @click="remove(current)">Remove</button>
      </div>

      <h4>While it is clear</h4>
      <label class="field"><span>Stays clear at least</span><NumField :model-value="current.minClear" :min="0" :max="10080" :step="1" @update:model-value="set(current, 'minClear', $event)" /> min</label>
      <label class="field"><span>Then weather can start</span><NumField :model-value="current.weatherChance" :min="0" :max="100" @update:model-value="set(current, 'weatherChance', $event)" /> % a roll</label>

      <h4>While there is weather</h4>
      <label class="field"><span>Lasts at least</span><NumField :model-value="current.minWeather" :min="0" :max="10080" :step="1" @update:model-value="set(current, 'minWeather', $event)" /> min</label>
      <label class="field"><span>Then it can clear up</span><NumField :model-value="current.clearChance" :min="0" :max="100" @update:model-value="set(current, 'clearChance', $event)" /> % a roll</label>

      <h4>Which weather <span class="dim">how likely, against each other</span></h4>
      <label v-for="k in KINDS" :key="k" class="field">
        <span><i class="dot" :style="{ background: KIND_INFO[k].color }" /> {{ KIND_INFO[k].name }}</span>
        <NumField :model-value="current.weather[k]" placeholder="0" :min="0" :max="1000" :step="1" @update:model-value="setWeight(current, k, $event)" />
        <span class="dim share">{{ percent(stats.shares[k]) }}</span>
      </label>

      <h4>In the long run</h4>
      <div class="bar" :title="`Clear ${percent(stats.clearShare)}`">
        <i :style="{ flexGrow: stats.clearShare }" />
        <i v-for="k in KINDS" :key="k" :style="{ flexGrow: stats.shares[k], background: KIND_INFO[k].color }" />
      </div>
      <p class="small">
        Clear <b>{{ percent(stats.clearShare) }}</b> of the time. Clear for about <b>{{ minutes(stats.clear) }}</b
        >, then weather for about <b>{{ minutes(stats.weather) }}</b
        >. Painted as {{ areas }} separate area{{ areas === 1 ? '' : 's' }}, each with weather of its own.
      </p>
    </template>
    <p v-else class="dim">Paint with <b>No weather</b> to leave a place out. Dungeons never have any in the game. Pick a biome on the left to change it.</p>

    <AreaPanel />
  </aside>
</template>
