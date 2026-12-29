<script setup lang="ts">
import { computed } from 'vue';
import { keepMine, revert, save, store, useDisk } from '../store';
import type { Doc } from '../types';

const props = defineProps<{ doc: Doc }>();

const label = computed(() => {
  switch (props.doc.status) {
    case 'saved':
      return props.doc.hash === null ? 'not created' : 'saved';
    case 'dirty':
      return props.doc.parseError ? 'invalid JSON, not saved' : store.autosave ? 'unsaved…' : 'unsaved';
    case 'saving':
      return 'saving…';
    case 'conflict':
      return 'changed on disk';
    default:
      return 'save failed';
  }
});
</script>

<template>
  <span class="status" :class="doc.status">
    <span class="dot" />{{ label }}
    <button v-if="(doc.status === 'dirty' && !doc.parseError) || doc.status === 'error'" class="link" @click="save(doc)">save</button>
    <button v-if="doc.status === 'dirty' && doc.hash !== null" class="link" title="discard unsaved edits" @click="revert(doc)">revert</button>
  </span>
  <div v-if="doc.status === 'conflict'" class="banner conflict">
    <b>{{ doc.path }}</b>
    {{ doc.conflict?.text === null ? 'was deleted on disk' : 'was changed outside the editor' }} while you had unsaved edits.
    <button @click="useDisk(doc)">{{ doc.conflict?.text === null ? 'Discard mine' : 'Use the disk version' }}</button>
    <button @click="keepMine(doc)">Keep mine (overwrite)</button>
  </div>
  <div v-if="doc.status === 'error'" class="banner error">Could not save {{ doc.path }}: {{ doc.error }}</div>
</template>
