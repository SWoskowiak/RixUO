<script setup lang="ts">
import { formatJson } from '../lib/format';
import { setText } from '../store';
import type { Doc } from '../types';

// Edits the file text directly. Comments survive here, and the file is saved only while the
// text parses; the forms rewrite the whole file and drop comments.

const props = defineProps<{ doc: Doc }>();

function onKey(e: KeyboardEvent): void {
  if (e.key !== 'Tab') {
    return;
  }

  e.preventDefault();
  const el = e.target as HTMLTextAreaElement;
  const { selectionStart: a, selectionEnd: b, value } = el;
  el.value = value.slice(0, a) + '  ' + value.slice(b);
  el.selectionStart = el.selectionEnd = a + 2;
  setText(props.doc, el.value);
}

function reformat(): void {
  if (!props.doc.parseError) {
    setText(props.doc, formatJson(props.doc.data));
  }
}
</script>

<template>
  <div class="raw">
    <div class="raw-tools">
      <span v-if="doc.parseError" class="warn">{{ doc.parseError }}. Not saved until fixed.</span>
      <span v-else class="dim small">Comments typed here are kept until a form edit rewrites the file.</span>
      <span class="spacer" />
      <button class="link" :disabled="!!doc.parseError" title="rewrite in the editor's layout (drops comments)" @click="reformat">format</button>
    </div>
    <textarea
      class="code"
      :value="doc.text"
      spellcheck="false"
      wrap="off"
      @input="setText(doc, ($event.target as HTMLTextAreaElement).value)"
      @keydown="onKey"
    />
  </div>
</template>
