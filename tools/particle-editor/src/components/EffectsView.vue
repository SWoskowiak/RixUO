<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { EFFECT_TEMPLATES } from '../lib/schema';
import { effectId } from '../lib/validate';
import { createEffect, deleteEffect, effectDocs, findDoc, issues, nameError, renameEffect, store } from '../store';
import EffectEditor from './EffectEditor.vue';

const SELECTED_KEY = 'particle-editor.effect';

const selectedPath = ref(localStorage.getItem(SELECTED_KEY) ?? '');
const filter = ref('');
const dialog = ref<null | { mode: 'new' | 'duplicate' | 'rename'; id: string; template: string }>(null);
const dialogError = ref('');
const busy = ref(false);

const effects = computed(() => {
  const q = filter.value.trim().toLowerCase();
  const all = effectDocs();

  return q ? all.filter((d) => effectId(d).toLowerCase().includes(q) || String(d.data?.description ?? '').toLowerCase().includes(q)) : all;
});

const selected = computed(() => findDoc(selectedPath.value));

const issueCounts = computed(() => {
  const counts: Record<string, number> = {};

  for (const i of issues.value) {
    counts[i.doc] = (counts[i.doc] ?? 0) + 1;
  }

  return counts;
});

watch(selectedPath, (p) => localStorage.setItem(SELECTED_KEY, p));

watch(
  () => [store.loaded, store.docs.length],
  () => {
    if (store.loaded && !selected.value && effects.value.length) {
      selectedPath.value = effects.value[0].path;
    }
  },
  { immediate: true }
);

function open(mode: 'new' | 'duplicate' | 'rename'): void {
  const base = selected.value ? effectId(selected.value) : '';
  dialog.value = {
    mode,
    id: mode === 'new' ? '' : mode === 'duplicate' ? `${base}_copy` : base,
    template: EFFECT_TEMPLATES[0].id
  };
  dialogError.value = '';
}

const liveError = computed(() => {
  if (!dialog.value || dialog.value.id.trim() === '') {
    return '';
  }

  if (dialog.value.mode === 'rename' && selected.value && dialog.value.id.trim() === effectId(selected.value)) {
    return '';
  }

  return nameError(dialog.value.id.trim()) ?? '';
});

async function submit(): Promise<void> {
  const d = dialog.value;

  if (!d) {
    return;
  }

  const id = d.id.trim();
  const error = nameError(id);

  if (error) {
    dialogError.value = error;

    return;
  }

  busy.value = true;

  try {
    if (d.mode === 'new') {
      const template = EFFECT_TEMPLATES.find((t) => t.id === d.template) ?? EFFECT_TEMPLATES[0];
      selectedPath.value = createEffect(id, template.make()).path;
    } else if (d.mode === 'duplicate' && selected.value) {
      const copy = JSON.parse(JSON.stringify(selected.value.data ?? {}));
      delete copy.id;
      selectedPath.value = createEffect(id, copy).path;
    } else if (d.mode === 'rename' && selected.value) {
      selectedPath.value = (await renameEffect(selected.value, id)).path;
    }

    dialog.value = null;
  } catch (err) {
    dialogError.value = err instanceof Error ? err.message : String(err);
  } finally {
    busy.value = false;
  }
}

async function remove(): Promise<void> {
  const doc = selected.value;

  if (!doc || !confirm(`Delete ${doc.path}? This removes the file from disk.`)) {
    return;
  }

  try {
    await deleteEffect(doc);
  } catch (err) {
    alert(err instanceof Error ? err.message : String(err));
  }
}
</script>

<template>
  <div class="split">
    <aside class="list">
      <div class="list-tools">
        <input v-model="filter" class="search" placeholder="filter effects" spellcheck="false" />
        <button title="new effect" @click="open('new')">+ New</button>
      </div>
      <button
        v-for="d in effects"
        :key="d.path"
        class="list-item"
        :class="{ sel: d.path === selectedPath }"
        :title="d.data?.description || d.path"
        @click="selectedPath = d.path"
      >
        <span class="status-dot" :class="d.status" />
        <span class="list-name">{{ effectId(d) }}</span>
        <span v-if="issueCounts[d.path]" class="badge warn">{{ issueCounts[d.path] }}</span>
      </button>
      <div v-if="!effects.length" class="dim small pad">{{ filter ? 'No match.' : 'No effects yet.' }}</div>
      <div v-if="selected" class="list-actions">
        <button @click="open('duplicate')">Duplicate</button>
        <button @click="open('rename')">Rename</button>
        <button class="danger" @click="remove">Delete</button>
      </div>
    </aside>

    <main class="main">
      <EffectEditor v-if="selected" :key="selected.path" :doc="selected" />
      <div v-else class="empty">
        <p>Select an effect, or create one.</p>
        <button @click="open('new')">+ New effect</button>
      </div>
    </main>

    <div v-if="dialog" class="modal-back" @click.self="dialog = null">
      <form class="modal" @submit.prevent="submit">
        <h3>{{ dialog.mode === 'new' ? 'New effect' : dialog.mode === 'duplicate' ? 'Duplicate effect' : 'Rename effect' }}</h3>
        <label>
          Effect id (file name)
          <input v-model="dialog.id" autofocus spellcheck="false" placeholder="e.g. lightning_impact" />
        </label>
        <div v-if="liveError || dialogError" class="warn small">{{ dialogError || liveError }}</div>
        <template v-if="dialog.mode === 'new'">
          <label>Start from</label>
          <label v-for="t in EFFECT_TEMPLATES" :key="t.id" class="radio">
            <input v-model="dialog.template" type="radio" :value="t.id" /> {{ t.label }}
          </label>
        </template>
        <p v-if="dialog.mode === 'rename'" class="dim small">Bindings that use the old id are updated to the new one.</p>
        <div class="modal-actions">
          <button type="button" @click="dialog = null">Cancel</button>
          <button type="submit" class="primary" :disabled="busy || !dialog.id.trim() || !!liveError">
            {{ dialog.mode === 'rename' ? 'Rename' : 'Create' }}
          </button>
        </div>
      </form>
    </div>
  </div>
</template>
