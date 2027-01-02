<script setup lang="ts">
import { computed, reactive, ref } from 'vue';
import { field, numberOrRangeField } from '../lib/paths';
import { COLLISION_DEFAULTS, EMITTER_DEFAULTS as D, PARTICLE_LIGHT_DEFAULTS } from '../lib/schema';
import type { EmitterFile } from '../types';
import CurveEditor from './CurveEditor.vue';
import GradientEditor from './GradientEditor.vue';
import LifetimeStrip from './LifetimeStrip.vue';
import NumField from './NumField.vue';
import RangeField from './RangeField.vue';
import Row from './Row.vue';
import TexturePicker from './TexturePicker.vue';

const props = defineProps<{
  emitter: EmitterFile;
  index: number;
  count: number;
  /** Issues for this emitter keyed by the path after "emitters[i]." ('' for the emitter itself). */
  issues: Record<string, string>;
  /** Names of the other emitters in this effect (for onHit). */
  siblings: string[];
  /** Name of the emitter whose onHit spawns this one, if any. */
  spawnedBy?: string;
  /** Hidden in the game by the 👁 toggle (editor only). */
  hidden?: boolean;
}>();

const emit = defineEmits<{ move: [dir: number]; duplicate: []; remove: []; visibility: [solo: boolean] }>();

const collapsed = ref(false);
const e = () => props.emitter;
const f = <T = any,>(path: string) => field<T>(e, path);

const m = reactive({
  name: f<string>('name'),
  texture: f<string>('texture'),
  frames: f<number>('frames'),
  frameMode: f<string>('frameMode'),
  fps: f<number>('fps'),
  blend: f<string>('blend'),
  fade: f<string>('fade'),
  brightness: f<number>('brightness'),
  depthBias: f<number>('depthBias'),
  delay: f<number>('delay'),
  duration: f<number>('duration'),
  rate: f<number>('rate'),
  ratePerTile: f<number>('ratePerTile'),
  burst: f<number[]>('burst'),
  burstEvery: numberOrRangeField(e, 'burstEvery'),
  life: f<number[]>('life'),
  shape: f<string>('spawn.shape'),
  spawnRadius: f<number[]>('spawn.radius'),
  spawnZ: f<number[]>('spawn.z'),
  spawnAcross: f<number>('spawn.across'),
  spawnBehind: f<number>('spawn.behind'),
  speed: f<number[]>('velocity.speed'),
  angle: f<number[]>('velocity.angle'),
  up: f<number[]>('velocity.up'),
  inherit: f<number>('velocity.inherit'),
  radial: f<boolean>('velocity.radial'),
  orbit: f<number[]>('velocity.orbit'),
  gravity: f<number>('gravity'),
  drag: f<number>('drag'),
  turbulence: f<number>('turbulence'),
  flutter: f<number>('flutter'),
  size: f<number[]>('size'),
  sizeOverLife: f<number[][]>('sizeOverLife'),
  riseOverLife: f<number[][]>('riseOverLife'),
  rotation: f<number[]>('rotation'),
  along: f<boolean>('along'),
  tint: f<string>('tint'),
  spin: f<number[]>('spin'),
  color: f<any[]>('color'),
  colorSteps: f<number>('colorSteps'),
  alphaOverLife: f<number[][]>('alphaOverLife'),
  collision: f<any>('collision'),
  bounce: f<number>('collision.bounce'),
  friction: f<number>('collision.friction'),
  onGround: f<string>('collision.onGround'),
  restSpeed: f<number>('collision.restSpeed'),
  stirs: f<number>('collision.stirs'),
  walls: f<boolean>('collision.walls'),
  collisionEnabled: f<boolean>('collision.enabled'),
  light: f<any>('light'),
  lightChance: f<number>('light.chance'),
  lightRadius: f<number>('light.radius'),
  lightIntensity: f<number>('light.intensity'),
  lightColor: f<string>('light.color'),
  onHit: f<any>('onHit'),
  onHitEmitter: f<string>('onHit.emitter'),
  onHitChance: f<number>('onHit.chance')
});

const SHAPES = ['point', 'view', 'area', 'edge', 'tiles'];
const shape = computed(() => {
  const s = (m.shape ?? '').trim().toLowerCase();

  return SHAPES.includes(s) ? s : 'point';
});
const isView = computed(() => shape.value === 'view');

function chooseOnHit(name: string): void {
  if (!name) {
    m.onHit = undefined;
  } else {
    m.onHitEmitter = name;
  }
}

const title = computed(() => props.emitter?.name || `emitter${props.index}`);
const issueCount = computed(() => Object.keys(props.issues).length);

function toggleCollision(on: boolean): void {
  m.collision = on ? { bounce: COLLISION_DEFAULTS.bounce, friction: COLLISION_DEFAULTS.friction } : undefined;
}

function toggleLight(on: boolean): void {
  m.light = on ? { chance: PARTICLE_LIGHT_DEFAULTS.chance, radius: PARTICLE_LIGHT_DEFAULTS.radius, intensity: PARTICLE_LIGHT_DEFAULTS.intensity } : undefined;
}

/** A select bound to a field: choosing the default removes the key. */
function choose(key: 'frameMode' | 'blend' | 'fade' | 'onGround' | 'shape', value: string, def: string): void {
  (m as unknown as Record<string, unknown>)[key] = value === def ? undefined : value;
}

const issue = (key: string) => props.issues[key];
</script>

<template>
  <section class="card emitter" :class="{ 'is-hidden': hidden }">
    <header class="card-head">
      <button class="icon" :title="collapsed ? 'expand' : 'collapse'" @click="collapsed = !collapsed">{{ collapsed ? '▸' : '▾' }}</button>
      <button
        class="icon eye"
        :class="{ off: hidden }"
        :aria-pressed="!hidden"
        :title="(hidden ? 'Hidden in the game: click to show it' : 'Shown in the game: click to hide it') + '. Alt+click shows only this emitter. Not saved to the file.'"
        @click="emit('visibility', $event.altKey)"
      >
        👁
      </button>
      <input v-model.lazy.trim="m.name" class="name" :placeholder="`emitter${index}`" spellcheck="false" title="Emitter name. Live reload keeps running particles of emitters whose name is unchanged." />
      <span v-if="issueCount" class="badge warn" :title="Object.values(issues).join('\n')">{{ issueCount }} ⚠</span>
      <span class="spacer" />
      <button class="icon" title="move up" :disabled="index === 0" @click="emit('move', -1)">↑</button>
      <button class="icon" title="move down" :disabled="index === count - 1" @click="emit('move', 1)">↓</button>
      <button class="icon" title="duplicate" @click="emit('duplicate')">⧉</button>
      <button class="icon danger" title="remove emitter" @click="emit('remove')">✕</button>
    </header>
    <div v-if="issue('')" class="issue">{{ issue('') }}</div>
    <LifetimeStrip v-if="!collapsed" :emitter="emitter" />
    <div v-else class="dim small collapsed-summary" @click="collapsed = false">{{ title }} · {{ m.texture || 'px2' }} · {{ m.blend || 'additive' }}</div>

    <div v-if="!collapsed" class="groups">
      <fieldset>
        <legend>Look</legend>
        <Row label="texture" :issue="issue('texture')">
          <TexturePicker v-model="m.texture" :frames="m.frames ?? 1" />
        </Row>
        <Row label="frames" help="Animation frames laid out left to right in the texture." :issue="issue('frames')">
          <NumField v-model="m.frames" :placeholder="D.frames" integer :min="1" :max="256" />
          <select v-if="(m.frames ?? 1) > 1" :value="m.frameMode ?? 'life'" @change="choose('frameMode', ($event.target as HTMLSelectElement).value, 'life')">
            <option value="life">spread over life</option>
            <option value="fps">fixed fps</option>
            <option value="random">random frame</option>
          </select>
          <template v-if="(m.frames ?? 1) > 1 && m.frameMode === 'fps'">
            <NumField v-model="m.fps" :placeholder="D.fps" :min="0" width="4em" />
            <span class="unit">fps</span>
          </template>
        </Row>
        <Row label="blend" help="Additive brightens what is behind (fire, magic). Alpha covers it (smoke, dust)." :issue="issue('blend')">
          <select :value="m.blend ?? 'additive'" @change="choose('blend', ($event.target as HTMLSelectElement).value, 'additive')">
            <option value="additive">additive</option>
            <option value="alpha">alpha</option>
          </select>
        </Row>
        <Row label="fade" help="How transparency is drawn. Dither keeps the pixel-art look." :issue="issue('fade')">
          <select :value="m.fade ?? 'smooth'" @change="choose('fade', ($event.target as HTMLSelectElement).value, 'smooth')">
            <option value="smooth">smooth</option>
            <option value="dither">dither</option>
          </select>
        </Row>
        <Row label="brightness" help="Colour multiplier; above 1 makes additive particles glow hotter." :issue="issue('brightness')">
          <NumField v-model="m.brightness" :placeholder="D.brightness" :min="0" />
        </Row>
        <Row label="depth bias" help="Added to the draw depth. Positive draws in front of more of the world; negative tucks behind." :issue="issue('depthBias')">
          <NumField v-model="m.depthBias" :placeholder="D.depthBias" :step="0.05" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>Emission</legend>
        <div v-if="spawnedBy" class="dim small note">
          Spawned where <b>{{ spawnedBy }}</b> particles hit the ground: <b>burst</b> is particles per hit, and rate, per tile, delay and duration are not used.
        </div>
        <div v-else-if="isView" class="dim small note">
          Spawn shape is <b>view</b>: rate and burst are per 1280×720 pixels of visible world and scale with the window and zoom.
        </div>
        <Row label="burst" help="Particles emitted once when the emitter starts." :issue="issue('burst')">
          <RangeField v-model="m.burst" :placeholder="D.burst" integer :min="0" />
        </Row>
        <Row label="burst every" help="Repeat the burst every this many seconds while the emitter runs, for pulses and ripples. Each burst spawns where the effect is at that moment. Give a max for a random wait between min and max before each repeat, so copies (every torch) don't pulse together. 0 bursts once." unit="s" :issue="issue('burstEvery')">
          <RangeField v-model="m.burstEvery" :placeholder="D.burstEvery" :min="0" :step="0.1" />
        </Row>
        <Row label="rate" help="Particles per second while the emitter runs." unit="/s" :issue="issue('rate')">
          <NumField v-model="m.rate" :placeholder="D.rate" :min="0" :step="1" />
        </Row>
        <Row label="per tile" help="Particles per tile the effect moves. Keeps trails gap-free at any speed." unit="/tile" :issue="issue('ratePerTile')">
          <NumField v-model="m.ratePerTile" :placeholder="D.ratePerTile" :min="0" :step="1" />
        </Row>
        <Row label="delay" help="Seconds before the emitter starts." unit="s" :issue="issue('delay')">
          <NumField v-model="m.delay" :placeholder="D.delay" :min="0" :step="0.05" />
        </Row>
        <Row label="duration" help="Seconds the emitter runs. -1 uses the effect's duration." unit="s" :issue="issue('duration')">
          <NumField v-model="m.duration" :placeholder="D.duration" :step="0.05" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>Lifetime &amp; spawn</legend>
        <Row label="life" help="Seconds each particle lives." unit="s" :issue="issue('life')">
          <RangeField v-model="m.life" :placeholder="D.life" :min="0" :step="0.05" />
        </Row>
        <Row
          label="spawn shape"
          help="Point: around the effect. View: anywhere on screen at spawn z above the player, for weather (▶ Play then shows it as the weather until ■ Stop). Area: anywhere in the square a sound binding's area sets (Earthquake). Edge: along that square's border. Tiles: on the middle of each of its tiles, standing on the ground there (burst 1 puts one on every tile). Area, tiles and edge spawn rates are per tile of the square or its border, and without an area they cover the effect's own tile."
          :issue="issue('spawn.shape')"
        >
          <select :value="shape" @change="choose('shape', ($event.target as HTMLSelectElement).value, 'point')">
            <option value="point">point</option>
            <option value="view">view (weather)</option>
            <option value="area">area (square)</option>
            <option value="edge">edge (square's border)</option>
            <option value="tiles">tiles (each tile of the square)</option>
          </select>
        </Row>
        <Row v-if="!isView" label="spawn radius" :help="shape === 'point' ? 'Distance from the effect position, in tiles.' : 'Random jitter around each spawn point in the square, in tiles.'" unit="tiles" :issue="issue('spawn.radius')">
          <RangeField v-model="m.spawnRadius" :placeholder="D.spawnRadius" :min="0" :step="0.05" />
        </Row>
        <Row v-if="!isView" label="spawn across" help="Screen pixels. Above 0, particles spawn at the two tips of a line this far either side of the effect, square to the way it moves: the ends of a flying sprite drawn across its path. Orbit turns opposite ways at the two tips, like wingtip vortices." unit="px" :issue="issue('spawn.across')">
          <NumField v-model="m.spawnAcross" :placeholder="D.spawnAcross" :min="0" :step="1" />
        </Row>
        <Row v-if="!isView" label="spawn behind" help="Screen pixels. Particles spawn this far back along the way the effect moves, so a trail starts at the end of a flying sprite (an arrow's feathers) rather than over its middle." unit="px" :issue="issue('spawn.behind')">
          <NumField v-model="m.spawnBehind" :placeholder="D.spawnBehind" :min="0" :step="1" />
        </Row>
        <Row label="spawn z" :help="isView ? 'Height above the player at which particles appear, in z (1 z = 4 screen pixels).' : 'Height offset in UO z units (1 z = 4 screen pixels).'" unit="z" :issue="issue('spawn.z')">
          <RangeField v-model="m.spawnZ" :placeholder="D.spawnZ" :step="1" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>Motion</legend>
        <Row label="speed" help="Horizontal speed in tiles per second." unit="tiles/s" :issue="issue('velocity.speed')">
          <RangeField v-model="m.speed" :placeholder="D.speed" :step="0.1" />
        </Row>
        <Row label="angle" help="Screen direction in degrees: 0 right, 90 down. Ignored when radial." unit="°" :issue="issue('velocity.angle')">
          <RangeField v-model="m.angle" :placeholder="D.angle" :step="5" />
        </Row>
        <Row label="radial" help="Point horizontal velocity away from the spawn centre.">
          <input type="checkbox" :checked="!!m.radial" @change="m.radial = ($event.target as HTMLInputElement).checked || undefined" />
        </Row>
        <Row label="orbit" help="Turn around the spawn centre in degrees per second; positive is clockwise on screen. With radial speed particles spiral out, or in with a negative speed." unit="°/s" :issue="issue('velocity.orbit')">
          <RangeField v-model="m.orbit" :placeholder="D.orbit" :step="10" />
        </Row>
        <Row label="up" help="Vertical speed in z per second." unit="z/s" :issue="issue('velocity.up')">
          <RangeField v-model="m.up" :placeholder="D.up" :step="1" />
        </Row>
        <Row label="inherit" help="Fraction of the effect's own velocity particles keep (for trails)." :issue="issue('velocity.inherit')">
          <NumField v-model="m.inherit" :placeholder="D.inherit" :step="0.05" />
        </Row>
        <Row label="gravity" help="z per second squared. Positive pulls down, negative makes particles rise." unit="z/s²" :issue="issue('gravity')">
          <NumField v-model="m.gravity" :placeholder="D.gravity" :step="5" />
        </Row>
        <Row label="drag" help="Velocity damping per second." :issue="issue('drag')">
          <NumField v-model="m.drag" :placeholder="D.drag" :min="0" :step="0.1" />
        </Row>
        <Row label="turbulence" help="Random acceleration in tiles per second squared." :issue="issue('turbulence')">
          <NumField v-model="m.turbulence" :placeholder="D.turbulence" :min="0" :step="0.1" />
        </Row>
        <Row label="flutter" help="How far it swings to either side as it falls, in tiles, like a leaf. Its frames are then its turns in the air." :issue="issue('flutter')">
          <NumField v-model="m.flutter" :placeholder="D.flutter" :min="0" :max="4" :step="0.05" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>Size &amp; rotation</legend>
        <Row label="size" help="Scale of the texture (1 = its own pixels)." :issue="issue('size')">
          <RangeField v-model="m.size" :placeholder="D.size" :min="0" :step="0.1" />
        </Row>
        <Row label="size over life" help="Multiplier on size from birth (left) to death (right)." :issue="issue('sizeOverLife')">
          <CurveEditor v-model="m.sizeOverLife" :y-min="0" :y-max="1.5" />
        </Row>
        <Row label="rise over life" help="How much of the texture is out of the ground, from birth (left) to death (right), with its bottom edge kept in place: 0 is still buried, 1 is all of it. For things that push up out of the ground." :issue="issue('riseOverLife')">
          <CurveEditor v-model="m.riseOverLife" :y-min="0" :y-max="1" />
        </Row>
        <Row label="rotation" help="Starting rotation in degrees. Rotated particles are not pixel-snapped." unit="°" :issue="issue('rotation')">
          <RangeField v-model="m.rotation" :placeholder="D.rotation" :step="15" />
        </Row>
        <Row label="along" help="The rotation counts from the way the particle flies on screen as it starts." :issue="issue('along')">
          <input type="checkbox" :checked="!!m.along" @change="m.along = ($event.target as HTMLInputElement).checked || undefined" />
        </Row>
        <Row label="spin" help="Degrees per second." unit="°/s" :issue="issue('spin')">
          <RangeField v-model="m.spin" :placeholder="D.spin" :step="15" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>Colour</legend>
        <Row label="colour" help="Colour over life, with alpha (#rrggbbaa)." :issue="issue('color') ?? issue('colorSteps')">
          <GradientEditor v-model="m.color" v-model:steps="m.colorSteps" />
        </Row>
        <Row label="tint" help="Multiplies the colour. Where the game has a colour of its own, as for blows that hit (hits.json), that takes its place." :issue="issue('tint')">
          <input v-if="m.tint" type="color" :value="m.tint.slice(0, 7)" @input="m.tint = ($event.target as HTMLInputElement).value" />
          <button type="button" @click="m.tint = m.tint ? undefined : '#ffffff'">{{ m.tint ? 'none' : 'set' }}</button>
        </Row>
        <Row label="alpha over life" help="Extra opacity multiplier over life." :issue="issue('alphaOverLife')">
          <CurveEditor v-model="m.alphaOverLife" :y-min="0" :y-max="1" />
        </Row>
      </fieldset>

      <fieldset>
        <legend>
          <label><input type="checkbox" :checked="!!m.collision" @change="toggleCollision(($event.target as HTMLInputElement).checked)" /> Collision</label>
        </legend>
        <template v-if="m.collision">
          <Row label="on ground" help="Bounce then rest, die on contact, or stick where they land." :issue="issue('collision.onGround')">
            <select :value="m.onGround ?? 'bounce'" @change="choose('onGround', ($event.target as HTMLSelectElement).value, 'bounce')">
              <option value="bounce">bounce</option>
              <option value="die">die</option>
              <option value="stick">stick</option>
            </select>
          </Row>
          <Row label="bounce" help="0..1 fraction of vertical speed kept on a bounce." :issue="issue('collision.bounce')">
            <NumField v-model="m.bounce" :placeholder="COLLISION_DEFAULTS.bounce" :min="0" :max="1" :step="0.05" />
          </Row>
          <Row label="friction" help="0..1 fraction of horizontal speed lost per bounce." :issue="issue('collision.friction')">
            <NumField v-model="m.friction" :placeholder="COLLISION_DEFAULTS.friction" :min="0" :max="1" :step="0.05" />
          </Row>
          <Row label="rest speed" help="Particles slower than this stop bouncing." unit="z/s" :issue="issue('collision.restSpeed')">
            <NumField v-model="m.restSpeed" :placeholder="COLLISION_DEFAULTS.restSpeed" :min="0" :step="1" />
          </Row>
          <Row label="stirs" help="How easily whoever walks by stirs what lies on the ground: 0 is not at all, 1 a leaf." :issue="issue('collision.stirs')">
            <NumField v-model="m.stirs" :placeholder="COLLISION_DEFAULTS.stirs" :min="0" :max="4" :step="0.1" />
          </Row>
          <Row label="walls" help="Bounce off walls and other blocking statics.">
            <input type="checkbox" :checked="m.walls !== false" @change="m.walls = ($event.target as HTMLInputElement).checked ? undefined : false" />
          </Row>
          <Row label="on hit" help="Spawn another emitter of this effect where a particle touches the ground (splashes, ripples, sparks). That emitter then only spawns on hits: its burst is particles per hit." :issue="issue('onHit') ?? issue('onHit.emitter') ?? issue('onHit.chance')">
            <select :value="m.onHitEmitter ?? ''" @change="chooseOnHit(($event.target as HTMLSelectElement).value)">
              <option value="">nothing</option>
              <option v-for="s in siblings" :key="s" :value="s">{{ s }}</option>
              <option v-if="m.onHitEmitter && !siblings.includes(m.onHitEmitter)" :value="m.onHitEmitter">{{ m.onHitEmitter }} (missing)</option>
            </select>
            <template v-if="m.onHitEmitter">
              <span class="unit">chance</span>
              <NumField v-model="m.onHitChance" :placeholder="D.onHitChance" :min="0" :max="1" :step="0.05" width="4em" />
            </template>
          </Row>
          <Row v-if="m.collisionEnabled === false" label="enabled">
            <span class="warn small">"enabled": false turns collision off. <button class="link" @click="m.collisionEnabled = undefined">turn on</button></span>
          </Row>
        </template>
        <div v-else class="dim small">Particles fly through the ground and walls.</div>
      </fieldset>

      <fieldset>
        <legend>
          <label><input type="checkbox" :checked="!!m.light" @change="toggleLight(($event.target as HTMLInputElement).checked)" /> Particle lights</label>
        </legend>
        <template v-if="m.light">
          <Row label="chance" help="0..1 fraction of particles that carry a light. Keep it low: lights cost more than particles." :issue="issue('light.chance')">
            <NumField v-model="m.lightChance" :placeholder="PARTICLE_LIGHT_DEFAULTS.chance" :min="0" :max="1" :step="0.05" />
          </Row>
          <Row label="radius" unit="tiles" :issue="issue('light.radius')">
            <NumField v-model="m.lightRadius" :placeholder="PARTICLE_LIGHT_DEFAULTS.radius" :min="0.05" :step="0.1" />
          </Row>
          <Row label="intensity" :issue="issue('light.intensity')">
            <NumField v-model="m.lightIntensity" :placeholder="PARTICLE_LIGHT_DEFAULTS.intensity" :min="0" :step="0.1" />
          </Row>
          <Row label="colour" help="Leave empty to use the particle's current colour." :issue="issue('light.color')">
            <input v-if="m.lightColor" type="color" :value="m.lightColor.slice(0, 7)" @input="m.lightColor = ($event.target as HTMLInputElement).value" />
            <input class="hex" :value="m.lightColor ?? ''" placeholder="particle colour" spellcheck="false" @change="m.lightColor = ($event.target as HTMLInputElement).value.trim() || undefined" />
          </Row>
        </template>
        <div v-else class="dim small">Off. A few glowing particles can light the ground around them.</div>
      </fieldset>
    </div>
  </section>
</template>

<style scoped>
.note {
  margin: 0 0 6px;
}
</style>
