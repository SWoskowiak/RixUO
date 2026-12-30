# Biome editor

A browser editor for the weather biomes in `src/ClassicUO.Client/Data/Weather/biomes.json`: paint them on the world map, set their weather, and see what the shared seed makes of it.

The client shows this weather with **Options → Video → Weather → RixUO Biomes**, the default, on Felucca and Trammel. Other facets have no biomes and keep the server's weather. The game reads the file again when it changes, so with the client started by `scripts/run-dev.ps1`, which points it at the repository's data, an edit shows within a second or so.

## Start

```powershell
.\scripts\run-biome-editor.ps1    # installs, builds if needed, serves http://127.0.0.1:5180/ and opens it
```

Or by hand, from this folder: `npm ci`, `npm run build`, `npm start` (options: `--data <folder>`, `--port <n>`, `--open`). `RIXUO_WEATHER_DIR` points it at another folder.

## Use

- **Paint:** pick a biome on the left, then use the **Brush** (B, size with `[` and `]`), a **Rectangle** (R) or **Fill** (F), which changes a whole area. The right button erases. Alt+click picks the biome under the pointer. A square is 64 × 64 tiles, the smallest a biome can be.
- **Move:** the wheel zooms; the middle button, or Space and dragging, moves the map.
- **Settings:** on the right, for the selected biome. The bar shows what they come down to in the long run.
- **Weather:** switch the map to **Weather**, then drag the time or press ▶ to run through the next 24 hours. **Look** (L) and a click on an area lists its coming weather.
- **Undo** with Ctrl+Z, redo with Ctrl+Y. Changes save by themselves; turn **autosave** off to save with Ctrl+S.

In the game, where you log in, recall or gate to, the ground is as the weather there has left it: under full snow if it has snowed long enough, half melted if it stopped a while ago, or still wet after rain (`PastWeather.cs`, with the times in `Data/Materials/materials.json`).

You stay in an area until you are 4 tiles out of it, so the weather does not flicker along a border. Light rain and snow look like the light effects, heavy ones and storms like the heavy ones, and storms thunder.

If the file changes on disk while you have unsaved changes, the editor asks which one to keep.

## How the weather is decided

Nothing is sent between players: everybody works out the same weather from the file and the UTC time.

1. Squares of one biome that touch along their sides are one **area**. Each area has its own weather. Its seed is the FNV-1a hash of `seed|biome id|x|y`, with the area's first square (top row, then left).
2. Time is cut into **rolls** of `rollMinutes`, counted from `start`. Every area starts out clear.
3. A clear area stays clear for `minClear` minutes. From then on every roll has a chance of `weatherChance` % to start weather. The `weather` weights decide which kind.
4. Weather lasts `minWeather` minutes. From then on every roll has a chance of `clearChance` % to clear up.

A roll is a hash of the area's seed, the roll's number and what it is for (0 start weather, 1 which kind, 2 clear up). `src/lib/weather.ts` has the exact steps and the game repeats them in `src/ClassicUO.Client/Game/Biomes`; both have tests that pin the same results.

Changing the seed, the start date or the roll length changes the weather everywhere. Changing a biome's rules changes the weather in its areas. Painting changes an area's weather if it moves its first square, so players need the same file to see the same weather.

## Development

```
npm run dev        # Vite dev server with the same file API, on http://127.0.0.1:5181/
npm test
npm run typecheck
```

The map is `public/worldmap.webp`, one pixel per tile. It leaves out the empty strip east of x 6144. The server listens on 127.0.0.1 only and shares its file helpers with the particle editor's server.
