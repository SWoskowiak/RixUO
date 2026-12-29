// Editor state: every document in the data folder, kept in step with the disk.
//
// Forms edit doc.data. A synchronous deep watcher reformats doc.text from it and schedules
// an autosave. The Raw JSON view edits doc.text instead and only updates doc.data (and
// saves) while the text parses, so comments typed there survive until a form edit.
//
// Saves send the hash of the disk version the edit started from. When the server reports a
// different file on disk the doc goes into "conflict" and the user picks a side.

import { parse, printParseErrorCode, type ParseError } from 'jsonc-parser';
import { computed, reactive, watch, type WatchStopHandle } from 'vue';
import { api, ApiError, type DiskDoc, type GameStatus } from './lib/api';
import { formatJson } from './lib/format';
import type { Hidden } from './lib/visibility';
import { effectId, textureSizes, validateAll } from './lib/validate';
import type { Doc, Issue, TextureInfo } from './types';

const AUTOSAVE_KEY = 'particle-editor.autosave';
const SAVE_DELAY_MS = 350;
const NAME = /^[A-Za-z0-9_-][A-Za-z0-9_.-]{0,63}$/;

export const store = reactive({
  dir: '',
  docs: [] as Doc[],
  textures: [] as TextureInfo[],
  loaded: false,
  loadError: null as string | null,
  connected: false,
  autosave: localStorage.getItem(AUTOSAVE_KEY) !== 'false',
  /** Bumped after every refresh, so image URLs can bust the cache. */
  revision: 0,
  /** The running game client, if it is linked to this data folder. */
  game: { connected: false } as GameStatus,
  /** Emitters and lights hidden in the game (editor only, never saved; see lib/visibility.ts). */
  hidden: { emitters: {}, lights: {} } as Hidden,
  /** A short message shown at the bottom of the window. */
  notice: null as null | { id: number; text: string; kind: 'ok' | 'warn' | 'error' }
});

export const issues = computed<Issue[]>(() => validateAll(store.docs, textureSizes(store.textures)));

export const dirtyCount = computed(() => store.docs.filter((d) => d.status !== 'saved').length);

export function setAutosave(on: boolean): void {
  store.autosave = on;
  localStorage.setItem(AUTOSAVE_KEY, String(on));

  if (on) {
    for (const d of store.docs) {
      if (d.status === 'dirty') {
        scheduleSave(d, 0);
      }
    }
  }
}

export function isValidName(name: string): boolean {
  return NAME.test(name) && !name.includes('..');
}

export function parseJsonc(text: string): { data: any; error: string | null } {
  const errors: ParseError[] = [];
  const data = parse(text, errors, { allowTrailingComma: true, disallowComments: false });

  if (errors.length > 0) {
    const e = errors[0];
    const line = text.slice(0, e.offset).split('\n').length;

    return { data: undefined, error: `JSON error on line ${line}: ${printParseErrorCode(e.error)}` };
  }

  return { data: data ?? {}, error: null };
}

// --- document bookkeeping ----------------------------------------------------------------

let applying = false;
const stops = new Map<Doc, WatchStopHandle>();
const timers = new Map<Doc, ReturnType<typeof setTimeout>>();
const inFlight = new Map<Doc, Promise<void>>();

function addDoc(disk: Omit<DiskDoc, 'hash'> & { hash: string | null }, status: Doc['status'] = 'saved'): Doc {
  const { data, error } = parseJsonc(disk.text);
  store.docs.push({
    path: disk.path,
    kind: disk.kind,
    id: disk.id,
    text: disk.text,
    data: data ?? {},
    hash: disk.hash,
    status,
    parseError: error,
    error: null,
    conflict: null
  });

  const doc = store.docs[store.docs.length - 1]; // the reactive proxy
  stops.set(
    doc,
    watch(
      () => doc.data,
      () => {
        if (applying) {
          return;
        }

        doc.text = formatJson(doc.data);
        doc.parseError = null;
        markDirty(doc);
      },
      { deep: true, flush: 'sync' }
    )
  );

  return doc;
}

function removeDoc(doc: Doc): void {
  stops.get(doc)?.();
  stops.delete(doc);
  clearTimeout(timers.get(doc));
  timers.delete(doc);

  const i = store.docs.indexOf(doc);

  if (i >= 0) {
    store.docs.splice(i, 1);
  }
}

function applyDisk(doc: Doc, text: string, hash: string | null): void {
  const { data, error } = parseJsonc(text);
  applying = true;

  try {
    doc.text = text;
    doc.parseError = error;

    if (!error) {
      doc.data = data;
    }
  } finally {
    applying = false;
  }

  doc.hash = hash;
  doc.status = 'saved';
  doc.conflict = null;
  doc.error = null;
}

function markDirty(doc: Doc): void {
  if (doc.status === 'conflict') {
    return;
  }

  doc.status = 'dirty';
  doc.error = null;
  scheduleSave(doc);
}

function scheduleSave(doc: Doc, delay = SAVE_DELAY_MS): void {
  if (!store.autosave) {
    return;
  }

  clearTimeout(timers.get(doc));
  timers.set(
    doc,
    setTimeout(() => void save(doc), delay)
  );
}

export function findDoc(path: string): Doc | undefined {
  return store.docs.find((d) => d.path === path);
}

/** Edits from the Raw JSON view: keep the text verbatim, update data only when it parses. */
export function setText(doc: Doc, text: string): void {
  if (text === doc.text) {
    return;
  }

  const { data, error } = parseJsonc(text);
  doc.text = text;
  doc.parseError = error;

  if (!error) {
    applying = true;

    try {
      doc.data = data;
    } finally {
      applying = false;
    }
  }

  markDirty(doc);
}

export async function save(doc: Doc): Promise<void> {
  clearTimeout(timers.get(doc));

  if (doc.parseError || doc.status === 'conflict' || !store.docs.includes(doc)) {
    return;
  }

  const running = inFlight.get(doc);

  if (running) {
    // Wait for the save on the wire, then save whatever changed meanwhile.
    await running;

    if (doc.status === 'dirty' || doc.status === 'error') {
      await save(doc);
    }

    return;
  }

  const done = write(doc);
  inFlight.set(doc, done);

  try {
    await done;
  } finally {
    inFlight.delete(doc);
  }

  if (doc.status === 'dirty' && store.autosave) {
    void save(doc);
  }
}

async function write(doc: Doc): Promise<void> {
  const text = doc.text;
  doc.status = 'saving';

  try {
    const result = await api.putDoc(doc.path, text, doc.hash);
    doc.hash = result.hash;
    doc.error = null;
    doc.status = doc.text === text ? 'saved' : 'dirty';
  } catch (err) {
    if (err instanceof ApiError && err.status === 409 && err.body?.conflict) {
      doc.status = 'conflict';
      doc.conflict = { text: err.body.text, hash: err.body.hash };
    } else {
      doc.status = 'error';
      doc.error = err instanceof Error ? err.message : String(err);
    }
  }
}

export async function saveAll(): Promise<void> {
  await Promise.all(store.docs.filter((d) => d.status === 'dirty' || d.status === 'error').map(save));
}

/** Throw away local edits and take the disk version. */
export function useDisk(doc: Doc): void {
  if (!doc.conflict) {
    return;
  }

  if (doc.conflict.text === null) {
    removeDoc(doc);

    return;
  }

  applyDisk(doc, doc.conflict.text, doc.conflict.hash);
}

/** Keep local edits and write them over the disk version. */
export function keepMine(doc: Doc): void {
  if (!doc.conflict) {
    return;
  }

  doc.hash = doc.conflict.hash;
  doc.conflict = null;
  doc.status = 'dirty';
  void save(doc);
}

/** Undo unsaved local edits by reloading the disk version. */
export async function revert(doc: Doc): Promise<void> {
  const disk = (await api.state()).docs.find((d) => d.path === doc.path);

  if (disk) {
    applyDisk(doc, disk.text, disk.hash);
  } else if (doc.hash === null) {
    removeDoc(doc);
  }
}

// --- sync with disk ----------------------------------------------------------------------

let refreshing: Promise<void> | null = null;
let again = false;

export function refresh(): Promise<void> {
  if (refreshing) {
    again = true;

    return refreshing;
  }

  refreshing = (async () => {
    try {
      do {
        again = false;
        await refreshOnce();
      } while (again);
    } finally {
      refreshing = null;
    }
  })();

  return refreshing;
}

async function refreshOnce(): Promise<void> {
  let state;

  try {
    state = await api.state();
    store.loadError = null;
  } catch (err) {
    store.loadError = err instanceof Error ? err.message : String(err);

    return;
  }

  store.dir = state.dir;
  const seen = new Set<string>();

  for (const disk of state.docs) {
    seen.add(disk.path);
    const doc = findDoc(disk.path);

    if (!doc) {
      addDoc(disk);
    } else if (disk.hash === doc.hash || inFlight.has(doc)) {
      // up to date, or our own save is about to report the new hash
    } else if (doc.status === 'saved') {
      applyDisk(doc, disk.text, disk.hash);
    } else if (doc.status === 'conflict') {
      doc.conflict = { text: disk.text, hash: disk.hash };
    } else if (disk.text === doc.text) {
      doc.hash = disk.hash;
      doc.status = 'saved';
    } else {
      clearTimeout(timers.get(doc));
      doc.status = 'conflict';
      doc.conflict = { text: disk.text, hash: disk.hash };
    }
  }

  for (const doc of [...store.docs]) {
    if (seen.has(doc.path) || doc.hash === null || inFlight.has(doc)) {
      continue;
    }

    if (doc.status === 'saved') {
      removeDoc(doc);
    } else {
      // Deleted on disk while edited here.
      clearTimeout(timers.get(doc));
      doc.status = 'conflict';
      doc.conflict = { text: null, hash: null };
    }
  }

  store.textures = state.textures;
  store.revision++;
  store.loaded = true;
}

let events: EventSource | null = null;

export function connect(): void {
  events?.close();
  events = new EventSource('/api/events');
  events.onopen = () => (store.connected = true);
  events.onerror = () => (store.connected = false);
  events.addEventListener('hello', () => void refresh());
  events.addEventListener('change', () => void refresh());
  events.addEventListener('game', (e) => {
    try {
      store.game = JSON.parse((e as MessageEvent).data);
    } catch {
      // ignore a malformed event
    }
  });
}

// --- effect actions ----------------------------------------------------------------------

export function effectDocs(): Doc[] {
  return store.docs.filter((d) => d.kind === 'effect').sort((a, b) => a.id.localeCompare(b.id));
}

export function effectIds(): string[] {
  return effectDocs().map(effectId);
}

export function nameError(id: string): string | null {
  if (!isValidName(id)) {
    return 'Use letters, digits, _ - and . (up to 64 characters).';
  }

  if (store.docs.some((d) => d.kind === 'effect' && effectId(d).toLowerCase() === id.toLowerCase())) {
    return `An effect named '${id}' already exists.`;
  }

  return null;
}

export function createEffect(id: string, data: unknown): Doc {
  const error = nameError(id);

  if (error) {
    throw new Error(error);
  }

  const doc = addDoc({ path: `effects/${id}.json`, kind: 'effect', id, text: formatJson(data), hash: null }, 'dirty');
  void save(doc);

  return doc;
}

export async function deleteEffect(doc: Doc): Promise<void> {
  if (doc.hash === null) {
    removeDoc(doc);

    return;
  }

  try {
    await api.deleteDoc(doc.path, doc.hash);
    removeDoc(doc);
  } catch (err) {
    if (err instanceof ApiError && err.status === 409 && err.body?.conflict) {
      doc.status = 'conflict';
      doc.conflict = { text: err.body.text, hash: err.body.hash };
    } else {
      throw err;
    }
  }
}

/** Saves the effect under a new file name, deletes the old file and repoints bindings. */
export async function renameEffect(doc: Doc, newId: string): Promise<Doc> {
  const oldId = effectId(doc);
  const data = JSON.parse(JSON.stringify(doc.data ?? {}));
  delete data.id;

  const created = createEffect(newId, data);
  await save(created);

  if (created.status !== 'saved') {
    throw new Error(created.error ?? `could not save ${created.path}`);
  }

  await deleteEffect(doc);

  const bindings = store.docs.find((d) => d.kind === 'bindings');

  for (const b of bindings?.data?.bindings ?? []) {
    if (b?.attach === oldId) {
      b.attach = newId;
    }

    if (b?.impact === oldId) {
      b.impact = newId;
    }
  }

  return created;
}

/** The bindings document, created on first use. */
export function bindingsDoc(): Doc {
  return store.docs.find((d) => d.kind === 'bindings') ?? addDoc({ path: 'bindings.json', kind: 'bindings', id: 'bindings', text: '{\n  "bindings": []\n}\n', hash: null }, 'saved');
}

export function configDoc(): Doc {
  return store.docs.find((d) => d.kind === 'config') ?? addDoc({ path: 'config.json', kind: 'config', id: 'config', text: '{}\n', hash: null }, 'saved');
}

// --- textures ----------------------------------------------------------------------------

export async function uploadTexture(name: string, file: Blob, overwrite: boolean): Promise<void> {
  await api.putTexture(name, file, overwrite);
  await refresh();
}

export async function deleteTexture(t: TextureInfo): Promise<void> {
  await api.deleteTexture(t.path);
  await refresh();
}

/** Effects (and emitters) that use a texture, for the textures view. */
export function textureUsage(name: string): string[] {
  const lower = name.toLowerCase();
  const uses: string[] = [];

  for (const d of effectDocs()) {
    if (typeof d.data?.light?.texture === 'string' && d.data.light.texture.toLowerCase() === lower) {
      uses.push(`${effectId(d)} (light)`);
    }

    (Array.isArray(d.data?.emitters) ? d.data.emitters : []).forEach((e: any, i: number) => {
      const t = typeof e?.texture === 'string' && e.texture.trim() ? e.texture.trim() : 'px2';

      if (t.toLowerCase() === lower) {
        uses.push(`${effectId(d)}.${e?.name || `emitter${i}`}`);
      }
    });
  }

  return uses;
}
