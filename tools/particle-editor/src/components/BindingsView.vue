<script setup lang="ts">
import { computed, ref } from 'vue';
import { runInGame } from '../game';
import { BUFF_NAMES } from '../lib/buffs';
import { BINDING_DEFAULTS, newBinding } from '../lib/schema';
import { effectIds, issues, store } from '../store';
import type { BindingFile, Doc } from '../types';
import DocStatus from './DocStatus.vue';
import NumField from './NumField.vue';
import RawJson from './RawJson.vue';

// Bindings connect server effects (packet 0xC7 particle numbers or effect graphics) to
// particle effects: one attached to the sprite while it flies, one played where it lands.
// A buff binding instead keeps its attach effect on your character while a buff is up.

const props = defineProps<{ doc: Doc }>();

const tab = ref<'form' | 'json'>('form');

const formUsable = computed(() => !props.doc.parseError && props.doc.data && typeof props.doc.data === 'object' && !Array.isArray(props.doc.data));
const rows = computed<BindingFile[]>(() => (Array.isArray(props.doc.data?.bindings) ? props.doc.data.bindings : []));
const ids = computed(() => effectIds());
const hasComments = computed(() => /^\s*\/\/|\/\*/m.test(props.doc.text));

function rowIssues(i: number): string[] {
  const prefix = `bindings[${i}]`;

  return issues.value.filter((x) => x.doc === props.doc.path && (x.at === prefix || x.at.startsWith(prefix + '.'))).map((x) => `${x.at.slice(prefix.length + 1) || 'binding'}: ${x.message}`);
}

function list(): BindingFile[] {
  if (!Array.isArray(props.doc.data.bindings)) {
    props.doc.data.bindings = [];
  }

  return props.doc.data.bindings;
}

/** Sets a key, removing it when empty so the file stays minimal. */
function set(b: any, key: string, value: unknown): void {
  if (value === undefined || value === '' || value === null) {
    delete b[key];
  } else {
    b[key] = value;
  }
}

function remove(i: number): void {
  if (confirm(`Remove binding '${rows.value[i]?.name ?? i}'?`)) {
    list().splice(i, 1);
  }
}

const isBuff = (b: BindingFile): boolean => !!b.buff?.trim();
const isItem = (b: BindingFile): boolean => !isBuff(b) && Array.isArray(b.items) && b.items.length > 0;
const matchesEffect = (b: BindingFile): boolean => b.particle !== undefined || !!b.graphic?.trim();
/** Matches a sound alone: plays its impact where the sound plays. */
const isSoundOnly = (b: BindingFile): boolean => !isBuff(b) && !isItem(b) && !matchesEffect(b) && !!b.sound?.trim();
/** Buff and item bindings keep their attach effect on something; they have no server effect to match. */
const isSteady = (b: BindingFile): boolean => isBuff(b) || isItem(b);

function itemsText(b: BindingFile): string {
  return Array.isArray(b.items) ? b.items.join(', ') : '';
}

function setItems(b: BindingFile, text: string): void {
  const list = text
    .split(/[\s,]+/)
    .map((s) => s.trim())
    .filter(Boolean);
  set(b, 'items', list.length ? list : undefined);
}

function setArea(b: BindingFile, key: 'base' | 'perMagery', v: number | undefined): void {
  const area = { ...(b.area ?? {}) };

  if (v === undefined) {
    delete area[key];
  } else {
    area[key] = v;
  }

  set(b, 'area', Object.keys(area).length ? area : undefined);
}

/** The player's buffs as the game last reported them (lower case), or null when not in game. */
const activeBuffs = computed(() =>
  store.game.connected && store.game.inGame ? new Set([...(store.game.buffs ?? []), ...(store.game.detectedBuffs ?? [])].map((n) => n.toLowerCase())) : null
);
const buffUp = (b: BindingFile): boolean => !!activeBuffs.value?.has((b.buff ?? '').trim().toLowerCase());
const BUFF_ONLY = 'A buff binding matches the buff; this field is not used';
const ITEM_ONLY = 'An item binding matches its item graphics; this field is not used';
const steadyTitle = (b: BindingFile): string | undefined => (isBuff(b) ? BUFF_ONLY : isItem(b) ? ITEM_ONLY : undefined);
const SOUND_ONLY = 'Only a sound-only binding (a sound with no particle or graphic) uses this';

function fireTitle(b: BindingFile): string {
  if (!b.name?.trim()) {
    return 'Give the binding a name to fire it';
  }

  if (!store.game.connected) {
    return 'The game is not linked to this folder';
  }

  if (isBuff(b)) {
    return 'Show this effect on your character as if the buff were up; press again to stop (saves first)';
  }

  if (isItem(b)) {
    return 'Show the attach effect on the tile in front of you, as on one of these items; stop ends it (saves first)';
  }

  if (isSoundOnly(b)) {
    return 'Play the impact effect on you as if the sound had played there (saves first)';
  }

  return 'Fire this binding from your character in the game (saves first)';
}

function fire(b: BindingFile): void {
  void runInGame({ action: 'fire', binding: (b.name ?? '').trim() }, { fallback: b.name === 'fireball' ? '-fireball' : undefined });
}

function offset(b: BindingFile, axis: 0 | 1, v: number | undefined): void {
  const o = [b.offset?.[0] ?? 0, b.offset?.[1] ?? 0];
  o[axis] = v ?? 0;
  set(b, 'offset', o[0] === 0 && o[1] === 0 ? undefined : o);
}
</script>

<template>
  <div class="editor single">
    <header class="editor-head">
      <div>
        <h2>Bindings</h2>
        <div class="dim small">{{ doc.path }} · which server effects get particles</div>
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
      <p class="dim small">
        A binding matches the 0xC7 <b>particle</b> number first (fireball is 9502). The <b>graphic</b> is used only when the server sends no particle number
        (packets 0x70 / 0xC0). A <b>buff</b> binding keeps its attach effect on your character while that buff shows in your buff bar; the server
        only sends buffs for your own character (Poison and Paralyze show on anyone). A <b>sound</b> next to a graphic makes the binding match only
        when that sound plays at the effect, to tell apart spells that share a graphic; a sound alone plays the impact effect where the sound plays,
        for spells with no effect of their own (<b>caster</b> picks whose casts, and <b>area</b> sizes it from your Magery: base + Magery ÷ per
        tiles each way). <b>Items</b> keep the attach effect on every ground item with one of those graphics, such as fields and moongates. Fire a
        binding in the game with ➶ (it saves first). Moving bindings fly from your character the way you face; ➶ on a buff binding shows its
        effect as if the buff were up, until you press it again.
      </p>
      <p v-if="activeBuffs" class="small buffs-now">
        <template v-if="store.game.buffs?.length">
          Your buffs right now, as the server sent them: <b v-for="(n, k) in store.game.buffs" :key="n">{{ n }}{{ k < store.game.buffs.length - 1 ? ', ' : '' }}</b>
        </template>
        <template v-else-if="store.game.detectedBuffs?.length">
          This server sends no buffs. Worked out from your stat changes: <b>{{ store.game.detectedBuffs.join(', ') }}</b>
        </template>
        <template v-else>
          No buffs right now. This server may not send buffs; if so, Bless, Curse and the one-stat spells (Strength, Weaken and the rest) are
          worked out from your stat changes and show here within a second of the cast.
        </template>
      </p>
      <datalist id="effect-ids">
        <option v-for="id in ids" :key="id" :value="id" />
      </datalist>
      <datalist id="buff-names">
        <option v-for="n in BUFF_NAMES" :key="n" :value="n" />
      </datalist>
      <table class="grid">
        <thead>
          <tr>
            <th>name</th>
            <th title="buff icon name, e.g. Bless: the attach effect stays on your character while the buff is up">buff</th>
            <th title="0xC7 particle effect number">particle</th>
            <th title="effect graphic, e.g. 0x36D4">graphic</th>
            <th>type</th>
            <th title="sound number, e.g. 0x1F2: with a graphic, only match when this sound plays at the effect; alone, play the impact where it plays">sound</th>
            <th title="for a sound-only binding: whose casts it shows for">caster</th>
            <th title="for a sound-only binding cast by you: a square of base + Magery ÷ per tiles each way">area</th>
            <th title="ground item graphics that carry the attach effect, e.g. 0x398C, 0x3996">items</th>
            <th title="effect that follows the sprite">attach</th>
            <th title="effect played where a moving effect lands">impact</th>
            <th title="z of the attached effect above the ground under the sprite">height</th>
            <th title="z of the impact effect above the target tile">impact h.</th>
            <th title="screen-pixel nudge of the anchor (x, y)">offset</th>
            <th title="draw only the particles, not the original sprite">hide sprite</th>
            <th title="item binding on the item's chimney top: runs only while no floor above cuts the chimney off, and a roof over the item does not hide it">chimney</th>
            <th title="item binding on the item while a character holds it (a lit lantern in hand): the effect follows the character, at its feet raised by height">held</th>
            <th></th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          <template v-for="(b, i) in rows" :key="i">
            <tr :class="{ 'has-issue': rowIssues(i).length }">
              <td><input :value="b.name ?? ''" spellcheck="false" @change="set(b, 'name', ($event.target as HTMLInputElement).value.trim())" /></td>
              <td class="nowrap">
                <input list="buff-names" :value="b.buff ?? ''" placeholder="—" spellcheck="false" @change="set(b, 'buff', ($event.target as HTMLInputElement).value.trim())" />
                <span v-if="isBuff(b) && buffUp(b)" class="buff-up" title="This buff is on your character now, so the effect should be showing">● up</span>
              </td>
              <td><NumField :disabled="isSteady(b)" :model-value="b.particle" integer :min="0" width="5em" @update:model-value="set(b, 'particle', $event)" /></td>
              <td><input class="hex" :disabled="isSteady(b)" :title="steadyTitle(b)" :value="b.graphic ?? ''" placeholder="0x…" spellcheck="false" @change="set(b, 'graphic', ($event.target as HTMLInputElement).value.trim())" /></td>
              <td>
                <select :disabled="isSteady(b)" :title="steadyTitle(b)" :value="b.type ?? 'any'" @change="set(b, 'type', ($event.target as HTMLSelectElement).value === 'any' ? undefined : ($event.target as HTMLSelectElement).value)">
                  <option>any</option>
                  <option>moving</option>
                  <option>fixed</option>
                  <option>drag</option>
                  <option>lightning</option>
                </select>
              </td>
              <td><input class="hex" :disabled="isSteady(b)" :title="steadyTitle(b)" :value="b.sound ?? ''" placeholder="—" spellcheck="false" @change="set(b, 'sound', ($event.target as HTMLInputElement).value.trim())" /></td>
              <td>
                <select :disabled="!isSoundOnly(b)" :title="isSoundOnly(b) ? undefined : SOUND_ONLY" :value="b.caster ?? 'any'" @change="set(b, 'caster', ($event.target as HTMLSelectElement).value === 'any' ? undefined : ($event.target as HTMLSelectElement).value)">
                  <option>any</option>
                  <option>self</option>
                  <option>others</option>
                </select>
              </td>
              <td class="nowrap">
                <NumField :disabled="!isSoundOnly(b)" :title="isSoundOnly(b) ? 'base tiles' : SOUND_ONLY" :model-value="b.area?.base" placeholder="—" width="3em" @update:model-value="setArea(b, 'base', $event)" />
                <NumField :disabled="!isSoundOnly(b)" :title="isSoundOnly(b) ? 'Magery per extra tile' : SOUND_ONLY" :model-value="b.area?.perMagery" placeholder="—" width="3em" @update:model-value="setArea(b, 'perMagery', $event)" />
              </td>
              <td><input :disabled="isBuff(b)" :title="isBuff(b) ? BUFF_ONLY : undefined" :value="itemsText(b)" placeholder="—" spellcheck="false" @change="setItems(b, ($event.target as HTMLInputElement).value)" /></td>
              <td><input list="effect-ids" :disabled="isSoundOnly(b)" :title="isSoundOnly(b) ? 'A sound binding only plays its impact effect' : undefined" :value="b.attach ?? ''" spellcheck="false" @change="set(b, 'attach', ($event.target as HTMLInputElement).value.trim())" /></td>
              <td><input list="effect-ids" :disabled="isSteady(b)" :title="steadyTitle(b)" :value="b.impact ?? ''" spellcheck="false" @change="set(b, 'impact', ($event.target as HTMLInputElement).value.trim())" /></td>
              <td><NumField :model-value="b.height" :placeholder="BINDING_DEFAULTS.height" width="4em" @update:model-value="set(b, 'height', $event)" /></td>
              <td><NumField :disabled="isSteady(b)" :model-value="b.impactHeight" :placeholder="BINDING_DEFAULTS.impactHeight" width="4em" @update:model-value="set(b, 'impactHeight', $event)" /></td>
              <td class="nowrap">
                <NumField :model-value="b.offset?.[0]" placeholder="0" width="3.5em" @update:model-value="offset(b, 0, $event)" />
                <NumField :model-value="b.offset?.[1]" placeholder="0" width="3.5em" @update:model-value="offset(b, 1, $event)" />
              </td>
              <td class="center"><input type="checkbox" :disabled="isSteady(b) || isSoundOnly(b)" :checked="!!b.hideSprite" @change="set(b, 'hideSprite', ($event.target as HTMLInputElement).checked || undefined)" /></td>
              <td class="center"><input type="checkbox" :disabled="!isItem(b)" :title="isItem(b) ? undefined : 'Only for item bindings'" :checked="!!b.chimney" @change="set(b, 'chimney', ($event.target as HTMLInputElement).checked || undefined)" /></td>
              <td class="center"><input type="checkbox" :disabled="!isItem(b)" :title="isItem(b) ? undefined : 'Only for item bindings'" :checked="!!b.held" @change="set(b, 'held', ($event.target as HTMLInputElement).checked || undefined)" /></td>
              <td>
                <button
                  class="icon"
                  :disabled="!b.name?.trim()"
                  :title="fireTitle(b)"
                  @click="fire(b)"
                >
                  ➶
                </button>
              </td>
              <td><button class="icon danger" title="remove" @click="remove(i)">✕</button></td>
            </tr>
            <tr v-if="rowIssues(i).length" class="issue-row">
              <td colspan="19">
                <div v-for="(m, n) in rowIssues(i)" :key="n" class="issue small">{{ m }}</div>
              </td>
            </tr>
          </template>
        </tbody>
      </table>
      <button class="add" @click="list().push(newBinding())">+ Add binding</button>
      <p v-if="!store.docs.some((d) => d.kind === 'effect')" class="dim small">Create an effect first, then bind it here.</p>
    </div>
  </div>
</template>
