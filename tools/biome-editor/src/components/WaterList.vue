<script setup lang="ts">
import { store, ui, waterTiles } from '../store';
import { NO_WATER, RIVER, WATERS, WAYS, wayOf } from '../types';

const tiles = (...keys: string[]) => {
  const n = keys.reduce((sum, key) => sum + (waterTiles.value.get(key) ?? 0), 0);

  return n ? `${n.toLocaleString('en-US')} tiles` : '';
};
</script>

<template>
  <aside class="list">
    <h4>Water <span class="dim">painted</span></h4>
    <button v-for="w in WATERS" :key="w.key" class="list-item" :class="{ sel: ui.water === w.key }" :title="w.about" @click="ui.water = w.key">
      <span class="swatch" :style="{ background: w.color }" />
      <span class="grow">{{ w.name }}</span>
      <span class="dim small">{{ tiles(w.key) }}</span>
    </button>
    <button class="list-item" :class="{ sel: wayOf(ui.water) }" :title="RIVER.about" @click="ui.water = ui.way">
      <span class="swatch" :style="{ background: RIVER.color }" />
      <span class="grow">{{ RIVER.name }}</span>
      <span class="dim small">{{ tiles(...WAYS.map((w) => w.key)) }}</span>
    </button>
    <div v-if="wayOf(ui.water)" class="compass">
      <span class="dim small">Flows</span>
      <button
        v-for="w in WAYS"
        :key="w.key"
        :class="{ on: ui.water === w.key }"
        :style="{ gridColumn: w.x + 2, gridRow: w.y + 2 }"
        :title="`Flows ${w.name}`"
        @click="ui.water = ui.way = w.key"
      >
        {{ w.name }}
      </button>
    </div>
    <button class="list-item" :class="{ sel: ui.water === NO_WATER }" title="Paint with this to leave water to its size again" @click="ui.water = NO_WATER">
      <span class="swatch none" />
      <span class="grow">By its size</span>
    </button>
    <p class="dim small note">
      Left alone, the game sorts water itself: small bodies are ponds, larger ones lakes, and the sea is coast near land and ocean farther out. Rivers and harbours are calm and do not
      flow. Paint only what should be different<template v-if="!store.doc!.map.waters">; nothing is yet</template>. Land in a painted square stays land, and swamps stay swamps.
    </p>
    <p v-if="wayOf(ui.water)" class="dim small note">
      Pick the way that each stretch of a river mostly goes: the water follows the banks around bends by itself. North is up on this map, and up and to the right in the game.
    </p>
  </aside>
</template>
