// Which emitters and effect lights the editor hides in the game (the 👁 toggles). Editor-only:
// never saved to the effect files. The game matches names without regard to case.

export interface Hidden {
  /** "effect/emitter" keys, lower case. */
  emitters: Record<string, true>;
  /** Effect ids, lower case. */
  lights: Record<string, true>;
}

export const emitterKey = (effect: string, emitter: string): string => `${effect}/${emitter}`.toLowerCase();

export function isEmitterHidden(h: Hidden, effect: string, emitter: string): boolean {
  return !!h.emitters[emitterKey(effect, emitter)];
}

export function isLightHidden(h: Hidden, effect: string): boolean {
  return !!h.lights[effect.toLowerCase()];
}

export function setEmitterHidden(h: Hidden, effect: string, emitter: string, hide: boolean): void {
  const key = emitterKey(effect, emitter);

  if (hide) {
    h.emitters[key] = true;
  } else {
    delete h.emitters[key];
  }
}

export function setLightHidden(h: Hidden, effect: string, hide: boolean): void {
  if (hide) {
    h.lights[effect.toLowerCase()] = true;
  } else {
    delete h.lights[effect.toLowerCase()];
  }
}

/**
 * Alt-click: show only this emitter (and hide the light). Doing it again on an emitter that is
 * already shown alone shows everything in the effect again.
 */
export function solo(h: Hidden, effect: string, emitters: string[], only: string): void {
  const alone = !isEmitterHidden(h, effect, only) && emitters.every((n) => n === only || isEmitterHidden(h, effect, n));

  for (const n of emitters) {
    setEmitterHidden(h, effect, n, !alone && n !== only);
  }

  setLightHidden(h, effect, !alone);
}

/** Shows every emitter and the light of one effect. */
export function showAll(h: Hidden, effect: string, emitters: string[]): void {
  for (const n of emitters) {
    setEmitterHidden(h, effect, n, false);
  }

  setLightHidden(h, effect, false);
}

/** How many of this effect's emitters (and its light) are hidden. */
export function hiddenCount(h: Hidden, effect: string, emitters: string[]): number {
  return emitters.filter((n) => isEmitterHidden(h, effect, n)).length + (isLightHidden(h, effect) ? 1 : 0);
}

/** The lists every game command carries. */
export function hiddenLists(h: Hidden): { hidden: string[]; hiddenLights: string[] } {
  return { hidden: Object.keys(h.emitters).sort(), hiddenLights: Object.keys(h.lights).sort() };
}
