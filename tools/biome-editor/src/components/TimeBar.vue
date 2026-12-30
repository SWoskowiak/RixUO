<script setup lang="ts">
import { computed } from 'vue';
import { RANGE_MINUTES, changed, shownTime, store, ui } from '../store';
import { KINDS, KIND_INFO } from '../types';
import NumField from './NumField.vue';

const shown = computed(() => new Date(shownTime.value).toLocaleString([], { weekday: 'short', hour: '2-digit', minute: '2-digit' }));

function setSeed(value: number | undefined): void {
  if (value !== undefined && Number.isInteger(value) && Math.abs(value) <= 2147483647) {
    store.doc!.seed = value;
    changed('seed');
  }
}

function newSeed(): void {
  store.doc!.seed = Math.floor(Math.random() * 1000000);
  changed();
}
</script>

<template>
  <div class="timebar">
    <button :title="ui.playing ? 'Pause' : 'Run through the next 24 hours'" @click="ui.playing = !ui.playing">{{ ui.playing ? '⏸' : '▶' }}</button>
    <button :disabled="ui.offset === 0 && !ui.playing" @click="((ui.offset = 0), (ui.playing = false))">Now</button>
    <input v-model.number="ui.offset" class="grow" type="range" min="0" :max="RANGE_MINUTES" step="1" aria-label="Time shown" @input="ui.view = 'weather'" />
    <b class="nowrap clock">{{ shown }}</b>
    <span v-if="ui.view === 'weather'" class="legend small">
      <span v-for="k in KINDS" :key="k"><i class="dot" :style="{ background: KIND_INFO[k].color }" /> {{ KIND_INFO[k].name }}</span>
    </span>
    <label class="row nowrap" title="Everybody rolls with this number. Another number gives everybody other weather.">
      Seed <NumField :model-value="store.doc!.seed" integer :min="-2147483647" :max="2147483647" width="6.5em" @update:model-value="setSeed" />
    </label>
    <button title="Pick another seed" @click="newSeed">🎲</button>
  </div>
</template>
