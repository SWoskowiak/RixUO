<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue';
import { runInGame, syncHidden } from '../game';
import { field } from '../lib/paths';
import { EFFECT_DEFAULTS, FLAME_DEFAULTS as FLAME, INTERIOR_DEFAULTS, LIGHT_DEFAULTS as L, newEmitter } from '../lib/schema';
import { effectId } from '../lib/validate';
import * as vis from '../lib/visibility';
import { issues, store } from '../store';
import type { Doc, EmitterFile } from '../types';
import CurveEditor from './CurveEditor.vue';
import DocStatus from './DocStatus.vue';
import EmitterCard from './EmitterCard.vue';
import NumField from './NumField.vue';
import RawJson from './RawJson.vue';
import Row from './Row.vue';
import TexturePicker from './TexturePicker.vue';

const props = defineProps<{ doc: Doc }>();

const tab = ref<'form' | 'json'>('form');
const HEIGHT_KEY = 'particle-editor.playHeight';
const REPLAY_KEY = 'particle-editor.replay';
const height = ref<number | undefined>(localStorage.getItem(HEIGHT_KEY) ? Number(localStorage.getItem(HEIGHT_KEY)) : undefined);
const replay = ref(localStorage.getItem(REPLAY_KEY) === 'true');
const busy = ref(false);

watch(height, (h) => (h === undefined ? localStorage.removeItem(HEIGHT_KEY) : localStorage.setItem(HEIGHT_KEY, String(h))));
watch(replay, (r) => localStorage.setItem(REPLAY_KEY, String(r)));

const data = () => props.doc.data;
const m = reactive({
  description: field<string>(data, 'description'),
  duration: field<number>(data, 'duration'),
  light: field<any>(data, 'light'),
  radius: field<number>(data, 'light.radius'),
  color: field<string>(data, 'light.color'),
  intensity: field<number>(data, 'light.intensity'),
  life: field<number>(data, 'light.life'),
  intensityOverLife: field<number[][]>(data, 'light.intensityOverLife'),
  flicker: field<number>(data, 'light.flicker'),
  flickerSpeed: field<number>(data, 'light.flickerSpeed'),
  fadeIn: field<number>(data, 'light.fadeIn'),
  fadeOut: field<number>(data, 'light.fadeOut'),
  z: field<number>(data, 'light.z'),
  texture: field<string>(data, 'light.texture'),
  flameSoftness: field<number>(data, 'light.flame.softness'),
  flameSway: field<number>(data, 'light.flame.sway'),
  flameRim: field<number>(data, 'light.flame.rim'),
  flameSpeed: field<number>(data, 'light.flame.speed'),
  interiorRadius: field<number>(data, 'light.interior.radius'),
  interiorIntensity: field<number>(data, 'light.interior.intensity')
});

// What a light without its own interior illumination gets indoors (config.json's defaults).
const config = computed(() => store.docs.find((d) => d.kind === 'config')?.data ?? {});
const interiorScale = computed(() => (typeof config.value.interiorScale === 'number' ? config.value.interiorScale : INTERIOR_DEFAULTS.scale));
const interiorShare = computed(() => (typeof config.value.interiorIntensity === 'number' ? config.value.interiorIntensity : INTERIOR_DEFAULTS.intensity));
const interiorRadiusDefault = computed(() => Math.round((m.radius ?? L.radius) * interiorScale.value * 100) / 100);

const id = computed(() => effectId(props.doc));
const emitters = computed<EmitterFile[]>(() => (Array.isArray(props.doc.data?.emitters) ? props.doc.data.emitters : []));
const emitterNames = computed(() => emitters.value.map((e, i) => (typeof e?.name === 'string' && e.name.trim() ? e.name.trim() : `emitter${i}`)));
const isWeather = computed(() => emitters.value.some((e) => (e?.spawn?.shape ?? '').trim().toLowerCase() === 'view'));

// 👁 toggles: hide emitters or the light in the game to see what each one does. Editor only.
const hiddenCount = computed(() => vis.hiddenCount(store.hidden, id.value, emitterNames.value));
const lightHidden = computed(() => vis.isLightHidden(store.hidden, id.value));
const emitterHidden = (i: number) => vis.isEmitterHidden(store.hidden, id.value, emitterNames.value[i]);

function toggleEmitter(i: number, solo: boolean): void {
  if (solo) {
    vis.solo(store.hidden, id.value, emitterNames.value, emitterNames.value[i]);
  } else {
    vis.setEmitterHidden(store.hidden, id.value, emitterNames.value[i], !emitterHidden(i));
  }

  syncHidden();
}

function toggleLightHidden(): void {
  vis.setLightHidden(store.hidden, id.value, !lightHidden.value);
  syncHidden();
}

function showAll(): void {
  vis.showAll(store.hidden, id.value, emitterNames.value);
  syncHidden();
}

/** Name of the emitter whose onHit names emitter i. */
function spawnedBy(i: number): string | undefined {
  const name = emitterNames.value[i].toLowerCase();
  const j = emitters.value.findIndex((e, k) => k !== i && typeof e?.onHit?.emitter === 'string' && e.onHit.emitter.trim().toLowerCase() === name);

  return j >= 0 ? emitterNames.value[j] : undefined;
}
const hasComments = computed(() => /^\s*\/\/|\/\*/m.test(props.doc.text));
const formUsable = computed(() => !props.doc.parseError && props.doc.data && typeof props.doc.data === 'object' && !Array.isArray(props.doc.data));

const docIssues = computed(() => issues.value.filter((i) => i.doc === props.doc.path));
const topIssues = computed(() => docIssues.value.filter((i) => !i.at.startsWith('emitters[')));

function emitterIssues(index: number): Record<string, string> {
  const out: Record<string, string> = {};
  const prefix = `emitters[${index}]`;

  for (const i of docIssues.value) {
    if (i.at === prefix) {
      out[''] = out[''] ? `${out['']}; ${i.message}` : i.message;
    } else if (i.at.startsWith(prefix + '.')) {
      const key = i.at.slice(prefix.length + 1).replace(/\[\d+\].*$/, '');
      out[key] = out[key] ? `${out[key]}; ${i.message}` : i.message;
    }
  }

  return out;
}

const lightIssue = (key: string) =>
  docIssues.value
    .filter((i) => i.at === `light.${key}`)
    .map((i) => i.message)
    .join('; ') || undefined;

function list(): EmitterFile[] {
  if (!Array.isArray(props.doc.data.emitters)) {
    props.doc.data.emitters = [];
  }

  return props.doc.data.emitters;
}

function uniqueName(base: string): string {
  const names = new Set(emitters.value.map((e, i) => e?.name || `emitter${i}`));
  let name = base;

  for (let n = 2; names.has(name); n++) {
    name = `${base}${n}`;
  }

  return name;
}

function addEmitter(): void {
  list().push(newEmitter(uniqueName('emitter')));
}

function move(i: number, dir: number): void {
  const l = list();
  const j = i + dir;

  if (j < 0 || j >= l.length) {
    return;
  }

  const [e] = l.splice(i, 1);
  l.splice(j, 0, e);
}

function duplicate(i: number): void {
  const l = list();
  const copy = JSON.parse(JSON.stringify(l[i]));
  copy.name = uniqueName(l[i]?.name || `emitter${i}`);
  l.splice(i + 1, 0, copy);
}

function remove(i: number): void {
  const name = emitters.value[i]?.name || `emitter${i}`;

  if (confirm(`Remove emitter '${name}'?`)) {
    list().splice(i, 1);
  }
}

function toggleLight(on: boolean): void {
  m.light = on ? { radius: 3, color: '#ffc080' } : undefined;
}

/** Bindings that attach or impact this effect, which can be fired from here. */
const bindings = computed<string[]>(() => {
  const doc = store.docs.find((d) => d.kind === 'bindings');
  const list = Array.isArray(doc?.data?.bindings) ? doc!.data.bindings : [];
  const lower = id.value.toLowerCase();

  return list
    .filter((b: any) => b && typeof b.name === 'string' && b.name.trim() && [b.attach, b.impact].some((e) => typeof e === 'string' && e.toLowerCase() === lower))
    .map((b: any) => b.name.trim());
});

async function play(quiet = false): Promise<void> {
  busy.value = true;

  try {
    await runInGame({ action: 'play', effect: id.value, height: height.value }, { fallback: `-particle ${id.value}${height.value !== undefined ? ' ' + height.value : ''}`, quiet });
  } finally {
    busy.value = false;
  }
}

function fire(binding: string): void {
  void runInGame({ action: 'fire', binding }, { fallback: binding === 'fireball' ? '-fireball' : undefined });
}

function stop(): void {
  void runInGame({ action: 'stop' });
}

// Replay on save: every time this file is written (by the form or outside), play it again.
let replayTimer: ReturnType<typeof setTimeout> | undefined;

watch(
  () => props.doc.hash,
  (hash, old) => {
    // Weather picks up saved edits by itself, so it is never restarted.
    if (replay.value && !isWeather.value && hash && hash !== old && store.game.connected) {
      clearTimeout(replayTimer);
      replayTimer = setTimeout(() => void play(true), 100);
    }
  }
);
</script>

<template>
  <div class="editor">
    <header class="editor-head">
      <div>
        <h2>{{ id }}</h2>
        <div class="dim small">{{ doc.path }}</div>
      </div>
      <DocStatus :doc="doc" />
      <span class="spacer" />
      <div class="play" :class="{ linked: store.game.connected }">
        <button
          class="primary"
          :disabled="busy"
          :title="
            !store.game.connected
              ? 'The game is not linked: copies the chat command instead'
              : isWeather
                ? 'Show this effect as the weather in the running game until you press stop. Saved edits apply while it runs.'
                : 'Play this effect at your character in the running game'
          "
          @click="play()"
        >
          {{ isWeather ? '▶ Play as weather' : '▶ Play' }}
        </button>
        <label v-if="!isWeather" class="dim small" title="Height above your character's feet, in z units">
          at z+<NumField v-model="height" placeholder="6" :step="1" width="3em" />
        </label>
        <button title="Stop effects started from the editor (looping effects run until stopped)" @click="stop">■</button>
        <button v-if="hiddenCount" class="hidden-chip" title="Some emitters or the light are hidden in the game (👁). Click to show them all." @click="showAll">
          {{ hiddenCount }} hidden · show all
        </button>
        <button v-for="b in bindings" :key="b" :title="`Fire binding '${b}' from your character the way the server would`" @click="fire(b)">➶ {{ b }}</button>
        <label v-if="!isWeather" class="dim small" title="Play again every time this effect is saved">
          <input v-model="replay" type="checkbox" /> replay on save
        </label>
      </div>
      <div class="tabs">
        <button :class="{ on: tab === 'form' }" :disabled="!formUsable" @click="tab = 'form'">Form</button>
        <button :class="{ on: tab === 'json' || !formUsable }" @click="tab = 'json'">JSON</button>
      </div>
    </header>

    <RawJson v-if="tab === 'json' || !formUsable" :doc="doc" />

    <div v-else class="form">
      <div v-if="hasComments" class="banner note">This file has comments. Editing in the form rewrites the file without them; use the JSON tab to keep them.</div>
      <ul v-if="topIssues.length" class="issues">
        <li v-for="(i, n) in topIssues" :key="n"><code>{{ i.at || 'file' }}</code> {{ i.message }}</li>
      </ul>

      <section class="card">
        <header class="card-head"><b>Effect</b></header>
        <div class="groups">
          <fieldset>
            <Row label="description" help="Notes for people editing the effect. The game ignores it.">
              <textarea v-model.lazy="m.description" class="desc" rows="2" placeholder="What is this effect for?" />
            </Row>
            <Row
              label="duration"
              help="How long emitters run when the effect is played on its own (impacts, -particle). -1 runs until stopped. Effects attached by a binding run while the sprite exists."
              unit="s"
              :issue="docIssues.find((i) => i.at === 'duration')?.message"
            >
              <NumField v-model="m.duration" :placeholder="EFFECT_DEFAULTS.duration" :step="0.05" />
            </Row>
          </fieldset>
        </div>
      </section>

      <section class="card">
        <header class="card-head">
          <button
            v-if="m.light"
            class="icon eye"
            :class="{ off: lightHidden }"
            :aria-pressed="!lightHidden"
            :title="(lightHidden ? 'Hidden in the game: click to show it' : 'Shown in the game: click to hide it') + '. Not saved to the file.'"
            @click="toggleLightHidden"
          >
            👁
          </button>
          <label><input type="checkbox" :checked="!!m.light" @change="toggleLight(($event.target as HTMLInputElement).checked)" /> <b>Light</b></label>
          <span class="dim small">lights the world around the effect, like a torch</span>
        </header>
        <div v-if="m.light" class="groups">
          <fieldset>
            <legend>Shape</legend>
            <Row label="radius" unit="tiles" :issue="lightIssue('radius')">
              <NumField v-model="m.radius" :placeholder="L.radius" :min="0.05" :step="0.25" />
            </Row>
            <Row label="colour" :issue="lightIssue('color')">
              <input type="color" :value="(m.color || L.color).slice(0, 7)" @input="m.color = ($event.target as HTMLInputElement).value" />
              <input class="hex" :value="m.color ?? ''" :placeholder="L.color" spellcheck="false" @change="m.color = ($event.target as HTMLInputElement).value.trim() || undefined" />
            </Row>
            <Row label="intensity" :issue="lightIssue('intensity')">
              <NumField v-model="m.intensity" :placeholder="L.intensity" :min="0" :step="0.1" />
            </Row>
            <Row label="z" help="Height of the light relative to the effect. Negative puts the pool of light on the ground under a flying effect." unit="z" :issue="lightIssue('z')">
              <NumField v-model="m.z" :placeholder="L.z" :step="1" />
            </Row>
            <Row label="texture" help="Light shape. Defaults to the built-in radial 'light'." :issue="lightIssue('texture')">
              <TexturePicker v-model="m.texture" fallback="light" />
            </Row>
          </fieldset>
          <fieldset>
            <legend>Interior illumination</legend>
            <Row
              label="radius"
              unit="tiles"
              help="Indoors (under a floor or roof) the light also fills its room with a second, wider and dimmer pool; walls keep it in. Empty uses config.json's interiorScale times the light's radius. 0 turns it off for this light."
              :issue="lightIssue('interior.radius')"
            >
              <NumField v-model="m.interiorRadius" :placeholder="interiorRadiusDefault" :min="0" :step="0.25" />
            </Row>
            <Row
              label="intensity"
              help="Share of the light's intensity (with its flicker and fades). Empty uses config.json's interiorIntensity."
              :issue="lightIssue('interior.intensity')"
            >
              <NumField v-model="m.interiorIntensity" :placeholder="interiorShare" :min="0" :step="0.05" />
            </Row>
          </fieldset>
          <fieldset>
            <legend>Flame</legend>
            <Row label="softness" unit="tiles" help="How wide the flame is taken to be, up to 2: the wider, the softer the edges of shadows. Leave all four empty for a steady lamp." :issue="lightIssue('flame.softness')">
              <NumField v-model="m.flameSoftness" :placeholder="data()?.light?.flame ? FLAME.softness : undefined" :min="0" :max="2" :step="0.1" />
            </Row>
            <Row label="sway" unit="tiles" help="How far it sways, up to 0.15, and the edges of shadows with it." :issue="lightIssue('flame.sway')">
              <NumField v-model="m.flameSway" :placeholder="data()?.light?.flame ? FLAME.sway : undefined" :min="0" :max="0.15" :step="0.01" />
            </Row>
            <Row label="rim" help="How much the rim of the light wavers, as a share of its radius, up to 0.5. The middle stays steady." :issue="lightIssue('flame.rim')">
              <NumField v-model="m.flameRim" :placeholder="data()?.light?.flame ? FLAME.rim : undefined" :min="0" :max="0.5" :step="0.02" />
            </Row>
            <Row label="speed" help="How fast it sways and wavers." :issue="lightIssue('flame.speed')">
              <NumField v-model="m.flameSpeed" :placeholder="data()?.light?.flame ? FLAME.speed : undefined" :min="0" :step="0.5" />
            </Row>
          </fieldset>
          <fieldset>
            <legend>Over time</legend>
            <Row label="life" help="Seconds the light lasts. 0 keeps it on while the effect is active." unit="s" :issue="lightIssue('life')">
              <NumField v-model="m.life" :placeholder="L.life" :min="0" :step="0.1" />
            </Row>
            <Row v-if="(m.life ?? 0) > 0" label="intensity over life" help="Multiplier over the light's life." :issue="lightIssue('intensityOverLife')">
              <CurveEditor v-model="m.intensityOverLife" />
            </Row>
            <Row label="flicker" help="Random flicker amplitude, 0..1." :issue="lightIssue('flicker')">
              <NumField v-model="m.flicker" :placeholder="L.flicker" :min="0" :max="1" :step="0.05" />
            </Row>
            <Row v-if="(m.flicker ?? 0) > 0" label="flicker speed" :issue="lightIssue('flickerSpeed')">
              <NumField v-model="m.flickerSpeed" :placeholder="L.flickerSpeed" :min="0" :step="1" />
            </Row>
            <Row label="fade in" unit="s" :issue="lightIssue('fadeIn')">
              <NumField v-model="m.fadeIn" :placeholder="L.fadeIn" :min="0" :step="0.05" />
            </Row>
            <Row label="fade out" help="Seconds to fade after the effect stops." unit="s" :issue="lightIssue('fadeOut')">
              <NumField v-model="m.fadeOut" :placeholder="L.fadeOut" :min="0" :step="0.05" />
            </Row>
          </fieldset>
        </div>
      </section>

      <EmitterCard
        v-for="(e, i) in emitters"
        :key="i"
        :emitter="e"
        :index="i"
        :count="emitters.length"
        :issues="emitterIssues(i)"
        :siblings="emitterNames.filter((_, j) => j !== i)"
        :spawned-by="spawnedBy(i)"
        :hidden="emitterHidden(i)"
        @visibility="toggleEmitter(i, $event)"
        @move="move(i, $event)"
        @duplicate="duplicate(i)"
        @remove="remove(i)"
      />

      <button class="add" @click="addEmitter">+ Add emitter</button>
    </div>
  </div>
</template>
