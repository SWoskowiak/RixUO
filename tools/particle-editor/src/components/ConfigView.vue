<script setup lang="ts">
import { computed, ref } from 'vue';
import { CONFIG_FIELDS } from '../lib/schema';
import { issues } from '../store';
import type { Doc } from '../types';
import DocStatus from './DocStatus.vue';
import NumField from './NumField.vue';
import RawJson from './RawJson.vue';
import Row from './Row.vue';

const props = defineProps<{ doc: Doc }>();

const tab = ref<'form' | 'json'>('form');
const formUsable = computed(() => !props.doc.parseError && props.doc.data && typeof props.doc.data === 'object' && !Array.isArray(props.doc.data));
const hasComments = computed(() => /^\s*\/\/|\/\*/m.test(props.doc.text));

function set(key: string, value: unknown): void {
  if (value === undefined) {
    delete props.doc.data[key];
  } else {
    props.doc.data[key] = value;
  }
}

const issue = (key: string) => issues.value.find((i) => i.doc === props.doc.path && i.at === key)?.message;
</script>

<template>
  <div class="editor single">
    <header class="editor-head">
      <div>
        <h2>Settings</h2>
        <div class="dim small">{{ doc.path }} · applies live in the game</div>
      </div>
      <DocStatus :doc="doc" />
      <span class="spacer" />
      <div class="tabs">
        <button :class="{ on: tab === 'form' }" :disabled="!formUsable" @click="tab = 'form'">Form</button>
        <button :class="{ on: tab === 'json' || !formUsable }" @click="tab = 'json'">JSON</button>
      </div>
    </header>

    <RawJson v-if="tab === 'json' || !formUsable" :doc="doc" />

    <div v-else class="form">
      <div v-if="hasComments" class="banner note">This file has comments. Editing in the form rewrites the file without them; use the JSON tab to keep them.</div>
      <section class="card">
        <div class="groups">
          <fieldset>
            <Row v-for="f in CONFIG_FIELDS" :key="f.key" :label="f.key" :help="f.help" :issue="issue(f.key)">
              <template v-if="f.kind === 'bool'">
                <input
                  type="checkbox"
                  :checked="doc.data[f.key] ?? f.default"
                  @change="set(f.key, ($event.target as HTMLInputElement).checked === f.default ? undefined : ($event.target as HTMLInputElement).checked)"
                />
              </template>
              <NumField
                v-else
                :model-value="doc.data[f.key]"
                :placeholder="f.default as number"
                :integer="f.kind === 'int'"
                :min="0"
                :step="f.kind === 'int' ? 1 : 0.05"
                width="7em"
                @update:model-value="set(f.key, $event)"
              />
              <span class="dim small help">{{ f.help }}</span>
            </Row>
          </fieldset>
        </div>
      </section>
    </div>
  </div>
</template>
