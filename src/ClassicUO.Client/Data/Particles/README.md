# Particle effects

Files in this folder define the client-side particle effects. The client reloads them a moment after you save any `.json` or `.png` file, so you can edit while playing.

```
config.json        global settings (pool size, daylight lighting, pixel snapping)
bindings.json      which server effects get which particle effect
effects/*.json     one effect per file; the id is the file name
textures/*.png     sprites; the name is the file name, horizontal strips for animation
```

The client reads this folder from `Data/Particles` next to the executable. To edit the copy in the repository directly, set the environment variable `RIXUO_PARTICLES_DIR` to its full path before starting the client.

Problems (bad colours, unknown modes such as a misspelt `blend`, missing textures, bindings that name missing effects) are written to the client log as `Particles: ...` warnings. A file that fails to parse keeps its previous version until it is fixed. Unknown field names are ignored silently, so a misspelt field just keeps its default. The particle editor shows the same warnings as you type.

Files may contain `//` comments, but the editor's forms rewrite a file without them. Put notes for an effect in its `description` field instead.

## Editor

`tools/particle-editor` is a browser editor for this folder: effect forms with curve and gradient editors, a texture library with PNG upload, bindings and settings. It saves straight into this folder, so the running client reloads each change, and its ▶ Play button plays an effect in the running client (through the git-ignored `.editor` subfolder). Start it with `scripts/run-editor.ps1` (or `npm run build` then `npm start` in that folder) and open http://127.0.0.1:5178/. It edits the repository copy by default, the same folder `scripts/run-dev.ps1` points the client at.

## In-game commands

| Command | What it does |
|---|---|
| `-particle <effect> [height]` | Play an effect on your character. A weather effect becomes the weather instead; the same command again turns it off. |
| `-fireball [tiles]` | Fire a local fireball where you are facing (trail, light and impact) |
| `-particlereload` | Reload now |
| `-particlestats` | Show particle counts, the data folder and current warnings |

## Names and the options

**Options → RixUO Graphics → Particle FX** turns effects off by kind, and an effect's kind is the start of its name:

| Name | Option |
|---|---|
| `spell_*` | Spell effect particles: spells, their fields and the auras of buffs |
| `arrow_*`, `combat_*` | Physical Combat FX: blows and shots without magic (see Blows that hit) |
| `leaf_*` | Falling leaves |
| `weather_*` | None: weather has its own options (see Weather), and so have footsteps (`weather_step*`) |
| anything else | Static effect particles: forges, torches, moongates |

A binding goes by its `attach` effect, or by its `impact` if it has none. With an effect turned off, the game's own sprite and light show in its place, even where the binding hides them. The particle editor's ▶ Play plays effects of any kind, but not auras of a kind that is off.

With **ClassicUO** picked as the lighting system, effects still show but give no light: objects keep the client's own.

## Units

- **x/y:** tiles, and tiles per second.
- **z:** UO z units (1 z = 4 screen pixels), and z per second.
- **Time:** seconds.
- **Ranges:** `[value]` or `[min, max]`, picked at random per particle.
- **Curves:** `[[t, value], ...]`, where `t` runs from 0 to 1 over the particle's life.
- **Colours:** `#rrggbb` or `#rrggbbaa`.

## config.json

| Field | Default | Meaning |
|---|---|---|
| `enabled` | true | Turns the particle system on or off. |
| `maxParticles` | 65536 | Pool size. Spawns beyond it are dropped. |
| `maxLights` | 2048 | Most dynamic lights drawn per frame. |
| `daylightIntensity` | 0.35 | How strongly particle lights brighten the world in daylight. 0 turns daytime lighting off. |
| `interiorScale` | 2 | Indoors (under a floor or roof) a light also fills its room with a second, wider and dimmer pool that walls keep in. Its radius as a multiple of the light's, for lights without their own `interior` and for the client's lamps and candles. 0 turns it off. |
| `interiorIntensity` | 0.35 | That pool's intensity as a share of the light's. |
| `pixelSnap` | true | Keep unrotated particles on whole art pixels. |
| `lightBands` | 0 | Split the built-in light falloff into this many bands. 0 is smooth. |
| `logStats` | false | Log particle and light counts every 5 seconds. |
| `weatherHeavyAt` | 40 | Server rain or snow at or above this density (0-70) uses the heavy weather effect. |

## Effect

| Field | Meaning |
|---|---|
| `description` | Notes for people editing the effect. The game ignores it. |
| `duration` | Seconds the emitters run when the effect is played on its own (`-1` runs until stopped). Attached effects run while the server effect exists. |
| `light` | Optional light that follows the effect. See below. |
| `emitters` | List of emitters. |

### light

| Field | Default | Meaning |
|---|---|---|
| `radius` | 3 | Tiles. |
| `color` | `#ffffff` | Light colour. |
| `intensity` | 1 | Values above 1 brighten past normal. |
| `life` | 0 | Seconds. 0 means the light lasts while the effect is active. |
| `intensityOverLife` | | Curve over `life`. |
| `flicker` | 0 | Random flicker amount, 0 to 1. |
| `flickerSpeed` | 10 | How fast it flickers. |
| `fadeIn` | 0 | Seconds to fade in at the start. |
| `fadeOut` | 0.15 | Seconds to fade out after the effect stops. |
| `z` | 0 | Height offset. Negative values move the light pool down onto the ground. |
| `texture` | built-in `light` | Light shape. |
| `flame` | | The light of an open flame, `{ "softness": 1, "sway": 0.05, "rim": 0.1, "speed": 3 }`. `softness` is how wide the flame is taken to be, in tiles (up to 2): the wider, the softer the edges of shadows. `sway` is how far it moves, in tiles (up to 0.15), and the shadows' edges with it. `rim` is how much the edge of the light wavers, as a share of its radius (up to 0.5), while the middle stays steady; its colour deepens a little toward the edge. `speed` is how fast. Without `flame` the light is a steady lamp's. |
| `interior` | | Interior illumination: indoors, a second wider and dimmer pool that fills the room, `{ "radius": tiles, "intensity": share of the light's }`. Either left out uses config.json's `interiorScale` (times `radius`) and `interiorIntensity`. `"radius": 0` turns it off for this light. |

### emitter

| Field | Default | Meaning |
|---|---|---|
| `name` | | Keeps live particles linked to this emitter across reloads. |
| `texture` | `px2` | A PNG in `textures/`, or a built-in: `px1`–`px4`, `plus3`, `plus5`, `diamond5`, `streak6`, `streak10` (rain streaks), `ripple` (3 frames), `leaf` (6 frames), `chunk` (4 frames), `gust` (4 frames), `soft8`, `soft16`, `light`. |
| `frames`, `frameMode`, `fps` | 1, `life` | Animation strip. `frameMode` is `life`, `fps` or `random`. |
| `blend` | `additive` | `additive` (fire, sparks, magic) or `alpha` (smoke, dust). |
| `fade` | `smooth` | `dither` fades by switching pixels off, so edges stay hard pixel-art edges. |
| `delay`, `duration` | 0, -1 | Seconds. A `duration` of -1 uses the effect's duration. |
| `rate` | | Particles per second. |
| `ratePerTile` | | Particles per tile moved. Trails stay even at any speed. |
| `burst` | | Number of particles emitted once when the emitter starts. |
| `burstEvery` | 0 | Repeat the burst every this many seconds while the emitter runs, each where the effect is at that moment: pulses and ripples (the Energy Bolt trail). A number, or `[min, max]` for a new random wait before each repeat so copies of the effect (every torch) drift out of step. 0 bursts once. |
| `life` | `[0.5]` | Seconds. |
| `spawn.shape` | `point` | `point` spawns around the effect. `view` spawns anywhere on screen, `spawn.z` above the effect (weather); `rate` and `burst` are then per 1280×720 pixels of visible world and scale with the window and zoom. `area` spawns anywhere in the square of tiles a sound binding's `area` sets, and `edge` along its border; `rate` and `burst` are then per tile of the square or of its border, `spawn.radius` jitters each point, and without an area they cover the effect's own tile. `tiles` puts particles on the middle of each tile of that square, standing on that tile's own ground; `rate` and `burst` are per tile (a `burst` of 1 puts one on every tile), and tiles with a wall or another solid thing on them are left out. |
| `spawn.radius`, `spawn.z` | | Spawn offset: radius in tiles, z in z units. |
| `spawn.across` | 0 | Screen pixels. Above 0, particles spawn at the two tips of a line this far either side of the effect, square to the way it moves: the ends of a flying sprite drawn across its path, like the Energy Bolt. `velocity.orbit` turns opposite ways at the two tips, like wingtip vortices. |
| `spawn.behind` | 0 | Screen pixels. Particles spawn this far back along the way the effect moves, so a trail starts at the end of a flying sprite (an arrow's feathers) rather than over its middle. No effect while it stands still. |
| `velocity.speed` | | Horizontal speed, tiles/s. |
| `velocity.angle` | `[0, 360]` | Degrees on screen: 0 is right, 90 is down. |
| `velocity.up` | | Vertical speed, z/s. |
| `velocity.inherit` | | Fraction of the effect's own motion that particles take on. |
| `velocity.radial` | | Aim particles outward from the centre. |
| `velocity.orbit` | | Turn about the spawn centre, degrees per second; positive is clockwise on screen. With `radial` speed particles spiral out, or in with a negative speed. |
| `gravity` | 0 | z/s². Positive pulls down; negative makes particles rise. |
| `drag` | 0 | Speed loss per second. |
| `turbulence` | 0 | Random jitter, tiles/s². |
| `flutter` | 0 | How far it swings to either side as it falls, in tiles, like a leaf. Its `frames` are then its turns in the air, and it lies on a random one of them. |
| `size`, `sizeOverLife` | 1 | Scale of the texture. |
| `riseOverLife` | | Share of the texture that is out of the ground, 0 to 1, with its bottom edge kept in place: `[[0, 0], [0.12, 1], [0.8, 1], [1, 0]]` pushes it up fast, holds it and pulls it back. Left out, all of it shows. For unrotated particles. |
| `rotation`, `spin` | | Degrees, and degrees per second. Rotated particles are not pixel-snapped. |
| `along` | false | The rotation counts from the way the particle flies on screen as it starts. |
| `tint` | | Multiplies `color`. Where the game has a colour of its own, as for blows that hit, that takes its place, so leave it out for what should not change, such as sparks. |
| `color` | | Gradient, e.g. `[{ "t": 0, "c": "#fff6c8" }, { "t": 1, "c": "#7a1a0800" }]`. |
| `colorSteps` | 0 | Splits the gradient into this many flat steps, for a palette look. |
| `alphaOverLife` | | Multiplies the gradient's alpha. |
| `brightness` | 1 | Values above 1 make the particle glow brighter. |
| `collision.bounce`, `collision.friction` | 0.3, 0.4 | Bounce and friction against map surfaces and walls. |
| `collision.onGround` | `bounce` | `bounce`, `die` or `stick`. What sticks (falling snow) is gone where it lands on water or at its very edge. |
| `collision.stirs` | 0 | How easily whoever walks by stirs what lies on the ground: 0 is not at all, 1 a leaf. |
| `collision.restSpeed` | 6 | Particles slower than this stop bouncing and lie on the ground. |
| `collision.walls` | true | Also bounce off walls and other blocking statics. |
| `light` | | `{ "chance", "radius", "intensity", "color" }`: some particles carry a small light. |
| `depthBias` | 0 | Adds to draw depth. Positive values draw in front of more of the world. |
| `onHit` | | `{ "emitter": "splash", "chance": 0.5 }`: where a particle touches the ground, spawn the named emitter of the same effect. That emitter then only spawns on hits, `burst` particles each time. Needs `collision`. |

## Weather

Rain and snow are ordinary effects with `spawn.shape` `view`, kept running on your character:

| Effect | Shown for |
|---|---|
| `weather_rain_light` | Server rain below `weatherHeavyAt` |
| `weather_rain_heavy` | Server rain at or above it, and "a fierce storm approaches" |
| `weather_snow_light` | Server snow below `weatherHeavyAt` |
| `weather_snow_heavy` | Server snow at or above it |

The server's density (0-70) also scales how much of the effect you see. Each effect is authored at the top of its band: the light effects at `weatherHeavyAt`, the heavy ones at 70. Rain at density 20 with the default threshold of 40 shows the light rain at half its rate. Density 0 shows no weather. The client now applies every weather packet, so a storm that thickens or thins changes as it goes, and repeated packets keep the weather from ending after 6 minutes.

"A storm is brewing" shows nothing, as before.

Rain and snow land on roofs. When you go indoors and the client hides the roofs and upper floors, every colliding particle above a hidden surface is removed, including flakes already lying on the roof, so nothing falls into or hangs over the cut-away building. Particles without collision ignore roofs. While one of these effects shows the weather, the old blue lines and white squares are hidden; the server's messages, timers and thunder or wind sounds stay. If an effect file is missing, that weather falls back to the old drawing.

**Options → RixUO Graphics → Weather** picks the weather system. *RixUO Weather* shows these effects, for the weather you pick: *RixUO Biomes* (the default), the weather of the biomes painted on the map (`Data/Weather/biomes.json`, see `tools/biome-editor`); *Server weather*; or always light or heavy rain or snow, or none. Biome weather goes by the same table: its light rain and snow have a density just under `weatherHeavyAt`, the heavy ones and storms 70. *ClassicUO Weather* shows the server's weather with the old lines and flakes, which neither dim the world nor soften its shadows. In the editor, ▶ Play on an effect with a `view` emitter shows it as the weather until ■ Stop; saved edits apply while it runs.

## Falling leaves

Now and then a leaf comes loose from a tree in view, sways down and lies on the ground for about two minutes (`leaf_fall`). Some lie there already where you come to. Whoever walks by stirs them: they pop up a little, higher for whoever runs, and flutter down about where they lay. They take their colour from the leaves they come from, more or less withered.

However dense the trees, few fall: each block of 8 by 8 tiles has up to 54 leaves lying in it, and as many fall as fade away. So a longer `life` makes fewer fall, and a shorter one more. Trees whose leaves are a piece of their own in the art lose them, but not cedars, cypresses and yews, and none lie within two tiles of those; nor do any while trees show as stumps. Leaves that come down on water are gone.

A tree that is chopped shakes, and two to four leaves come loose from it, each time the axe lands in the swing as it is drawn: a gather of three chops shakes it three times. The shake goes with **Trees sway in the wind** in **Options → RixUO Graphics**, the leaves with **Falling leaves**. Trees that lose no leaves by themselves, as cedars, and those bare in winter only shake.

## Footsteps

Whoever walks or runs in the rain splashes a little up, where and when a foot comes down in the art: a splash with a ring on hard ground and in water (`weather_step`), a few low drops on soft ground (`weather_step_soft`). Which material is hard and which soft is its `ground` in `Data/Materials/materials.json`. On stone also after the rain, while water stands on it. Feet on the far side of someone splash behind them. **Options → RixUO Graphics → Footprints in snow, splashes in rain** turns it off. The prints in snow are not particles: a shader presses them into it.

## Blows that hit

When a blow hits someone, `hits.json` says what flies off them:

```json
{
  "default": { "effect": "combat_blood" },
  "hits": [
    { "name": "earth and ore elementals", "bodies": [14, 107], "effect": "combat_stone", "color": "own" },
    { "name": "daemons", "bodies": [9, 10], "effect": "combat_blood", "color": "#5c0c12" }
  ]
}
```

- **`bodies`** are the creature's body numbers. A body that is in no list goes by the one `Body.def` draws in its place, and then by `default`. An entry without an `effect` shows nothing.
- **`color`** goes to the emitters that have a `tint`. `"own"` takes colours from the creature as it is drawn, with its hue: a valorite elemental loses valorite chips. Without a `color` the effect keeps its own.
- **The blow** drives the particles along: 2 tiles per second, times `velocity.inherit`.
- **The damage** says how many there are: one of the first emitter for every 2 points, at least 1 and at most 60, and of the other emitters in proportion to their `burst`. Where the server does not send the damage it goes by the health lost, taking others to have 100. Where neither is known the effect has its own `burst`.

What dies and gives off `combat_blood` leaves a pool of it, in the same colour and larger for larger creatures, for two minutes. Whoever goes through it leaves six bloody prints: two in full, then each a little fainter. Neither are particles: a shader draws them, only on ground at the height of the body, so a pool stops at the edge of a cliff or a dock and does not lie on water. They need dynamic lighting. **Options → RixUO Graphics → Physical Combat FX** turns them off with the blows.

The server does not say who hit whom with what. The client takes it for a hit when someone within reach has just swung, or an arrow or bolt is on its way, and then the victim flinches, loses health or takes damage. What an arrow does shows as it arrives. Spells and poison show nothing here. The `-particlestats` command says how many blows it saw, how many of them hit and how many it showed. Saved changes load while you play; the particle editor edits the effects, but `hits.json` only by hand.

## Bindings

Each binding matches a server effect and names the particle effects to play:

- **Matching.** `particle` is the 0xC7 particle number, for example 9502 for fireball. `graphic`, for example `"0x36D4"`, is used when the server sends no particle number (packets 0x70 and 0xC0). `type` is `moving`, `fixed`, `drag`, `lightning` or `any`.
- **Effects.** `attach` follows the sprite while it exists. `impact` plays where a moving effect lands. On a `fixed` effect (a spell on a character or a tile) the attach effect sits at the feet of what it plays on, and when the server's sprite ends it runs out its own `duration` where it is, so a spell whose sprite lasts one frame still plays in full.
- **Sound.** Many spells share a graphic (Heal, Greater Heal, Paralyze and the utility spells all use 0x376A). `sound`, for example `"0x1F2"`, makes a binding match only when that sound plays within 2 tiles of the effect, and it wins over a binding without one. The effect waits up to 150 ms for its sound.
- **Placement.** `height` is how far above the ground under the sprite the attached effect sits. `impactHeight` is the height above the target tile where the impact plays. When something flies at a creature, 6 (the default) is the spot on its body where it hits, whatever its size, and other values are in proportion: 0 is still the ground. `offset` is `[x, y]` in screen pixels and nudges the anchor.
- **`hideSprite`** draws only the particles, without the original art (the editor's **hide sprite** column). Use it to replace a spell's sprite outright; the shipped `cure` binding does. While an effect waits for the sound that picks its binding, its sprite is already hidden if any binding it could become hides it, so it does not flash for a frame.
- **Buffs.** `buff` names a buff icon instead of a server effect, for example `"Bless"` (any case) or its number. The `attach` effect then stays on your character while that buff is in your buff bar and follows you as you walk. When the buff ends the effect stops and what is in the air fades out. `height` and `offset` place it relative to your feet; `particle`, `graphic`, `type`, `impact` and `hideSprite` are not used. The names are the client's buff icon names (`BuffIconType` in `Game/Data/BuffTable.cs`), and the editor suggests them. Servers send buffs (packet 0xDF) only for your own character, so other players never show buff effects.

Servers that send no buffs at all still get **Bless** and **Curse** on your character: the client works them out from your stats. Bless and Curse change strength, dexterity and intelligence together, with a spell effect on you when cast and none when they wear off. The server keeps one magic bonus per stat that each spell adds to, so a Curse on a blessed character cancels the Bless (no aura at all), and a second Curse then curses; a Bless cancels a Curse the same way. All three going down without an effect is a Bless ending, and all three coming back up without one is a Curse ending. Changes to only some stats (potions, items) are ignored. You may log in already blessed; that Bless is not known until you cast the next one. Once the server sends any real buff, only real buffs count.

The single-stat spells are worked out the same way: Strength, Agility or Cunning when only that stat rises with a spell effect on you, and Weaken, Clumsy or Feeblemind when only it drops. While Bless or Curse is up they are not shown, since they share the stat bonus.

**Poison** and **Paralyze** buff bindings show on any character, yours or not, from the server's poisoned and frozen flags.

- **Sound alone.** A binding with `sound` and no `particle` or `graphic` plays its `impact` where that sound plays, for spells with no effect of their own (Recall, Gate Travel, Earthquake). `caster` is `any`, `self` (you are within a tile of the sound and nobody is nearer) or `others`. `area`, `{ "base": 1, "perMagery": 15 }`, needs `caster` `self` and sizes the effect's `area` and `edge` emitters to `base + floor(Magery / perMagery)` tiles each way, from your own Magery.
- **Items.** `items`, a list of graphics like `["0x398C", "0x3996"]`, keeps the `attach` effect on every object in view with one of them, for as long as it is there: ground items (fields, moongates, house addons), map statics (a town smithy's forge) and custom house pieces alike. The shipped `small forge` binding puts `forge_small`, smoke and popping embers, on every small forge (0xFB1). Large forges are three or four pieces, one binding each: the middle pieces get `forge_large` (the long coal bed and the forge's light), the end pieces `forge_large_end` (smoke and embers, no light), and each binding's `offset` puts the effect over that piece's own coals, measured from its art. The pieces: west 0x199A/0x1996/0x1992, east 0x197A/0x197E/0x1982, and the four-tile east and south addons, which add 0x1986/0x198A and 0x19A2/0x199E. Lit wall torches, torches, candles, sconces and candelabras (table and standing) get `flame_torch`, `flame_candle`, `flame_candelabra` or `flame_candelabra_standing`: a soft halo at the flame and a `flame` light: it is steady in the middle, dances at its rim and its shadows are soft; each binding's `height` lifts the effect to its flame, measured from the art. Only the lit graphics are bound, so unlit ones stay dark. Lanterns and paper lanterns get `flame_lamp`, a light only (their flame is behind glass or paper), also a `flame` one, and lamp posts `flame_lamp_post`, a wide golden orange `flame` light only; braziers get `fire_brazier` and campfires and fire pits `fire_camp`, both in the small forge's style with a `flame` light. Lit fireplaces (sandstone, gray brick, stone) and the Hearth of Home Fire get `fire_hearth_east` or `fire_hearth_south` by the way they open: coals, sparks and the odd ember popping out into the room, and no smoke, since it goes up the chimney. Only the piece with the fire is bound, not its side piece. Ovens (stone 0x092B/0x0930, sandstone 0x0461/0x046F) get `oven_east` or `oven_south` on the chimney piece, whose `offset` puts it on the fire grate: glowing coals and tiny sparks that stay behind the grate. The flicker on all of these is kept slow and shallow so lights do not pulse at night. When an effect bound to an object has a light, that light replaces the client's classic light for the object: the classic one is not drawn, and the effect's light is sized and tuned to match it (candles and lanterns about 2.5 tiles, candelabras 3.5, wall torches 5.6, lamp posts and standing candelabras 4.6, fireplaces a bit smaller). Effects with no light, like `forge_large_end`, leave the classic light alone. Chimneys smoke: a second item binding on the same graphics, marked `chimney`, puts `chimney_smoke` on the opening of the chimney of fireplaces, hearths and ovens. It runs only while the chimney top shows, not when a floor above cuts it off, and a roof over the item does not hide it. An item can have one chimney binding besides its usual one. The chimneys on the roofs of buildings (brick 0x08D2/0x08D5, stone 0x08D8/0x08DD, the pieces with the opening) get `chimney_smoke_roof`, a fuller smoke, whether or not a fire burns below. Where chimney pieces stand on top of each other, or on a fireplace or oven, only the topmost smokes. Fountains get `fountain_spout` on the piece with the nozzle, a thin jet that falls back into the bowl, over the few drops the art has. Held lights: an item binding marked `held` is for the item while a character holds it, not on the ground. Its effect follows the character every frame, smoothly as they walk, at their feet raised by `height` and nudged by `offset`, and only while the item is lit (a light in tiledata). The ground bindings on the same graphics still cover the item when it is put down. The shipped `held lantern` binding gives a lantern in hand `flame_lantern_held`: a golden yellow `flame` light, in place of the classic one. Like the client's own lights, an item's effect is hidden, with its light, while something solid over the item is drawn (the client tests the tile diagonally in front of the item, 5 or more above it): from outside, a torch under an upper floor or roof neither shows its flame nor lights the floor above, the windows or the walls. Indoors, with that cover cut away, it shows. Windows, shutters and windowed walls are light sources in tiledata, and the classic client lights every one at night. Here a window glows in proportion to the light reaching it from lights inside on its floor (with a floor or roof over them): a candle, a torch, a carried lantern or an item effect's light. Each light counts by its own size and brightness, fading to nothing at 1.5 times its radius, and the sum sets the glow, up to a cap below the classic full glow (the `windows` section of `Data/Lighting/shape-lighting.json` tunes all three, live); an effect's light counts with its fades and flicker. Lights outside, such as lamp posts, do not light windows. That includes a light hidden under the floor above, so a lit room glows through its windows. A window with something solid right in front of it on its floor, like a fireplace's chimney, does not glow, since its glow would light that up. Indoors, effects follow the client's floor cut: nothing at or above a hidden floor or roof is drawn or lit, so a forge upstairs shows nothing while you are downstairs and smoke stops at the ceiling (weather excepted). `height` and `offset` place an effect on the item: `offset` is in screen pixels from the centre of the item's tile at ground level.

## Archery

Arrows (moving 0x0F42, from bows) and crossbow bolts (moving 0x1BFE) get `arrow_trail`: a thin white streak in the air behind them that fades in about an eighth of a second. `life` sets how long it hangs, and with it how long the streak is; the first colour's alpha how strong it is.

## Shipped spells

Magery only. Every effect is layered on top of the classic sprite. Graphics and sounds are the ones RunUO sends to 2D clients.

| Spells | Binding matches | Effect |
|---|---|---|
| Heal, Greater Heal | 0x376A + 0x1F2 / 0x202 | `spell_heal`, `spell_greater_heal`: green-white, rising |
| Cure, Arch Cure | 0x373A + 0x1E0 | `spell_cure` |
| Night Sight | 0x376A + 0x1E3 | `spell_night_sight`: silver-blue, a lingering light |
| Bless, Strength, Agility, Cunning | 0x373A + 0x1EA, 0x375A + 0x1EE / 0x1E7 / 0x1EB | gold, orange, teal, blue, rising |
| Curse, Mass Curse, Weaken, Clumsy, Feeblemind | 0x374A + 0x1E1 / 0x1FB, 0x3779 + 0x1E6 / 0x1DF / 0x1E4 | red and darker twins, sinking |
| Protection, Arch Protection | 0x375A + 0x1ED / 0x1F7 | `spell_protection`: blue rings |
| Magic Reflection | 0x375A + 0x1E9 | `spell_magic_reflect`: silver-violet rings |
| Reactive Armor | 0x376A + 0x1E9 / 0x1ED | `spell_reactive_armor`: amber shards |
| Poison, Paralyze (and the Paralyze Field hit) | 0x374A + 0x205, 0x376A + 0x204 | green bubbles, ice crystals |
| Harm, Mind Blast | 0x374A + 0x1F1 or 0x0FC, 0x213 | violet |
| Mana Drain, Mana Vampire | 0x374A or 0x3789 + 0x1F8, 0x374A + 0x1F9 | deep blue spirals |
| Magic Arrow, Energy Bolt | moving 0x36E4, 0x379F | trails and impacts |
| Fireball, Meteor Swarm | moving 0x36D4, Meteor with 0x160 | `spell_fireball_*`, `spell_meteor_impact` |
| Explosion, Flame Strike | 0x36BD, 0x3709 | fire |
| Lightning, Chain Lightning | 0x4E20 | `spell_lightning_strike` |
| Recall, Gate Travel | sound 0x1FC, 0x20E | blue-white swirl |
| Teleport, Mark | 0x376A + 0x1FE, 0x3779 + 0x1FA | blue-white swirl |
| Magic Lock, Unlock, Telekinesis, Magic Trap, Remove Trap, Wall of Stone | 0x376A + 0x1FA / 0x1FF / 0x1F5 / 0x1EF / 0x1F0 / 0x1F6 | small effects on the target |
| Fire, Poison, Paralyze and Energy Field | items 0x398C/0x3996, 0x3915/0x3922, 0x3967/0x3979, 0x3946/0x3956 | `spell_*_field` while the field stands |
| Moongates | items 0xF6C, 0xDDA | `moongate`, `moongate_red` |
| Resurrection | 0x376A + 0x214 | `spell_resurrection`: a gold light column |
| Earthquake | sound 0x220 | yours: `spell_earthquake`, stone spikes on every tile of the true area, dust and a glowing edge; anyone else's: `spell_earthquake_rumble` |

Auras: `bless aura`, `curse aura`, the six single-stat auras (yours only, from your stats) and `poison aura`, `paralyze aura` (anyone).

Not covered: Dispel, Mass Dispel, Dispel Field, Reveal, Invisibility, Incognito, Polymorph, Create Food and the summons. Some pairs cannot be told apart from what a 2D client receives: pre-AOS Reactive Armor plays exactly like Heal (0x376A + 0x1F2) and shows the Heal effect, and on AOS servers turning Protection on plays the Magic Reflection sound, so it shows the Magic Reflection rings.
