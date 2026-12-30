// Sends play / stop / fire / hide commands to the running game and reports what it did.
//
// The editor server writes Data/Particles/.editor/command.json; the client
// (ParticleEditorLink.cs) runs it and answers in .editor/client.json, which reaches this
// page as a "game" server-sent event.

import { watch } from 'vue';
import { api, type GameCommand } from './lib/api';
import { effectId } from './lib/validate';
import { hiddenLists } from './lib/visibility';
import { saveAll, store } from './store';

const ACK_TIMEOUT_MS = 4000;
let noticeId = 0;

export function notify(text: string, kind: 'ok' | 'warn' | 'error' = 'ok'): void {
  const id = ++noticeId;
  store.notice = { id, text, kind };
  setTimeout(() => {
    if (store.notice?.id === id) {
      store.notice = null;
    }
  }, kind === 'ok' ? 2500 : 6000);
}

function waitForAck(seq: number): Promise<{ ok: boolean; message: string } | null> {
  return new Promise((resolve) => {
    const done = (value: { ok: boolean; message: string } | null) => {
      clearTimeout(timer);
      stop();
      resolve(value);
    };
    const stop = watch(
      () => store.game.ack,
      (ack) => {
        if (ack && ack.seq === seq) {
          done(ack);
        }
      },
      { immediate: true }
    );
    const timer = setTimeout(() => done(null), ACK_TIMEOUT_MS);
  });
}

export interface RunOptions {
  /** Chat command to copy when the game is not connected, e.g. "-particle spell_fireball_impact". */
  fallback?: string;
  /** Report only problems (for automatic replays). */
  quiet?: boolean;
}

let queue: Promise<unknown> = Promise.resolve();

/**
 * Runs game commands one at a time. The game reads a single command file, so a command
 * written before it answered the previous one would replace that one unseen.
 */
function enqueue<T>(task: () => Promise<T>): Promise<T> {
  const run = queue.then(task, task);
  queue = run.catch(() => undefined);

  return run;
}

export function runInGame(cmd: GameCommand, options: RunOptions = {}): Promise<boolean> {
  return enqueue(() => send(cmd, options));
}

let hideQueued = false;

/**
 * Tells the game which emitters and lights are hidden. Toggles made while a command is on its
 * way collapse into one update, sent with the state at that moment. Every other command
 * carries the same lists, so nothing is lost while the game is not linked.
 */
export function syncHidden(): void {
  if (!store.game.connected || hideQueued) {
    return;
  }

  hideQueued = true;
  void enqueue(() => {
    hideQueued = false;

    return send({ action: 'hide' }, { quiet: true });
  });
}

// A game that starts (or restarts) while the editor is open gets the current lists. When the
// editor opens, they are empty, which also clears anything left hidden by an earlier session.
watch(
  () => [store.game.connected, store.game.pid] as const,
  ([connected]) => {
    if (connected) {
      syncHidden();
    }
  }
);

// Closing or reloading the editor forgets what was hidden, so show it all again in the game.
window.addEventListener('pagehide', () => {
  const { hidden, hiddenLights } = hiddenLists(store.hidden);

  if (store.game.connected && (hidden.length || hiddenLights.length)) {
    void fetch('/api/game/command', {
      method: 'POST',
      keepalive: true,
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: 'hide', hidden: [], hiddenLights: [] })
    }).catch(() => undefined);
  }
});

async function send(cmd: GameCommand, options: RunOptions): Promise<boolean> {
  if (!store.game.connected) {
    if (options.quiet) {
      return false;
    }

    if (options.fallback) {
      try {
        await navigator.clipboard.writeText(options.fallback);
        notify(`The game is not linked to this folder. Copied "${options.fallback}" for the game chat instead.`, 'warn');

        return false;
      } catch {
        // clipboard refused; fall through
      }
    }

    notify('The game is not linked to this folder. Start it with scripts/run-dev.ps1.', 'warn');

    return false;
  }

  // The game plays what is on disk, so write pending edits first. The client waits for
  // the reload those saves cause before it plays. Hiding needs no save.
  if (cmd.action !== 'hide') {
    await saveAll();
  }

  if (cmd.action === 'play') {
    const doc = store.docs.find((d) => d.kind === 'effect' && effectId(d) === cmd.effect);

    if (doc && doc.status !== 'saved') {
      notify(doc.parseError ? 'Fix the JSON error before playing.' : `${doc.path} is not saved (${doc.status}).`, 'error');

      return false;
    }
  }

  let seq: number;

  try {
    const res = await api.command({ ...cmd, ...hiddenLists(store.hidden) });
    seq = res.seq;
    store.game = { ...res.game, ack: store.game.ack };
  } catch (err) {
    notify(err instanceof Error ? err.message : String(err), 'error');

    return false;
  }

  const ack = await waitForAck(seq);

  if (!ack) {
    notify('The game did not answer. It may be loading or paused.', 'warn');

    return false;
  }

  if (!ack.ok || !options.quiet) {
    notify(ack.message, ack.ok ? 'ok' : 'error');
  }

  return ack.ok;
}
