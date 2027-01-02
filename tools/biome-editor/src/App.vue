<script setup lang="ts">
import { onBeforeUnmount, onMounted } from 'vue';
import BiomeList from './components/BiomeList.vue';
import BiomeSettings from './components/BiomeSettings.vue';
import WaterList from './components/WaterList.vue';
import MapView from './components/MapView.vue';
import TimeBar from './components/TimeBar.vue';
import { canRedo, canUndo, connect, redo, refresh, resolveConflict, save, setAutosave, square, startClock, store, ui, undo, waterSizes, type Tool } from './store';

const TOOLS: { id: Tool; name: string; key: string; title: string }[] = [
  { id: 'paint', name: 'Brush', key: 'b', title: 'Paint squares (B)' },
  { id: 'rect', name: 'Rectangle', key: 'r', title: 'Drag a rectangle (R)' },
  { id: 'fill', name: 'Fill', key: 'f', title: 'Change a whole area (F)' },
  { id: 'look', name: 'Look', key: 'l', title: "See an area's weather, drag to move the map (L)" }
];

function onKey(e: KeyboardEvent): void {
  const key = e.key.toLowerCase();
  const typing = (e.target as HTMLElement).closest?.('input:not([type=range]):not([type=checkbox])');

  if (e.ctrlKey || e.metaKey) {
    if (key === 's') {
      e.preventDefault();
      void save();
    } else if ((key === 'z' && e.shiftKey) || key === 'y') {
      e.preventDefault();
      redo();
    } else if (key === 'z') {
      e.preventDefault();
      undo();
    }

    return;
  }

  if (typing || e.altKey) {
    return;
  }

  const tool = TOOLS.find((t) => t.key === key);

  if (tool) {
    ui.tool = tool.id;
  } else if (key === '[' || key === ']') {
    ui.size = Math.min(8, Math.max(1, ui.size + (key === ']' ? 1 : -1)));
  }
}

function onBeforeUnload(e: BeforeUnloadEvent): void {
  if (store.dirty) {
    e.preventDefault();
  }
}

onMounted(() => {
  window.addEventListener('keydown', onKey);
  window.addEventListener('beforeunload', onBeforeUnload);
  void refresh();
  connect();
  startClock();
});

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKey);
  window.removeEventListener('beforeunload', onBeforeUnload);
});
</script>

<template>
  <div class="app">
    <header class="top">
      <h1>Biome Editor</h1>
      <template v-if="store.doc">
        <div class="group">
          <button v-for="t in TOOLS" :key="t.id" :class="{ on: ui.tool === t.id }" :title="t.title" @click="ui.tool = t.id">{{ t.name }}</button>
        </div>
        <label class="row nowrap" :class="{ off: ui.tool !== 'paint' }" title="Brush size in squares ([ and ])">
          Size <input v-model.number="ui.size" type="range" min="1" max="8" step="1" class="short" /> {{ ui.size }}
        </label>
        <div v-if="ui.view === 'water'" class="group" title="Tiles along one side of a square to paint">
          <button v-for="s in waterSizes" :key="s" :class="{ on: square === s }" :title="`Paint water in squares of ${s} × ${s} tiles`" @click="ui.waterSquare = s">{{ s }}×{{ s }}</button>
        </div>
        <button :disabled="!canUndo" title="Ctrl+Z" @click="undo">Undo</button>
        <button :disabled="!canRedo" title="Ctrl+Y" @click="redo">Redo</button>
        <div class="group">
          <button :class="{ on: ui.view === 'biomes' }" @click="ui.view = 'biomes'">Biomes</button>
          <button :class="{ on: ui.view === 'weather' }" title="The weather at the time chosen below" @click="ui.view = 'weather'">Weather</button>
          <button :class="{ on: ui.view === 'water' }" title="What the water in each square is like" @click="ui.view = 'water'">Water</button>
        </div>
        <label class="row nowrap">Tint <input v-model.number="ui.opacity" type="range" min="0" max="1" step="0.05" class="short" /></label>
        <label class="row nowrap"><input v-model="ui.names" type="checkbox" /> names</label>
      </template>
      <span class="spacer" />
      <label class="autosave"><input type="checkbox" :checked="store.autosave" @change="setAutosave(($event.target as HTMLInputElement).checked)" /> autosave</label>
      <button :disabled="!store.dirty" title="Ctrl+S" @click="save">Save</button>
      <span class="conn" :class="{ on: store.connected }" :title="store.file">{{ store.connected ? 'live' : 'offline' }}</span>
    </header>

    <div v-if="store.conflict" class="banner warn">
      biomes.json changed on disk while you had unsaved changes.
      <button @click="resolveConflict(true)">Keep mine</button>
      <button @click="resolveConflict(false)">Take the file on disk</button>
    </div>
    <div v-if="store.error" class="banner error">{{ store.error }}</div>

    <template v-if="store.doc">
      <div class="split">
        <WaterList v-if="ui.view === 'water'" />
        <BiomeList v-else />
        <MapView />
        <BiomeSettings v-if="ui.view !== 'water'" />
      </div>
      <TimeBar />
    </template>
  </div>
</template>
