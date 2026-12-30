<script setup lang="ts">
import { computed } from 'vue';
import { rollIndex } from '../lib/weather';
import { byKey, lookedAt, now, shownRoll, shownTime, store, ui, weatherOf } from '../store';
import { KIND_INFO } from '../types';

const HOURS = 24;
const biome = computed(() => (lookedAt.value ? byKey.value.get(lookedAt.value.key) : null));
const timeOf = (index: number) => Date.parse(store.doc!.start) + index * store.doc!.rollMinutes * 60000;
const clock = (index: number) => new Date(timeOf(index)).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });

const from = computed(() => rollIndex(store.doc!, now.value));
const length = computed(() => (HOURS * 60) / store.doc!.rollMinutes);

const list = computed(() => {
  const line = lookedAt.value ? weatherOf(lookedAt.value) : null;

  return line ? line.between(from.value, from.value + length.value).filter((s) => s.kind) : [];
});

const at = (index: number) => `${Math.min(100, Math.max(0, ((index - from.value) / length.value) * 100))}%`;
const wide = (a: number, b: number) => `${((Math.min(b, from.value + length.value) - Math.max(a, from.value)) / length.value) * 100}%`;
const shownNow = computed(() => (lookedAt.value ? weatherOf(lookedAt.value)?.at(shownRoll.value) : null));
</script>

<template>
  <h4>Weather in one area</h4>
  <p v-if="!lookedAt || !biome" class="dim small">Choose <b>Look</b> above the map and click an area to see its next 24 hours.</p>
  <template v-else>
    <p class="small">
      <span class="swatch" :style="{ background: biome.color }" /> {{ biome.name }}, {{ lookedAt.cells.length }} square{{ lookedAt.cells.length === 1 ? '' : 's' }}.
      <template v-if="shownNow">
        At {{ new Date(shownTime).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) }}:
        <b>{{ shownNow.kind ? KIND_INFO[shownNow.kind].name : 'Clear' }}</b
        ><template v-if="shownNow.to !== Infinity"> until {{ clock(shownNow.to) }}</template
        >.
      </template>
    </p>
    <div class="strip">
      <i v-for="s in list" :key="s.from" :style="{ left: at(s.from), width: wide(s.from, s.to), background: KIND_INFO[s.kind!].color }" :title="`${KIND_INFO[s.kind!].name} ${clock(s.from)}–${s.to === Infinity ? '' : clock(s.to)}`" />
      <u :style="{ left: `${(ui.offset / (HOURS * 60)) * 100}%` }" />
    </div>
    <ul class="spells">
      <li v-for="s in list.slice(0, 12)" :key="s.from">
        <span>{{ KIND_INFO[s.kind!].icon }} {{ KIND_INFO[s.kind!].name }}</span>
        <span class="dim">{{ clock(s.from) }} – {{ s.to === Infinity ? '…' : clock(s.to) }}</span>
      </li>
      <li v-if="!list.length" class="dim">Clear for the next 24 hours.</li>
      <li v-else-if="list.length > 12" class="dim">and {{ list.length - 12 }} more in 24 hours</li>
    </ul>
  </template>
</template>
