# Particle editor

A browser editor for the client's particle data (`src/ClassicUO.Client/Data/Particles`). It writes the JSON and PNG files; the running client reloads them within a moment, so the game is the preview.

## Start

```powershell
.\scripts\run-editor.ps1          # installs, builds if needed, serves http://127.0.0.1:5178/ and opens it
.\scripts\run-dev.ps1 -Editor     # builds and starts the client, and the editor in its own window
```

Or by hand, from this folder: `npm ci`, `npm run build`, `npm start` (options: `--data <folder>`, `--port <n>`, `--open`).

The editor edits `RIXUO_PARTICLES_DIR` when set, otherwise the repository copy, which is the folder `scripts/run-dev.ps1` points the client at.

## Use

- **Effects:** forms for the effect, its light and each emitter, with curve and gradient editors and a strip that shows one particle over its life (texture frame, colour, alpha, size).
- **Textures:** drop PNGs to add them to `textures/`. White art works best because the colour gradient tints it. Lay animation frames out left to right.
- **Bindings:** which server effects (0xC7 particle number or effect graphic) get which particle effects, which buffs show an effect on a character, which sounds play an effect (Recall, Earthquake) and which ground items carry one (fields, moongates). The **sound** column tells apart spells that share a graphic; **caster** and **area** apply to sound-only rows; **items** takes graphics separated by commas.
- **Settings:** `config.json`.

Changes save automatically about a third of a second after you stop typing. Turn **autosave** off to save with Ctrl+S. The warnings badge lists the problems the game would log for the current files.

## Playing effects in the game

When a client started with `scripts/run-dev.ps1` is running, the top bar shows **game: <character>**. Then:

- **▶ Play** saves, then plays the effect at your character. **at z+** sets the height (default 6).
- **■** stops effects started from the editor. Looping effects (duration -1) run until you stop them.
- **➶ <binding>** fires a binding that uses the effect, the way the server would: moving bindings fly from your character in the direction it faces. The Bindings tab has the same button on each row. On a buff binding, ➶ shows the effect on your character as if the buff were up, until you press it again or ■ Stop. On a sound-only binding it plays the impact on you (an Earthquake binding at the size your Magery gives); on an item binding it shows the effect on the tile in front of you until ■ Stop.
- **replay on save** plays the effect again every time it is saved, so you can tweak a value and watch the result.
- **👁** on an emitter or on the Light card hides it in the game, so you can see what each part does. Alt+click an emitter's 👁 to show only that emitter (and no light); Alt+click it again to show everything. Hidden emitters still simulate, so showing one again brings back its particles mid-flight. This applies wherever the effect plays (▶ Play, bindings, weather, buffs). It is never saved to the file. **N hidden · show all** next to ■ shows the whole effect again. Closing or reloading the editor shows everything again.
- **▶ Play as weather** appears instead for effects with a `view` spawn shape (rain, snow). It shows the effect as the weather until you press **■**, and saved edits apply while it runs. The shipped weather effects are `weather_rain_light`, `weather_rain_heavy`, `weather_snow_light` and `weather_snow_heavy`; the game picks them from the server's weather (see the data folder's README).

The game reports what it did (or why it could not, for example at the login screen) in a message at the bottom right. If no game is linked, ▶ Play copies the `-particle` chat command instead.

This works through files in `Data/Particles/.editor/`, which git ignores: the editor writes `command.json` and the game answers in `client.json` (see `ParticleEditorLink.cs`). The game opens no network port. It ignores commands older than 10 seconds and waits for a pending reload before it plays, so it always plays what you just saved.

Every tab has a **JSON** view that edits the file text directly. Comments are kept there, but a form edit rewrites the file without them.

If a file changes on disk while you have unsaved edits to it, for example in a text editor, the editor asks whether to keep your version or take the one on disk. It never overwrites a change it has not seen.

## Development

```
npm run dev        # Vite dev server with the same file API, on http://127.0.0.1:5179/
npm test           # formatter, validator, store and API tests
npm run typecheck
```

- `server/api.mjs`: the file API, also mounted into the Vite dev server.
- `server/index.mjs`: the standalone server.
- `src/store.ts`: documents, autosave and disk sync.
- `src/lib/validate.ts`: mirrors the warnings in `ParticleCompiler.cs` and `ParticleLibrary.cs`.
- `src/lib/lut.ts`: mirrors the curve and gradient tables in `ParticleDefinitions.cs`.
- `src/lib/schema.ts`: field defaults from `ParticleFiles.cs`.

When you add a field to the C# file model, update `src/types.ts` and `src/lib/schema.ts`. Add it to `src/lib/validate.ts` too if the compiler checks it, and to the emitter form.

The server listens on 127.0.0.1 only. It refuses requests whose Host or Origin is not localhost, and it accepts writes only as JSON or PNG bodies, so other websites cannot read or change your files through it.
