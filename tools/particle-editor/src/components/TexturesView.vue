<script setup lang="ts">
import { computed, ref } from 'vue';
import { BUILTIN_NAMES, builtinSize } from '../lib/builtins';
import { deleteTexture, isValidName, store, textureUsage, uploadTexture } from '../store';
import type { TextureInfo } from '../types';
import TextureThumb from './TextureThumb.vue';

const dragOver = ref(false);
const message = ref('');
const errors = ref<string[]>([]);
const selected = ref<string | null>(null);
const zoom = ref(8);

const builtins = computed(() => BUILTIN_NAMES.map((n) => ({ name: n, ...builtinSize(n)! })));
const current = computed(
  () =>
    store.textures.find((t) => t.name === selected.value) ??
    builtins.value.find((b) => b.name === selected.value) ??
    null
);
const currentCustom = computed(() => store.textures.find((t) => t.name === selected.value) ?? null);

function suggestName(file: File): string {
  return file.name
    .replace(/\.png$/i, '')
    .replace(/[^A-Za-z0-9_.-]+/g, '_')
    .replace(/^[.]+/, '')
    .slice(0, 64);
}

async function upload(files: FileList | File[]): Promise<void> {
  errors.value = [];
  message.value = '';
  const done: string[] = [];

  for (const file of Array.from(files)) {
    if (!/\.png$/i.test(file.name) && file.type !== 'image/png') {
      errors.value.push(`${file.name}: only PNG files are supported`);
      continue;
    }

    const name = suggestName(file);

    if (!isValidName(name)) {
      errors.value.push(`${file.name}: rename the file using letters, digits, _ - .`);
      continue;
    }

    if ((BUILTIN_NAMES as readonly string[]).includes(name)) {
      errors.value.push(`${file.name}: '${name}' is a built-in texture name; rename the file`);
      continue;
    }

    const exists = store.textures.some((t) => t.name.toLowerCase() === name.toLowerCase());

    if (exists && !confirm(`Replace textures/${name}.png?`)) {
      continue;
    }

    try {
      await uploadTexture(name, file, exists);
      done.push(name);
      selected.value = name;
    } catch (err) {
      errors.value.push(`${file.name}: ${err instanceof Error ? err.message : String(err)}`);
    }
  }

  if (done.length) {
    message.value = `Saved ${done.map((n) => `${n}.png`).join(', ')}. The game reloads textures automatically.`;
  }
}

function onDrop(e: DragEvent): void {
  dragOver.value = false;

  if (e.dataTransfer?.files?.length) {
    void upload(e.dataTransfer.files);
  }
}

function onPick(e: Event): void {
  const input = e.target as HTMLInputElement;

  if (input.files?.length) {
    void upload(input.files);
  }

  input.value = '';
}

async function remove(t: TextureInfo): Promise<void> {
  const uses = textureUsage(t.name);
  const warning = uses.length ? `\n\nUsed by: ${uses.join(', ')}. Those emitters fall back to the default texture.` : '';

  if (!confirm(`Delete ${t.path}?${warning}`)) {
    return;
  }

  try {
    await deleteTexture(t);
    selected.value = null;
  } catch (err) {
    errors.value = [err instanceof Error ? err.message : String(err)];
  }
}
</script>

<template>
  <div class="split">
    <aside class="list wide">
      <label
        class="drop"
        :class="{ over: dragOver }"
        @dragover.prevent="dragOver = true"
        @dragleave="dragOver = false"
        @drop.prevent="onDrop"
      >
        <input type="file" accept="image/png" multiple hidden @change="onPick" />
        Drop PNGs here or click to choose.
        <span class="dim small">White art tinted by the colour gradient works best. Lay animation frames out left to right. Up to 1024×1024.</span>
      </label>
      <div v-if="message" class="ok small pad">{{ message }}</div>
      <div v-for="(e, i) in errors" :key="i" class="warn small pad">{{ e }}</div>

      <h4>Your textures <span class="dim">textures/</span></h4>
      <div class="tex-grid">
        <button v-for="t in store.textures" :key="t.path" class="tex" :class="{ sel: selected === t.name }" @click="selected = t.name">
          <TextureThumb :name="t.name" :size="56" />
          <span class="small">{{ t.name }}</span>
          <span class="dim small">{{ t.width }}×{{ t.height }}</span>
        </button>
        <div v-if="!store.textures.length" class="dim small pad">None yet.</div>
      </div>

      <h4>Built in</h4>
      <div class="tex-grid">
        <button v-for="b in builtins" :key="b.name" class="tex" :class="{ sel: selected === b.name }" @click="selected = b.name">
          <TextureThumb :name="b.name" :size="56" />
          <span class="small">{{ b.name }}</span>
          <span class="dim small">{{ b.width }}×{{ b.height }}</span>
        </button>
      </div>
    </aside>

    <main class="main">
      <div v-if="current" class="tex-detail">
        <header class="editor-head">
          <div>
            <h2>{{ current.name }}</h2>
            <div class="dim small">{{ currentCustom ? currentCustom.path : 'built in' }} · {{ current.width }}×{{ current.height }}</div>
          </div>
          <span class="spacer" />
          <label class="dim small">zoom <input v-model.number="zoom" type="range" min="1" max="16" /></label>
          <button v-if="currentCustom" class="danger" @click="remove(currentCustom)">Delete</button>
        </header>
        <div class="tex-big checker">
          <TextureThumb :name="current.name" :size="Math.max(current.width, current.height) * zoom" />
        </div>
        <h4>Used by</h4>
        <ul v-if="textureUsage(current.name).length" class="small">
          <li v-for="u in textureUsage(current.name)" :key="u">{{ u }}</li>
        </ul>
        <div v-else class="dim small">No effect uses it.</div>
      </div>
      <div v-else class="empty"><p>Select a texture to inspect it.</p></div>
    </main>
  </div>
</template>
