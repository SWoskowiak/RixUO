import { computed, reactive, ref, toRaw, watch } from 'vue';
import { findAreas, type Area } from './lib/areas';
import { parse, toText } from './lib/file';
import { dropEmptyWaters, fillCells, waterCell, waterLayer, waterSquares } from './lib/paint';
import { AreaWeather, areaSeed, rollIndex, type Spell } from './lib/weather';
import { NO_BIOME, NO_WATER, type Biome, type BiomeDoc } from './types';

const AUTOSAVE_KEY = 'biome-editor.autosave';
const SAVE_DELAY = 400;
const JOIN_MS = 1000;

// Steps to undo, and how much text they may come to: with much water painted, each is some hundred thousand characters.
const MAX_STEPS = 200;
const MAX_UNDO = 30_000_000;

export type Tool = 'paint' | 'rect' | 'fill' | 'look';

export const store = reactive({
  doc: null as BiomeDoc | null,
  file: '',
  error: '',
  connected: false,
  saving: false,
  dirty: false,
  autosave: localStorage.getItem(AUTOSAVE_KEY) !== '0',
  /** The file on disk when it changed under unsaved edits. */
  conflict: null as { text: string | null; hash: string | null } | null
});

export const ui = reactive({
  tool: 'paint' as Tool,
  size: 1,
  /** Id of the biome in hand; '' is "no weather". */
  biome: '',
  /** A square of the area being looked at, or -1. */
  cell: -1,
  view: 'biomes' as 'biomes' | 'weather' | 'water',
  /** Letter of the water in hand (WATERS, WAYS); NO_WATER rubs out. */
  water: 'P' as string,
  /** The way rivers were last painted to flow (WAYS). */
  way: '4' as string,
  /** Side of the squares to paint water in, in tiles (WATER_SQUARES). */
  waterSquare: 64,
  opacity: 0.45,
  names: true,
  /** Minutes from now that the preview shows. */
  offset: 0,
  playing: false
});

// --- file ------------------------------------------------------------------------------------

let hash: string | null = null;
let timer = 0;
let last = '';
let undoStack: string[] = [];
let redoStack: string[] = [];
let joinKey = '';
let joinAt = 0;

export const canUndo = ref(false);
export const canRedo = ref(false);

function historyChanged(): void {
  canUndo.value = undoStack.length > 0;
  canRedo.value = redoStack.length > 0;
}

function load(text: string | null, newHash: string | null): void {
  hash = newHash;
  store.conflict = null;
  store.dirty = false;
  clearTimeout(timer);

  try {
    if (text === null) {
      throw new Error('the file does not exist');
    }

    store.doc = parse(text);
    store.error = '';
    last = toText(store.doc);
    undoStack = [];
    redoStack = [];
    historyChanged();

    if (!store.doc.biomes.some((b) => b.id === ui.biome)) {
      ui.biome = store.doc.biomes[0]?.id ?? '';
    }
  } catch (err) {
    // Shown instead of the editor, so a broken file is never overwritten.
    store.doc = null;
    store.error = `Cannot read biomes.json: ${(err as Error).message}`;
  }
}

export async function refresh(): Promise<void> {
  try {
    const res = await fetch('/api/doc');
    const disk = (await res.json()) as { file: string; text: string | null; hash: string | null };
    store.file = disk.file;

    if (store.saving || (store.doc && disk.hash === hash)) {
      return;
    }

    if (store.dirty) {
      store.conflict = disk;
    } else {
      load(disk.text, disk.hash);
    }
  } catch {
    if (!store.doc) {
      store.error = 'Cannot reach the editor server.';
    }
  }
}

export function connect(): void {
  const events = new EventSource('/api/events');
  events.addEventListener('hello', () => {
    store.connected = true;
    void refresh();
  });
  events.addEventListener('change', () => void refresh());
  events.onerror = () => (store.connected = false);
}

export async function save(): Promise<void> {
  clearTimeout(timer);

  if (!store.doc || !store.dirty || store.conflict || store.saving) {
    return;
  }

  const text = last;
  store.saving = true;

  try {
    parse(text);
    const res = await fetch('/api/doc', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ text, baseHash: hash })
    });
    const answer = await res.json();

    if (res.ok) {
      hash = answer.hash;
      store.dirty = last !== text;
      store.error = '';
    } else if (res.status === 409) {
      store.conflict = { text: answer.text, hash: answer.hash };
    } else {
      throw new Error(answer.error);
    }
  } catch (err) {
    store.error = `Not saved: ${(err as Error).message}`;
  } finally {
    store.saving = false;
  }

  if (store.dirty && !store.error && store.autosave) {
    void save();
  }
}

export function resolveConflict(keepMine: boolean): void {
  const disk = store.conflict;

  if (!disk) {
    return;
  }

  if (keepMine) {
    hash = disk.hash;
    store.conflict = null;
    void save();
  } else {
    load(disk.text, disk.hash);
  }
}

function touched(): void {
  store.dirty = true;
  clearTimeout(timer);

  if (store.autosave) {
    timer = window.setTimeout(() => void save(), SAVE_DELAY);
  }
}

/**
 * Call after changing the document: makes it one undo step and saves it. Changes with the same
 * join key shortly after each other (typing in a field, dragging a slider) become one step.
 */
export function changed(join = ''): void {
  dropEmptyWaters(store.doc!.map);
  const text = toText(store.doc!);

  if (text === last) {
    return;
  }

  if (!join || join !== joinKey || Date.now() - joinAt > JOIN_MS) {
    undoStack.push(last);
    undoStack.splice(0, undoStack.length - Math.max(1, Math.min(MAX_STEPS, Math.floor(MAX_UNDO / text.length))));
  }

  joinKey = join;
  joinAt = Date.now();
  redoStack = [];
  last = text;
  historyChanged();
  touched();
}

function step(from: string[], to: string[]): void {
  const text = from.pop();

  if (text === undefined) {
    return;
  }

  to.push(last);
  last = text;
  joinKey = '';
  store.doc = parse(text);
  historyChanged();
  touched();
}

export const undo = () => step(undoStack, redoStack);
export const redo = () => step(redoStack, undoStack);

export function setAutosave(on: boolean): void {
  store.autosave = on;
  localStorage.setItem(AUTOSAVE_KEY, on ? '1' : '0');

  if (on) {
    void save();
  }
}

// --- biomes ----------------------------------------------------------------------------------

export const byKey = computed(() => new Map((store.doc?.biomes ?? []).map((b) => [b.key, b])));
export const current = computed(() => store.doc?.biomes.find((b) => b.id === ui.biome) ?? null);
export const currentKey = computed(() => current.value?.key ?? NO_BIOME);

function count(rows: string[]): Map<string, number> {
  const out = new Map<string, number>();

  for (const row of rows) {
    for (const c of row) {
      out.set(c, (out.get(c) ?? 0) + 1);
    }
  }

  return out;
}

export const counts = computed(() => count(store.doc?.map.rows ?? []));

/** Tiles painted as each kind of water. */
export const waterTiles = computed(() => {
  const map = store.doc?.map;
  const tiles = new Map<string, number>();
  count(toRaw(map?.waters) ?? []).forEach((n, key) => tiles.set(key, n * waterCell(map!) ** 2));

  return tiles;
});

/** What the tools paint on: the biomes, or in the water view the waters. */
export const layer = () => (ui.view === 'water' ? waterLayer(store.doc!.map) : store.doc!.map);

export const waterSizes = computed(() => (store.doc ? waterSquares(store.doc.map) : []));

/** Tiles along one side of the squares the tools paint. */
export const square = computed(() =>
  ui.view !== 'water' ? store.doc!.map.cell : waterSizes.value.includes(ui.waterSquare) ? ui.waterSquare : waterSizes.value[waterSizes.value.length - 1]
);

/** The letter in hand, for that. */
export const paintKey = computed(() => (ui.view === 'water' ? ui.water : currentKey.value));

export function addBiome(): void {
  const doc = store.doc!;
  const from = current.value ?? doc.biomes[0];
  const keys = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789'.split('');
  const key = keys.find((k) => !byKey.value.has(k));

  if (!key) {
    return;
  }

  let n = 1;

  while (doc.biomes.some((b) => b.id === `biome-${n}`)) {
    n++;
  }

  const fresh: Biome = {
    minClear: 25,
    weatherChance: 3,
    minWeather: 20,
    clearChance: 9,
    ...(from ? JSON.parse(JSON.stringify(from)) : { weather: { rainLight: 20 } }),
    id: `biome-${n}`,
    name: `New biome ${n}`,
    key,
    color: '#' + Math.floor(0x404040 + Math.random() * 0xbfbfbf).toString(16).padStart(6, '0')
  };
  doc.biomes.push(fresh);
  ui.biome = fresh.id;
  changed();
}

/** Removes a biome; its squares become "no weather". Ctrl+Z brings it back. */
export function removeBiome(biome: Biome): void {
  const doc = store.doc!;
  doc.map.rows = doc.map.rows.map((r) => r.split(biome.key).join(NO_BIOME));
  doc.biomes = doc.biomes.filter((b) => b.id !== biome.id);
  ui.biome = doc.biomes[0]?.id ?? '';
  changed();
}

/** Repaints the touching squares whose water is painted alike, from the one a tile is in. */
export function fillWaters(tileX: number, tileY: number): void {
  const waters = layer();
  const cell = Math.floor(tileY / waters.cell) * waters.width + Math.floor(tileX / waters.cell);
  const key = waters.rows[(cell / waters.width) | 0][cell % waters.width];
  // Only those count as painted here, so they make one area.
  const same = waters.rows.map((r) => [...r].map((c) => (c === key ? '#' : NO_WATER)).join(''));
  const { areas, of } = findAreas({ ...waters, rows: same });

  if (fillCells(waters, areas[of[cell]].cells, ui.water)) {
    changed();
  }
}

export function fillArea(cell: number): void {
  const doc = store.doc!;
  const { areas, of } = areaMap.value;
  // Squares without a biome have no area: treat the touching empty ones as one.
  const empty = of[cell] < 0 ? findAreas({ ...doc.map, rows: doc.map.rows.map((r) => r.replace(/[^.]/g, ' ').replace(/\./g, '#').replace(/ /g, NO_BIOME)) }) : null;
  const cells = empty ? empty.areas[empty.of[cell]].cells : areas[of[cell]].cells;

  if (fillCells(doc.map, cells, currentKey.value)) {
    changed();
  }
}

// --- weather preview ---------------------------------------------------------------------------

export const areaMap = computed(() => (store.doc ? findAreas(store.doc.map) : { areas: [], of: new Int32Array() }));

export const now = ref(Date.now());
export const shownTime = computed(() => now.value + ui.offset * 60000);
export const shownRoll = computed(() => (store.doc ? rollIndex(store.doc, shownTime.value) : 0));

// Working out the weather since the start date is the slow part, so keep it until the settings
// or the area change.
const cache = new Map<string, AreaWeather>();

export function weatherOf(area: Area): AreaWeather | null {
  const doc = store.doc;
  const biome = byKey.value.get(area.key);

  if (!doc || !biome) {
    return null;
  }

  const { minClear, weatherChance, minWeather, clearChance, weather } = biome;
  const key = JSON.stringify([doc.seed, doc.rollMinutes, biome.id, area.x, area.y, minClear, weatherChance, minWeather, clearChance, weather]);
  let line = cache.get(key);

  if (!line) {
    if (cache.size > 500) {
      cache.clear();
    }

    line = new AreaWeather(JSON.parse(JSON.stringify(biome)), areaSeed(doc.seed, biome.id, area.x, area.y), doc.rollMinutes);
    cache.set(key, line);
  }

  return line;
}

export const spells = computed<(Spell | null)[]>(() => areaMap.value.areas.map((a) => weatherOf(a)?.at(shownRoll.value) ?? null));

export const lookedAt = computed(() => (ui.cell >= 0 ? (areaMap.value.areas[areaMap.value.of[ui.cell]] ?? null) : null));

export function startClock(): void {
  let before = performance.now();

  window.setInterval(() => {
    const t = performance.now();

    if (ui.playing) {
      ui.offset += ((t - before) / 1000) * 20;

      if (ui.offset >= RANGE_MINUTES) {
        ui.offset = 0;
      }
    }

    before = t;

    // The clock itself only needs to move now and then.
    if (Date.now() - now.value > 5000) {
      now.value = Date.now();
    }
  }, 100);
}

export const RANGE_MINUTES = 24 * 60;

watch(
  () => ui.playing,
  (on) => {
    if (on) {
      ui.view = 'weather';
    }
  }
);
