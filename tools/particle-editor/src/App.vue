<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import BindingsView from './components/BindingsView.vue';
import ConfigView from './components/ConfigView.vue';
import EffectsView from './components/EffectsView.vue';
import TexturesView from './components/TexturesView.vue';
import { bindingsDoc, configDoc, connect, dirtyCount, issues, refresh, saveAll, setAutosave, store } from './store';

type View = 'effects' | 'textures' | 'bindings' | 'config';
const VIEW_KEY = 'particle-editor.view';

const VIEWS: View[] = ['effects', 'textures', 'bindings', 'config'];
const fromHash = () => VIEWS.find((v) => location.hash === `#${v}`);
const view = ref<View>(fromHash() ?? ((localStorage.getItem(VIEW_KEY) as View) || 'effects'));
const showIssues = ref(false);

watch(view, (v) => {
  localStorage.setItem(VIEW_KEY, v);
  history.replaceState(null, '', `#${v}`);
});

function onHash(): void {
  view.value = fromHash() ?? view.value;
}

watch(
  () => store.loaded,
  (loaded) => {
    if (loaded) {
      bindingsDoc();
      configDoc();
    }
  }
);

const bindings = computed(() => store.docs.find((d) => d.kind === 'bindings'));
const config = computed(() => store.docs.find((d) => d.kind === 'config'));

function onKey(e: KeyboardEvent): void {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's') {
    e.preventDefault();
    void saveAll();
  }
}

function onBeforeUnload(e: BeforeUnloadEvent): void {
  if (dirtyCount.value > 0) {
    e.preventDefault();
  }
}

onMounted(() => {
  window.addEventListener('keydown', onKey);
  window.addEventListener('beforeunload', onBeforeUnload);
  window.addEventListener('hashchange', onHash);
  void refresh();
  connect();
});

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKey);
  window.removeEventListener('beforeunload', onBeforeUnload);
  window.removeEventListener('hashchange', onHash);
});
</script>

<template>
  <div class="app">
    <header class="top">
      <h1>Particle Editor</h1>
      <nav class="nav">
        <button :class="{ on: view === 'effects' }" @click="view = 'effects'">Effects</button>
        <button :class="{ on: view === 'textures' }" @click="view = 'textures'">Textures</button>
        <button :class="{ on: view === 'bindings' }" @click="view = 'bindings'">Bindings</button>
        <button :class="{ on: view === 'config' }" @click="view = 'config'">Settings</button>
      </nav>
      <span class="spacer" />
      <button v-if="issues.length" class="badge warn issues-toggle" @click="showIssues = !showIssues">{{ issues.length }} warning{{ issues.length === 1 ? '' : 's' }}</button>
      <label class="autosave" title="Save about a third of a second after each change. Off: Ctrl+S saves.">
        <input type="checkbox" :checked="store.autosave" @change="setAutosave(($event.target as HTMLInputElement).checked)" /> autosave
      </label>
      <button :disabled="dirtyCount === 0" title="Ctrl+S" @click="saveAll">Save{{ dirtyCount ? ` (${dirtyCount})` : '' }}</button>
      <span
        class="conn game"
        :class="{ on: store.game.connected && store.game.inGame, idle: store.game.connected && !store.game.inGame }"
        :title="
          store.game.connected
            ? `Game linked (pid ${store.game.pid}): ${store.game.effects} effects, ${store.game.warnings} warnings, ${store.game.particles} particles alive`
            : 'No game client is linked to this folder. Start one with scripts/run-dev.ps1.'
        "
      >
        {{ store.game.connected ? (store.game.inGame ? `game: ${store.game.player}` : 'game: not logged in') : 'game: not running' }}
      </span>
      <span class="conn" :class="{ on: store.connected }" :title="store.connected ? `Watching ${store.dir}` : 'Not connected to the editor server'">
        {{ store.connected ? 'live' : 'offline' }}
      </span>
    </header>

    <div v-if="showIssues && issues.length" class="issues-panel">
      <div class="dim small">The game logs the same warnings when it loads these files.</div>
      <ul class="issues">
        <li v-for="(i, n) in issues" :key="n">
          <b>{{ i.doc }}</b> <code>{{ i.at || 'file' }}</code> {{ i.message }}
        </li>
      </ul>
    </div>

    <div v-if="store.loadError" class="banner error">Cannot reach the editor server: {{ store.loadError }}</div>
    <div v-else-if="!store.loaded" class="empty">Loading…</div>

    <template v-else>
      <EffectsView v-if="view === 'effects'" />
      <TexturesView v-else-if="view === 'textures'" />
      <BindingsView v-else-if="view === 'bindings' && bindings" :doc="bindings" />
      <ConfigView v-else-if="view === 'config' && config" :doc="config" />
    </template>

    <div v-if="store.notice" :key="store.notice.id" class="toast" :class="store.notice.kind" @click="store.notice = null">{{ store.notice.text }}</div>

    <footer class="foot dim small">
      <span>{{ store.dir }}</span>
      <span class="spacer" />
      <span>Saved files reload in the running game. ▶ Play sends an effect to it; <code>-particlestats</code> in game chat shows counts.</span>
    </footer>
  </div>
</template>
