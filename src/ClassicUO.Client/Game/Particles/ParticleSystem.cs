// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Renderer.Particles;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Game.Particles
{
    /// <summary>Someone on the move: where (tiles, z), and how fast (tiles per second).</summary>
    internal readonly record struct Walker(Vector2 At, float Z, Vector2 Speed);

    /// <summary>The definitions a <see cref="ParticleSystem"/> runs from. Implemented by <see cref="ParticleLibrary"/>.</summary>
    internal interface IParticleLibrary
    {
        /// <summary>Changes whenever definitions are reloaded.</summary>
        int Version { get; }
        ParticleConfig Config { get; }

        /// <summary>Emitter definitions indexed by slot; live particles keep their slot across reloads.</summary>
        EmitterDefinition[] Slots { get; }

        /// <summary>Atlas region of the built-in light texture.</summary>
        AtlasRegion LightRegion { get; }

        EffectDefinition GetEffect(string id);
        /// <summary>Every binding, for matching server effects (see <see cref="BindingMatcher"/>).</summary>
        IReadOnlyList<BindingDefinition> Bindings { get; }

        /// <summary>Bindings that show an effect on the player while a buff is up.</summary>
        IReadOnlyList<BindingDefinition> BuffBindings { get; }

        /// <summary>Bindings fired by a sound alone.</summary>
        IReadOnlyList<BindingDefinition> SoundBindings { get; }

        /// <summary>Bindings that keep an effect on ground items.</summary>
        IReadOnlyList<BindingDefinition> ItemBindings { get; }

        /// <summary>What each body gives off when it is struck.</summary>
        HitTable Hits => HitTable.None;
    }

    /// <summary>Safe reference to a running effect; stays harmless after the effect ends and is reused.</summary>
    internal readonly struct ParticleHandle
    {
        internal readonly ParticleEffectInstance Instance;
        internal readonly int Generation;

        internal ParticleHandle(ParticleEffectInstance instance)
        {
            Instance = instance;
            Generation = instance.Generation;
        }

        public bool IsValid => Instance != null && Instance.InUse && Instance.Generation == Generation;
    }

    internal sealed class ParticleEffectInstance
    {
        internal int Generation;
        internal bool InUse;
        internal string EffectId;
        internal EffectDefinition Def;
        internal int DefVersion;
        internal Vector3 Position, PrevPosition, Velocity;

        /// <summary>What drives it without moving it, in tiles and z per second: the blow it comes from. Adds to what particles inherit.</summary>
        internal Vector3 Push;

        /// <summary>Colours for the emitters with a "tint" to take one of for each particle, in place of it; null for none.</summary>
        internal Color[] Tints;

        /// <summary>So many particles the first emitter bursts into, and the others in proportion; 0 for as many as they have of themselves.</summary>
        internal int Count;

        /// <summary>The depth all of it is drawn at; not a number for most, whose particles go by their places.</summary>
        internal float Depth = float.NaN;
        internal bool Attached, Stopped;
        internal float Time, StopTime;
        internal float LightIntensity;
        internal float Seed;

        /// <summary>Multiplies every emitter's rate and burst (not per-hit spawns); 1 is as authored.</summary>
        internal float Intensity = 1f;

        /// <summary>For "view" emitters: which share of the particles that would fall on a place do (0..1); null for all.</summary>
        internal Func<float, float, float> Where;

        /// <summary>Half-size in tiles of the square "area" and "edge" emitters cover (0 is one tile).</summary>
        internal float Area;

        /// <summary>Height of what covers the effect (see <see cref="ParticleSystem.SetCover"/>); float.MaxValue for nothing.</summary>
        internal float CoverZ = float.MaxValue;

        /// <summary>Height of the object the effect belongs to; float.MaxValue for none.</summary>
        internal float ObjectZ = float.MaxValue;

        internal float[] Accum = new float[4];
        internal float[] DistAccum = new float[4];
        internal bool[] BurstDone = new bool[4];
        internal float[] NextBurst = new float[4];

        internal void EnsureEmitterState(int count)
        {
            if (Accum.Length < count)
            {
                Array.Resize(ref Accum, count);
                Array.Resize(ref DistAccum, count);
                Array.Resize(ref BurstDone, count);
                Array.Resize(ref NextBurst, count);
            }
        }

        internal void Reset()
        {
            Array.Clear(Accum);
            Array.Clear(DistAccum);
            Array.Clear(BurstDone);
            Array.Clear(NextBurst);
            Def = null;
            EffectId = null;
            Attached = Stopped = false;
            Time = StopTime = 0f;
            LightIntensity = 0f;
            Velocity = Push = Vector3.Zero;
            Tints = null;
            Count = 0;
            Depth = float.NaN;
            Intensity = 1f;
            Where = null;
            Area = 0f;
            CoverZ = float.MaxValue;
            ObjectZ = float.MaxValue;
        }
    }

    /// <summary>
    /// Simulates particles in world space (tiles and z) and turns them into GPU instances.
    /// Runs on the game thread; all storage is pooled so steady-state frames allocate nothing.
    /// </summary>
    internal sealed class ParticleSystem
    {
        /// <summary>Screen pixels per tile of light radius.</summary>
        public const float TILE_PIXELS = 44f;

        private const float INV_SQRT2 = 0.70710678f;
        private const float MAX_DT = 0.1f;

        private readonly IParticleLibrary _library;
        private readonly IParticleTerrain _terrain;
        private readonly List<ParticleEffectInstance> _active = new List<ParticleEffectInstance>();
        private readonly Stack<ParticleEffectInstance> _free = new Stack<ParticleEffectInstance>();
        private ParticlePool _pool;
        private ParticleInstance[] _additive = Array.Empty<ParticleInstance>();
        private ParticleInstance[] _alpha = Array.Empty<ParticleInstance>();

        // Solid sprites standing on the ground, and how far down the screen each stands.
        private ParticleInstance[] _standing = new ParticleInstance[64];
        private float[] _standingRow = new float[64];
        private ParticleInstance[] _lights = Array.Empty<ParticleInstance>();
        private LightPoint[] _lightPoints = Array.Empty<LightPoint>();
        private int _lightPointCount;

        /// <summary>Where the lights of the last <see cref="BuildLights"/> are, in world terms (for shape lighting).</summary>
        public ReadOnlySpan<LightPoint> LightPoints => new ReadOnlySpan<LightPoint>(_lightPoints, 0, _lightPointCount);

        /// <summary>The light instances of the last <see cref="BuildLights"/>, one per <see cref="LightPoints"/> entry.</summary>
        public ReadOnlySpan<ParticleInstance> LastLights => new ReadOnlySpan<ParticleInstance>(_lights, 0, _lightPointCount);

        /// <summary>
        /// Whether world (x, y, z) is indoors (a floor or roof above it): an effect's light there
        /// also casts its interior pool. Null: nowhere is.
        /// </summary>
        public Func<float, float, float, bool> Indoors { get; set; }

        /// <summary>The height of the land over a light in a cellar (x, y, z), float.MaxValue where there is none that is drawn: it lights nothing over that.</summary>
        public Func<float, float, float, float> LandOver { get; set; }
        private uint _rng = 0x9E3779B9u;

        // Ground hits that spawn a sub-emitter, collected during the particle loop and spawned after it.
        private Hit[] _hits = new Hit[256];
        private int _hitCount;

        // Visible world in absolute screen pixels (see SetView); "view" emitters spawn across it.
        private Rectangle _view;
        private float _viewScale;

        // Emitters and effect lights the particle editor hides (its 👁 toggles). Keys are
        // "effect/emitter" and effect ids; _hiddenSlots maps them onto emitter slots and is
        // rebuilt when the definitions reload. Hidden particles still simulate, so showing an
        // emitter again brings back the ones in flight.
        private readonly HashSet<string> _hiddenEmitters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _hiddenLights = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool[] _hiddenSlots;
        private int _hiddenVersion = -1;

        /// <summary>Area that "view" emitter rates are authored for.</summary>
        public const float VIEW_REFERENCE_AREA = 1280f * 720f;

        private struct Hit
        {
            public EmitterDefinition Def;
            public Vector3 Position;
            public float Cover;
            public Color Tint;
        }

        public ParticleSystem(IParticleLibrary library, IParticleTerrain terrain)
        {
            _library = library;
            _terrain = terrain;
        }

        /// <summary>
        /// Hides emitters ("effectId/emitterName") and effect lights (effect ids) from drawing,
        /// for the particle editor. Replaces what was hidden before; null or empty shows all.
        /// </summary>
        public void SetHidden(IEnumerable<string> emitters, IEnumerable<string> lights)
        {
            _hiddenEmitters.Clear();
            _hiddenLights.Clear();

            if (emitters != null)
            {
                foreach (string key in emitters)
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        _hiddenEmitters.Add(key.Trim());
                    }
                }
            }

            if (lights != null)
            {
                foreach (string id in lights)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        _hiddenLights.Add(id.Trim());
                    }
                }
            }

            _hiddenVersion = -1;
        }

        public int HiddenEmitterCount => _hiddenEmitters.Count;
        public int HiddenLightCount => _hiddenLights.Count;

        /// <summary>True if the editor hides this emitter of this effect.</summary>
        public bool IsHidden(string effectId, string emitterName)
        {
            return _hiddenEmitters.Count != 0 && _hiddenEmitters.Contains($"{effectId}/{emitterName}");
        }

        /// <summary>Per-slot hidden flags, or null when nothing is hidden.</summary>
        private bool[] HiddenSlots()
        {
            if (_hiddenEmitters.Count == 0)
            {
                return null;
            }

            EmitterDefinition[] slots = _library.Slots;

            if (_hiddenVersion == _library.Version && _hiddenSlots != null && _hiddenSlots.Length == slots.Length)
            {
                return _hiddenSlots;
            }

            _hiddenSlots = new bool[slots.Length];
            _hiddenVersion = _library.Version;

            foreach (string key in _hiddenEmitters)
            {
                int cut = key.IndexOf('/');
                EffectDefinition fx = cut > 0 ? _library.GetEffect(key.Substring(0, cut)) : null;

                if (fx == null)
                {
                    continue;
                }

                string name = key.Substring(cut + 1).Trim();

                foreach (EmitterDefinition e in fx.Emitters)
                {
                    if (e.Slot >= 0 && e.Slot < _hiddenSlots.Length && string.Equals(e.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        _hiddenSlots[e.Slot] = true;
                    }
                }
            }

            return _hiddenSlots;
        }

        public int ParticleCount => _pool?.Count ?? 0;
        public int EffectCount => _active.Count;

        /// <summary>Particles that could not spawn because the pool was full, since start.</summary>
        public long Dropped { get; private set; }

        internal ParticlePool Pool => _pool;

        private bool Enabled => _library.Config.Enabled;

        /// <summary>
        /// Kinds of effects turned off in the options. Nothing in the game starts one, so what they stand
        /// in for (a spell's sprite, a torch's light) shows as without particles; the particle editor still can.
        /// What runs of a kind just turned off is gone at once.
        /// </summary>
        public EffectKind Off
        {
            get => _off;
            set
            {
                EffectKind more = value & ~_off;
                _off = value;

                if (more != EffectKind.None)
                {
                    Drop(more);
                }
            }
        }

        private EffectKind _off;

        /// <summary>False with ClassicUO lighting: effects give no light, and things keep the client's own.</summary>
        public bool GivesLight { get; set; } = true;

        private bool IsOn(string effectId) => Off == EffectKind.None || (EffectKinds.Of(effectId) & Off) == 0;

        /// <summary>Whether the binding's effect is one the options leave on.</summary>
        private bool IsOn(BindingDefinition binding) => IsOn(binding.Attach ?? binding.Impact);

        // --------------------------------------------------------------------------------
        // Effect API
        // --------------------------------------------------------------------------------

        /// <summary>Plays an effect at a fixed position; it ends on its own.</summary>
        public ParticleHandle Play(string effectId, Vector3 position)
        {
            return Start(effectId, position, attached: false);
        }

        /// <summary>Plays an effect at a fixed position, all of it drawn at one <paramref name="depth"/> (as <see cref="Depth"/>).</summary>
        public void PlayAt(string effectId, Vector3 position, float depth)
        {
            ParticleHandle h = Start(effectId, position, attached: false);

            if (h.Instance != null)
            {
                h.Instance.Depth = depth;
            }
        }

        /// <summary>
        /// Plays an effect once, driven along by a blow, and in these colours if there are any. <paramref name="count"/>: so many
        /// particles of its first emitter, and of the others in proportion; 0 for as many as it has of itself.
        /// </summary>
        public void Strike(string effectId, Vector3 position, Vector3 push, Color[] tints, int count = 0)
        {
            ParticleHandle h = Start(effectId, position, attached: false);

            if (h.IsValid)
            {
                h.Instance.Push = push;
                h.Instance.Tints = tints;
                h.Instance.Count = count;
            }
        }

        /// <summary>What each body gives off when it is struck.</summary>
        public HitTable Hits => _library.Hits;

        /// <summary>The colour of an effect's first emitter.</summary>
        public Color TintOf(string effectId) => (_library.GetEffect(effectId)?.Emitters is { Length: > 0 } emitters ? emitters[0].Tint : null) ?? Color.White;

        /// <summary>Starts an effect that follows <see cref="Move"/> until <see cref="Stop"/> is called.</summary>
        public ParticleHandle Attach(string effectId, Vector3 position)
        {
            return Start(effectId, position, attached: true);
        }

        public void Move(in ParticleHandle handle, Vector3 position)
        {
            if (handle.IsValid)
            {
                handle.Instance.Position = position;
            }
        }

        /// <summary>Stops emitting; particles already alive finish their lives and the light fades out.</summary>
        /// <summary>Scales how many particles a running effect emits (rate and burst); 1 is as authored.</summary>
        /// <summary>Sets the square "area" and "edge" emitters cover: tiles from the centre to the edge.</summary>
        public void SetArea(in ParticleHandle handle, float tiles)
        {
            if (handle.IsValid)
            {
                handle.Instance.Area = MathF.Max(0f, tiles);
            }
        }

        /// <summary>
        /// Sets the height of what covers an item's effect: the lowest solid thing over it, as the client
        /// tests for an object's own light (a floor above, a roof), or float.MaxValue for nothing. While
        /// that cover is drawn (below <see cref="CutZ"/>) the effect and the particles it spawns are not
        /// drawn or lit, as the cover hides the object; indoors, with the cover cut away, they show.
        /// <paramref name="objectZ"/> is the item's own height: a flame shows, and lights, whenever its torch
        /// is drawn, also when the cut falls between the two. float.MaxValue for no item.
        /// </summary>
        public void SetCover(in ParticleHandle handle, float coverZ, float objectZ = float.MaxValue)
        {
            if (handle.IsValid)
            {
                handle.Instance.CoverZ = coverZ;
                handle.Instance.ObjectZ = objectZ;
            }
        }

        /// <summary>
        /// Whether the effect gives off a light that is drawn: it is running, its definition has a
        /// light and that light is not hidden. Such an effect's light stands in for its object's own.
        /// </summary>
        public bool DrawsLight(in ParticleHandle handle)
        {
            return handle.IsValid && !handle.Instance.Stopped && DrawsLight(handle.Instance.Def);
        }

        /// <summary>
        /// The light a playing effect gives right now: its radius in screen pixels and its live
        /// intensity (fades and flicker included). False when it has none or it is dark.
        /// </summary>
        public bool TryGetLight(in ParticleHandle handle, out float radiusPixels, out float intensity)
        {
            radiusPixels = intensity = 0f;

            if (!handle.IsValid || handle.Instance.Def.Light == null)
            {
                return false;
            }

            radiusPixels = handle.Instance.Def.Light.Radius * TILE_PIXELS;
            intensity = handle.Instance.LightIntensity;

            return intensity > 0f && radiusPixels > 0f;
        }

        /// <summary>Whether the effect with this id, once playing, draws a light (see <see cref="DrawsLight(in ParticleHandle)"/>).</summary>
        public bool EffectDrawsLight(string effectId)
        {
            return !string.IsNullOrEmpty(effectId) && DrawsLight(_library.GetEffect(effectId));
        }

        private bool DrawsLight(EffectDefinition def)
        {
            return Enabled && GivesLight && def?.Light != null && IsOn(def.Id) && (_hiddenLights.Count == 0 || !_hiddenLights.Contains(def.Id));
        }

        public void SetIntensity(in ParticleHandle handle, float intensity)
        {
            if (handle.IsValid)
            {
                handle.Instance.Intensity = MathF.Max(0f, intensity);
            }
        }

        /// <summary>Has "view" emitters fill the view unevenly: <paramref name="where"/> says which share of them falls on a tile (0..1), null for all.</summary>
        public void SetWhere(in ParticleHandle handle, Func<float, float, float> where)
        {
            if (handle.IsValid)
            {
                handle.Instance.Where = where;
            }
        }

        /// <summary>
        /// Lets an attached effect finish on its own: it stays where it is and runs out its
        /// authored duration, or stops now if that has passed or it has none.
        /// </summary>
        public void Release(in ParticleHandle handle)
        {
            if (!handle.IsValid || handle.Instance.Stopped || !handle.Instance.Attached)
            {
                return;
            }

            ParticleEffectInstance fx = handle.Instance;
            float duration = fx.Def.Duration;

            if (duration < 0f || fx.Time >= duration)
            {
                Stop(handle);

                return;
            }

            fx.Attached = false;
        }

        public void Stop(in ParticleHandle handle)
        {
            if (handle.IsValid && !handle.Instance.Stopped)
            {
                handle.Instance.Stopped = true;
                handle.Instance.StopTime = handle.Instance.Time;
            }
        }

        /// <summary>
        /// Sets the visible world in absolute screen pixels (the space world sprites are laid out in,
        /// before the camera). "view" emitters spawn across it; until it is set they spawn nothing.
        /// </summary>
        public void SetView(Rectangle view)
        {
            _view = view;
            _viewScale = view.Width > 0 && view.Height > 0 ? view.Width * (float)view.Height / VIEW_REFERENCE_AREA : 0f;
        }

        /// <summary>
        /// Height from which the scene hides the world: while indoors the client cuts away upper
        /// floors and roofs, and nothing at or above this z is drawn. Particles and effect lights
        /// there are hidden the same way, so a forge upstairs keeps its smoke to itself and smoke
        /// from downstairs stops at the ceiling. Weather ("view" emitters) is exempt: rain falls
        /// from high above the houses round you, and so is a flame whose item is drawn (<see cref="IsCut"/>).
        /// <see cref="float.MaxValue"/> hides nothing.
        /// </summary>
        public float CutZ { get; private set; } = float.MaxValue;

        /// <summary>The visible world, see <see cref="SetView"/>.</summary>
        public Rectangle View => _view;

        /// <summary>How often all particles have been cleared.</summary>
        public int Clears { get; private set; }

        private readonly List<Walker> _walkers = new List<Walker>();

        /// <summary>Who moves now: what lies on the ground and is light enough is stirred as they come by.</summary>
        public void SetWalkers(List<Walker> walkers)
        {
            _walkers.Clear();
            _walkers.AddRange(walkers);
        }

        /// <summary>The seconds a particle of an effect's first emitter lasts, on average; 0 for no such effect.</summary>
        public float LifeOf(string effectId) => _library.GetEffect(effectId)?.Emitters is { Length: > 0 } emitters ? (emitters[0].Life.Min + emitters[0].Life.Max) / 2f : 0f;

        /// <summary>
        /// One particle of an effect's first emitter, at a place of its own. <paramref name="lying"/>: it came down there some time ago, on
        /// what is under that place; there is none if that is water, or hidden.
        /// </summary>
        public void Spawn(string effectId, Vector3 at, Color tint, bool lying)
        {
            if (_pool == null || !HasEffect(effectId) || _library.GetEffect(effectId).Emitters is not { Length: > 0 } emitters)
            {
                return;
            }

            if (lying)
            {
                float ground = _terrain.GetGroundZ(Tile(at.X), Tile(at.Y), at.Z, out bool hidden);

                if (hidden || ground <= ParticleTerrainConstants.NO_GROUND || FallsInWater(_terrain, at.X, at.Y, ground, ground))
                {
                    return;
                }

                at.Z = ground;
            }

            int i = _pool.Spawn();

            if (i < 0)
            {
                Dropped++;

                return;
            }

            InitParticle(i, emitters[0], at, Vector3.Zero, 0f, 0f);
            (_pool.X[i], _pool.Y[i], _pool.Z[i], _pool.Tint[i]) = (at.X, at.Y, at.Z, tint);

            if (lying)
            {
                _pool.VX[i] = _pool.VY[i] = _pool.VZ[i] = 0f;
                _pool.Age[i] = _pool.Life[i] * NextFloat();
                Rest(i, emitters[0]);
            }
        }

        /// <summary>How many particles of these kinds there are.</summary>
        public int CountOf(EffectKind kinds)
        {
            int count = 0;

            for (int i = ParticleCount - 1; i >= 0; i--)
            {
                count += (_library.Slots[_pool.Slot[i]].Kind & kinds) != 0 ? 1 : 0;
            }

            return count;
        }

        /// <summary>Ends the particles of these kinds on some tiles.</summary>
        public void Kill(EffectKind kinds, Func<int, int, bool> tiles)
        {
            EmitterDefinition[] slots = _library.Slots;

            for (int i = ParticleCount - 1; i >= 0; i--)
            {
                if ((slots[_pool.Slot[i]].Kind & kinds) != 0 && tiles(Tile(_pool.X[i]), Tile(_pool.Y[i])))
                {
                    _pool.Kill(i);
                }
            }
        }

        public void SetCutZ(float z)
        {
            CutZ = z;
        }

        // How far (z) over an effect its flame and smoke still go with its item, when nothing covers it.
        private const float OBJECT_REACH = 10f;

        /// <summary>
        /// Whether what is at <paramref name="z"/> is cut away. The cut is as low as anything hanging over
        /// the player's head, on that one tile, so it can fall between a torch and its flame: below
        /// <paramref name="objectTop"/> what belongs to a drawn item stays.
        /// </summary>
        private bool IsCut(float z, float objectZ, float objectTop) => z >= CutZ && (objectZ >= CutZ || z >= objectTop);

        private static float ObjectTop(ParticleEffectInstance fx) => fx.CoverZ < float.MaxValue ? fx.CoverZ : fx.Position.Z + OBJECT_REACH;

        /// <summary>True if particles of its kind are on and an effect with this id is loaded.</summary>
        public bool HasEffect(string effectId)
        {
            return Enabled && !string.IsNullOrEmpty(effectId) && IsOn(effectId) && _library.GetEffect(effectId) != null;
        }

        /// <summary>Server rain/snow density at which weather switches to the heavy effect.</summary>
        public int WeatherHeavyAt => _library.Config.WeatherHeavyAt;

        /// <param name="heard">Whether a sound played at the effect, for bindings that need one; null if unknown.</param>
        public BindingDefinition FindBinding(int particle, ushort graphic, BindingEffectType type, Func<int, bool> heard = null)
        {
            BindingDefinition found = Enabled ? BindingMatcher.Find(_library.Bindings, particle, graphic, type, heard) : null;

            return found != null && IsOn(found) ? found : null;
        }

        /// <summary>True if a binding this effect could still match hides its sprite (while it waits for a sound).</summary>
        public bool MayHideSprite(int particle, ushort graphic, BindingEffectType type)
        {
            return Enabled && BindingMatcher.AnyHidesSprite(_library.Bindings, particle, graphic, type, IsOn);
        }

        /// <summary>True if a binding for this effect needs a sound, so its choice may wait for one.</summary>
        public bool WaitsForSound(int particle, ushort graphic, BindingEffectType type)
        {
            return Enabled && BindingMatcher.HasSoundBinding(_library.Bindings, particle, graphic, type);
        }

        public IReadOnlyList<BindingDefinition> SoundBindings => Enabled ? _library.SoundBindings : Array.Empty<BindingDefinition>();

        public IReadOnlyList<BindingDefinition> ItemBindings => Enabled ? _library.ItemBindings : Array.Empty<BindingDefinition>();

        /// <summary>Buff bindings, or none while particles are off.</summary>
        public IReadOnlyList<BindingDefinition> BuffBindings => Enabled ? _library.BuffBindings : Array.Empty<BindingDefinition>();

        public void Clear()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                Release(i);
            }

            _pool?.Clear();
            Clears++;
        }

        /// <summary>Ends all effects of these kinds at once, with what is still in the air of them.</summary>
        public void Drop(EffectKind kinds)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if ((EffectKinds.Of(_active[i].EffectId) & kinds) != 0)
                {
                    Release(i);
                }
            }

            EmitterDefinition[] slots = _library.Slots;

            for (int i = ParticleCount - 1; i >= 0; i--)
            {
                if ((slots[_pool.Slot[i]].Kind & kinds) != 0)
                {
                    _pool.Kill(i);
                }
            }
        }

        private ParticleHandle Start(string effectId, Vector3 position, bool attached)
        {
            if (!Enabled || string.IsNullOrEmpty(effectId))
            {
                return default;
            }

            EffectDefinition def = _library.GetEffect(effectId);

            if (def == null)
            {
                return default;
            }

            ParticleEffectInstance fx = _free.Count > 0 ? _free.Pop() : new ParticleEffectInstance();
            fx.Reset();
            fx.Generation++;
            fx.InUse = true;
            fx.EffectId = effectId;
            fx.Def = def;
            fx.DefVersion = _library.Version;
            fx.Position = fx.PrevPosition = position;
            fx.Attached = attached;
            fx.Seed = NextFloat() * 1000f;
            fx.EnsureEmitterState(def.Emitters.Length);
            _active.Add(fx);

            return new ParticleHandle(fx);
        }

        private void Release(int index)
        {
            ParticleEffectInstance fx = _active[index];
            int last = _active.Count - 1;
            _active[index] = _active[last];
            _active.RemoveAt(last);

            fx.InUse = false;
            fx.Generation++;
            fx.Def = null;
            _free.Push(fx);
        }

        // --------------------------------------------------------------------------------
        // Simulation
        // --------------------------------------------------------------------------------

        public void Update(float dt)
        {
            ParticleConfig config = _library.Config;

            if (!config.Enabled)
            {
                if (_active.Count > 0 || (_pool?.Count ?? 0) > 0)
                {
                    Clear();
                }

                return;
            }

            if (_pool == null || _pool.Capacity != config.MaxParticles)
            {
                _pool = new ParticlePool(config.MaxParticles);
            }

            dt = Math.Clamp(dt, 0f, MAX_DT);

            if (dt <= 0f)
            {
                return;
            }

            UpdateEffects(dt);
            UpdateParticles(dt);
        }

        private void UpdateEffects(float dt)
        {
            int version = _library.Version;

            for (int i = _active.Count - 1; i >= 0; i--)
            {
                ParticleEffectInstance fx = _active[i];

                if (fx.DefVersion != version)
                {
                    // Hot reload: pick up the new definition, keep running if it was removed.
                    fx.Def = _library.GetEffect(fx.EffectId) ?? fx.Def;
                    fx.DefVersion = version;
                    fx.EnsureEmitterState(fx.Def.Emitters.Length);
                }

                fx.Time += dt;

                Vector3 moved = fx.Position - fx.PrevPosition;
                fx.Velocity = Vector3.Lerp(fx.Velocity, moved / dt, 0.5f);

                bool emittersDone = UpdateEmitters(fx, dt, moved);
                bool lightDone = UpdateLight(fx);

                fx.PrevPosition = fx.Position;

                if (emittersDone && lightDone)
                {
                    Release(i);
                }
            }
        }

        /// <summary>Spawns this frame's particles; returns true once no emitter will spawn again.</summary>
        private bool UpdateEmitters(ParticleEffectInstance fx, float dt, Vector3 moved)
        {
            EmitterDefinition[] emitters = fx.Def.Emitters;
            bool allDone = true;
            float distance = MathF.Sqrt(moved.X * moved.X + moved.Y * moved.Y);
            float prevTime = fx.Time - dt;

            for (int e = 0; e < emitters.Length; e++)
            {
                EmitterDefinition def = emitters[e];

                if (def.IsSubEmitter)
                {
                    continue; // spawned by another emitter's ground hits
                }

                // View emitters are authored per 1280x720 of visible world, area and tiles emitters per
                // tile covered and edge emitters per tile of edge.
                float side = 2f * fx.Area + 1f;
                float scale = def.Shape switch
                {
                    SpawnShape.View => _viewScale,
                    SpawnShape.Area => side * side,
                    SpawnShape.Edge => side * 4f,
                    SpawnShape.Tiles => TilesAcross(fx.Area) * TilesAcross(fx.Area),
                    _ => 1f
                } * fx.Intensity;
                float start = def.Delay;
                float duration = def.Duration >= 0f ? def.Duration : fx.Attached ? -1f : fx.Def.Duration;
                float end = duration < 0f ? float.PositiveInfinity : start + duration;

                if (fx.Stopped)
                {
                    continue;
                }

                if (def.BurstEvery.Max > 0f && def.Burst.Max > 0f)
                {
                    // Repeating bursts, each where the effect was at its moment in this frame.
                    if (!fx.BurstDone[e])
                    {
                        fx.BurstDone[e] = true;
                        fx.NextBurst[e] = start;
                    }

                    float span = fx.Time - prevTime;

                    while (fx.NextBurst[e] <= fx.Time && fx.NextBurst[e] < end)
                    {
                        float f = span > 0f ? Math.Clamp((fx.NextBurst[e] - prevTime) / span, 0f, 1f) : 1f;
                        int count = (int)MathF.Round(def.Burst.Lerp(NextFloat()) * scale);
                        SpawnBatch(fx, def, count, dt, 1f, Vector3.Lerp(fx.PrevPosition, fx.Position, f));
                        fx.NextBurst[e] += def.BurstEvery.Lerp(NextFloat());
                    }

                    if (fx.NextBurst[e] < end)
                    {
                        allDone = false;
                    }
                }
                else if (!fx.BurstDone[e] && def.Burst.Max > 0f)
                {
                    if (fx.Time >= start)
                    {
                        float usual = (emitters[0].Burst.Min + emitters[0].Burst.Max) * 0.5f;
                        float share = fx.Count == 0 || usual <= 0f ? 1f : fx.Count / usual;
                        int count = e == 0 && share != 1f ? fx.Count : (int)MathF.Round(def.Burst.Lerp(NextFloat()) * scale * share);
                        SpawnBatch(fx, def, count, dt, 1f, fx.Position);
                        fx.BurstDone[e] = true;
                    }
                    else
                    {
                        allDone = false;
                    }
                }

                if (fx.Time < end)
                {
                    allDone = false;
                }

                float t0 = MathF.Max(prevTime, start);
                float t1 = MathF.Min(fx.Time, end);

                if (t1 <= t0)
                {
                    continue;
                }

                if (def.Rate > 0f)
                {
                    fx.Accum[e] += def.Rate * scale * (t1 - t0);
                }

                if (def.RatePerTile > 0f)
                {
                    fx.Accum[e] += def.RatePerTile * distance;
                }

                int n = (int)fx.Accum[e];

                if (n > 0)
                {
                    fx.Accum[e] -= n;
                    SpawnBatch(fx, def, n, dt, 0f, fx.PrevPosition);
                }
            }

            return allDone || fx.Stopped;
        }

        /// <summary>
        /// Spawns <paramref name="count"/> particles spread along this frame's movement so trails
        /// have no gaps; <paramref name="burst"/> = 1 spawns them all at the current position.
        /// </summary>
        private void SpawnBatch(ParticleEffectInstance fx, EmitterDefinition def, int count, float dt, float burst, Vector3 from)
        {
            ParticlePool pool = _pool;

            if (def.Shape == SpawnShape.View && _viewScale <= 0f)
            {
                return; // no view yet
            }

            int across = TilesAcross(fx.Area);
            int everyTile = count - count % (across * across);

            for (int k = 0; k < count; k++)
            {
                Vector3 tile = default;

                // Every tile gets its share in turn; what does not go round lands on random ones.
                if (def.Shape == SpawnShape.Tiles)
                {
                    int n = (k < everyTile ? k : (int)(NextFloat() * across * across)) % (across * across);

                    if (!StandOnTile(Tile(fx.Position.X) + n % across - across / 2, Tile(fx.Position.Y) + n / across - across / 2, fx.Position.Z, out tile))
                    {
                        continue;
                    }
                }

                float lift = 0f;
                bool picked = def.Shape == SpawnShape.View && fx.Where != null;

                if (picked)
                {
                    tile = PickInView(def, fx.Position.Z, out lift);

                    if (NextFloat() >= fx.Where(tile.X, tile.Y))
                    {
                        continue;
                    }
                }

                int i = pool.Spawn();

                if (i < 0)
                {
                    Dropped += count - k;

                    return;
                }

                // A burst spawns where it was asked to; a rate batch spreads along the path moved.
                float f = burst > 0f ? 1f : (k + 1f) / count;
                Vector3 at = burst > 0f ? from : Vector3.Lerp(from, fx.Position, f);

                float side = 1f;

                if (def.SpawnAcross > 0f)
                {
                    side = NextFloat() < 0.5f ? -1f : 1f;
                    at += AcrossOffset(fx.Velocity, def.SpawnAcross * side);
                }

                if (def.SpawnBehind > 0f)
                {
                    at += BehindOffset(fx.Velocity, def.SpawnBehind);
                }

                if (def.Shape == SpawnShape.Tiles)
                {
                    at = tile;
                }

                InitParticle(i, def, at, (fx.Velocity + fx.Push) * def.Inherit, (1f - f) * dt, fx.Area, picked ? new Vector3(tile.X, tile.Y, lift) : null);

                if (fx.Tints != null && def.Tint != null)
                {
                    pool.Tint[i] = fx.Tints[(int)(NextFloat() * fx.Tints.Length) % fx.Tints.Length];
                }

                pool.Orbit[i] *= side;
                pool.Depth[i] = fx.Depth;
                pool.Cover[i] = fx.CoverZ;
                pool.ObjectZ[i] = fx.ObjectZ;
                pool.ObjectTop[i] = ObjectTop(fx);
            }
        }

        /// <summary>Tiles along one side of the square a tiles emitter covers.</summary>
        private static int TilesAcross(float area) => 2 * (int)MathF.Max(0f, area) + 1;

        /// <summary>
        /// The middle of a tile, on the ground there, for an effect at height <paramref name="z"/>:
        /// the highest surface up to most of a storey above it, so slopes and steps are followed but
        /// roofs and upper floors are not climbed. On steeper hills it is the next surface up. False
        /// where a wall or another solid thing stands, and where the scene hides the surface.
        /// </summary>
        private bool StandOnTile(int x, int y, float z, out Vector3 at)
        {
            const float STEP = 12f;
            at = new Vector3(x, y, z);

            if (_terrain == null)
            {
                return true;
            }

            float ground = ParticleTerrainConstants.NO_GROUND;
            bool hidden = false;

            for (float top = z + STEP; ground <= ParticleTerrainConstants.NO_GROUND + 1f && top < sbyte.MaxValue + STEP; top += STEP)
            {
                ground = _terrain.GetGroundZ(x, y, top, out hidden);
            }

            if (hidden)
            {
                return false;
            }

            if (ground > ParticleTerrainConstants.NO_GROUND + 1f)
            {
                at.Z = ground;
            }

            return !_terrain.IsBlocked(x, y, at.Z + 1f);
        }

        /// <summary>
        /// World offset of a point <paramref name="pixels"/> screen pixels to the side of an effect
        /// moving with <paramref name="velocity"/>, square to its motion on screen. A still effect
        /// uses up and down, the way the client draws a moving effect's art before rotating it.
        /// </summary>
        internal static Vector3 AcrossOffset(Vector3 velocity, float pixels)
        {
            Vector2 way = ScreenDirection(velocity);

            return way == Vector2.Zero ? ScreenOffset(0f, pixels) : ScreenOffset(-way.Y * pixels, way.X * pixels);
        }

        /// <summary>
        /// World offset of a point <paramref name="pixels"/> screen pixels back along the way an effect
        /// moving with <paramref name="velocity"/> came; none for a still effect.
        /// </summary>
        internal static Vector3 BehindOffset(Vector3 velocity, float pixels) => ScreenOffset(ScreenDirection(velocity) * -pixels);

        /// <summary>The way something moving with <paramref name="velocity"/> goes on screen, one pixel long; zero when still.</summary>
        private static Vector2 ScreenDirection(Vector3 velocity)
        {
            float sx = (velocity.X - velocity.Y) * 22f;
            float sy = (velocity.X + velocity.Y) * 22f - velocity.Z * 4f;
            float len = MathF.Sqrt(sx * sx + sy * sy);

            return len > 1e-3f ? new Vector2(sx / len, sy / len) : Vector2.Zero;
        }

        private static Vector3 ScreenOffset(Vector2 pixels) => ScreenOffset(pixels.X, pixels.Y);

        /// <summary>Screen pixels (dx, dy) in world tiles at the same height.</summary>
        private static Vector3 ScreenOffset(float dx, float dy) => new Vector3((dx + dy) / 44f, (dy - dx) / 44f, 0f);

        /// <summary>Spawns a sub-emitter's burst where a particle touched the ground.</summary>
        private void SpawnHit(EmitterDefinition def, Vector3 at, float cover, Color tint)
        {
            int count = (int)MathF.Round(def.Burst.Lerp(NextFloat()));

            for (int k = 0; k < count; k++)
            {
                int i = _pool.Spawn();

                if (i < 0)
                {
                    Dropped += count - k;

                    return;
                }

                InitParticle(i, def, at, Vector3.Zero, 0f, 0f);
                _pool.Cover[i] = cover;

                if (def.Tint != null && tint != Color.White)
                {
                    _pool.Tint[i] = tint;
                }
            }
        }

        /// <summary>
        /// Picks where a "view" particle would meet the height <paramref name="z"/> on screen, and how far over it to start.
        /// The pick area reaches below the view by the lift, so particles that land just
        /// off-screen still fall through it and the top of the view is not left sparse.
        /// </summary>
        private Vector3 PickInView(EmitterDefinition def, float z, out float lift)
        {
            lift = def.SpawnZ.Lerp(NextFloat());
            float sx = _view.X + NextFloat() * _view.Width;
            float sy = _view.Y + NextFloat() * (_view.Height + MathF.Max(0f, lift) * 4f);

            return ScreenToWorld(sx, sy, z);
        }

        /// <param name="over">Where a "view" particle starts, if that is picked already: over which place, and how high over it.</param>
        private void InitParticle(int i, EmitterDefinition def, Vector3 at, Vector3 inherited, float age, float area, Vector3? over = null)
        {
            ParticlePool pool = _pool;
            float ox, oy, oz;
            float r = 0f, a = 0f;

            if (def.Shape == SpawnShape.View)
            {
                Vector3 ground;

                if (over is { } place)
                {
                    (ground, oz) = (place, place.Z);
                }
                else
                {
                    ground = PickInView(def, at.Z, out oz);
                }

                ox = ground.X - at.X;
                oy = ground.Y - at.Y;
            }
            else if (def.Shape == SpawnShape.Area || def.Shape == SpawnShape.Edge)
            {
                // The square of tiles within 'area' of the centre (a diamond on screen). Tiles
                // reach half a tile past their centres. spawn.radius jitters the position.
                float h = area + 0.5f;

                if (def.Shape == SpawnShape.Area)
                {
                    ox = (NextFloat() * 2f - 1f) * h;
                    oy = (NextFloat() * 2f - 1f) * h;
                }
                else
                {
                    float t = NextFloat() * 4f;
                    int edge = (int)t;
                    float u = (t - edge) * 2f * h - h;
                    (ox, oy) = edge switch
                    {
                        0 => (u, -h),
                        1 => (h, u),
                        2 => (u, h),
                        _ => (-h, u)
                    };
                }

                r = def.SpawnRadius.Lerp(NextFloat());
                a = NextFloat() * MathF.PI * 2f;
                ox += MathF.Cos(a) * r;
                oy += MathF.Sin(a) * r;
                oz = def.SpawnZ.Lerp(NextFloat());
            }
            else
            {
                r = def.SpawnRadius.Lerp(NextFloat());
                a = NextFloat() * MathF.PI * 2f;
                ox = MathF.Cos(a) * r;
                oy = MathF.Sin(a) * r;
                oz = def.SpawnZ.Lerp(NextFloat());
            }

            float dx, dy;

            if (def.Radial && def.Shape == SpawnShape.Point)
            {
                if (r > 1e-4f)
                {
                    dx = ox / r;
                    dy = oy / r;
                }
                else
                {
                    dx = MathF.Cos(a);
                    dy = MathF.Sin(a);
                }
            }
            else
            {
                // Angles are authored on screen (0 = right, 90 = down); convert to world axes.
                float th = def.AngleRadians.Lerp(NextFloat());
                float c = MathF.Cos(th);
                float s = MathF.Sin(th);
                dx = (c + s) * INV_SQRT2;
                dy = (s - c) * INV_SQRT2;
            }

            float speed = def.Speed.Lerp(NextFloat());

            pool.X[i] = at.X + ox;
            pool.Y[i] = at.Y + oy;
            pool.Z[i] = at.Z + oz;
            pool.VX[i] = dx * speed + inherited.X;
            pool.VY[i] = dy * speed + inherited.Y;
            pool.VZ[i] = def.Up.Lerp(NextFloat()) + inherited.Z;
            pool.Life[i] = def.Life.Lerp(NextFloat());
            pool.Age[i] = age;
            pool.Size[i] = def.Size.Lerp(NextFloat());
            pool.Rotation[i] = def.RotationRadians.Lerp(NextFloat());
            pool.Spin[i] = def.SpinRadians.Lerp(NextFloat());
            pool.Random[i] = NextFloat();

            if (def.Tint is { } tint)
            {
                pool.Tint[i] = tint;
            }

            if (def.Along)
            {
                // Which way it flies on the screen.
                pool.Rotation[i] += MathF.Atan2((pool.VX[i] + pool.VY[i]) * 22f - pool.VZ[i] * 4f, (pool.VX[i] - pool.VY[i]) * 22f);
            }

            pool.CX[i] = at.X;
            pool.CY[i] = at.Y;
            pool.Orbit[i] = def.Orbits ? def.OrbitRadians.Lerp(NextFloat()) : 0f;
            pool.Slot[i] = def.Slot;
            pool.Flags[i] = def.Light != null && NextFloat() < def.Light.Chance ? ParticlePool.FLAG_LIGHT : (byte)0;
        }

        /// <summary>Computes the effect light's intensity; returns true once it will stay dark.</summary>
        private static bool UpdateLight(ParticleEffectInstance fx)
        {
            LightDefinition light = fx.Def.Light;

            if (light == null)
            {
                fx.LightIntensity = 0f;

                return true;
            }

            float k = light.Intensity;
            bool done = false;

            if (light.Life > 0f)
            {
                if (fx.Time >= light.Life)
                {
                    k = 0f;
                    done = true;
                }
                else
                {
                    k *= light.IntensityOverLife.Sample(fx.Time / light.Life);
                }
            }
            else
            {
                float duration = fx.Def.Duration;
                bool active = !fx.Stopped && (fx.Attached || duration < 0f || fx.Time < duration);

                if (!active)
                {
                    float stoppedAt = fx.Stopped ? fx.StopTime : duration;
                    float fade = light.FadeOut <= 0f ? 0f : 1f - (fx.Time - stoppedAt) / light.FadeOut;

                    if (fade <= 0f)
                    {
                        k = 0f;
                        done = true;
                    }
                    else
                    {
                        k *= fade;
                    }
                }
            }

            if (light.FadeIn > 0f && fx.Time < light.FadeIn)
            {
                k *= fx.Time / light.FadeIn;
            }

            if (light.Flicker > 0f)
            {
                k *= 1f - light.Flicker * ValueNoise(fx.Time * light.FlickerSpeed + fx.Seed);
            }

            fx.LightIntensity = MathF.Max(0f, k);

            return done;
        }

        private void UpdateParticles(float dt)
        {
            ParticlePool p = _pool;
            EmitterDefinition[] slots = _library.Slots;
            IParticleTerrain terrain = _terrain;

            float[] X = p.X, Y = p.Y, Z = p.Z, VX = p.VX, VY = p.VY, VZ = p.VZ;
            float[] age = p.Age, life = p.Life, rot = p.Rotation, spin = p.Spin;
            byte[] flags = p.Flags;
            int[] slot = p.Slot;

            int i = 0;

            while (i < p.Count)
            {
                float a = age[i] + dt;

                if (a >= life[i])
                {
                    p.Kill(i);

                    continue;
                }

                age[i] = a;

                if ((flags[i] & ParticlePool.FLAG_RESTING) != 0)
                {
                    // Resting on a roof that the scene has since hidden (the player went indoors)?
                    terrain.GetGroundZ(Tile(X[i]), Tile(Y[i]), Z[i] + 1f, out bool restHidden);

                    if (restHidden)
                    {
                        p.Kill(i);

                        continue;
                    }

                    if (_walkers.Count != 0 && slots[slot[i]].Stirs > 0f)
                    {
                        Stir(i, slots[slot[i]].Stirs);
                    }

                    i++;

                    continue;
                }

                EmitterDefinition def = slots[slot[i]];

                float vx = VX[i], vy = VY[i], vz = VZ[i];

                vz -= def.Gravity * dt;

                if (def.Turbulence > 0f)
                {
                    vx += (NextFloat() - 0.5f) * 2f * def.Turbulence * dt;
                    vy += (NextFloat() - 0.5f) * 2f * def.Turbulence * dt;
                }

                if (def.Drag > 0f)
                {
                    float k = 1f / (1f + def.Drag * dt);
                    vx *= k;
                    vy *= k;
                    vz *= k;
                }

                float ox = X[i], oy = Y[i], oz = Z[i];
                float nx = ox + vx * dt;
                float ny = oy + vy * dt;
                float nz = oz + vz * dt;

                if (def.Flutter > 0f && p.CY[i] == STIRRED)
                {
                    // Up by the air, then down slowly, to and fro over where it lay.
                    vz = Math.Max(vz, -SETTLES);
                    nz = oz + vz * dt;
                    float aside = STIRRED_ASIDE * STIRRED_SWINGS * MathF.Cos((a - p.CX[i]) * STIRRED_SWINGS) * (p.Random[i] < 0.5f ? -1f : 1f) * dt;
                    nx += aside;
                    ny -= aside;
                }
                else if (def.Flutter > 0f)
                {
                    // To and fro across the screen, and slower down at the ends of its swing.
                    float swing = MathF.Cos(Swing(i));
                    float aside = def.Flutter * 0.5f * SWINGS * swing * dt;
                    nx += aside;
                    ny -= aside;
                    nz -= vz < 0f ? vz * dt * 0.6f * (1f - Math.Abs(swing)) : 0f;
                }

                if (p.Orbit[i] != 0f)
                {
                    // Turn the position and velocity about the spawn centre, so radial motion
                    // stays radial and the particle spirals.
                    float w = p.Orbit[i] * dt;
                    float c = MathF.Cos(w), s = MathF.Sin(w);
                    float rx = nx - p.CX[i], ry = ny - p.CY[i];
                    nx = p.CX[i] + rx * c - ry * s;
                    ny = p.CY[i] + rx * s + ry * c;
                    float tvx = vx * c - vy * s;
                    vy = vx * s + vy * c;
                    vx = tvx;
                }

                if (def.Collide)
                {
                    int otx = Tile(ox), oty = Tile(oy);
                    int ntx = Tile(nx), nty = Tile(ny);

                    if (def.CollideWalls && (ntx != otx || nty != oty))
                    {
                        int cx = ntx;

                        if (ntx != otx && terrain.IsBlocked(ntx, oty, nz))
                        {
                            nx = ox;
                            vx = -vx * def.Bounce;
                            cx = otx;
                        }

                        if (nty != oty && terrain.IsBlocked(cx, nty, nz))
                        {
                            ny = oy;
                            vy = -vy * def.Bounce;
                        }
                    }

                    float ground = terrain.GetGroundZ(Tile(nx), Tile(ny), oz + 1f, out bool hidden);

                    if (hidden)
                    {
                        // Above a roof or upper floor the scene is not drawing (player indoors):
                        // the particle would hang in the cut-away part of the building.
                        p.Kill(i);

                        continue;
                    }

                    if (def.OnGround == GroundMode.Stick && FallsInWater(terrain, nx, ny, nz, ground))
                    {
                        p.Kill(i);

                        continue;
                    }

                    if (nz <= ground)
                    {
                        if (def.OnHit != null && NextFloat() < def.OnHitChance)
                        {
                            AddHit(def.OnHit, new Vector3(nx, ny, ground), _pool.Cover[i], _pool.Tint[i]);
                        }

                        if (def.OnGround == GroundMode.Die)
                        {
                            p.Kill(i);

                            continue;
                        }

                        float impact = -vz;
                        nz = ground;

                        if (def.OnGround == GroundMode.Stick || impact < def.RestSpeed || impact * def.Bounce < def.RestSpeed)
                        {
                            vx = vy = vz = 0f;
                            X[i] = nx;
                            Y[i] = ny;
                            Rest(i, def);
                            (nx, ny) = (X[i], Y[i]);
                        }
                        else
                        {
                            vz = impact * def.Bounce;
                            vx *= 1f - def.Friction;
                            vy *= 1f - def.Friction;
                        }
                    }
                }

                X[i] = nx;
                Y[i] = ny;
                Z[i] = nz;
                VX[i] = vx;
                VY[i] = vy;
                VZ[i] = vz;
                rot[i] += spin[i] * dt;

                i++;
            }

            // Spawned after the loop so new particles neither shift indices nor move this frame.
            for (int h = 0; h < _hitCount; h++)
            {
                ref Hit hit = ref _hits[h];
                SpawnHit(hit.Def, hit.Position, hit.Cover, hit.Tint);
                hit.Def = null;
            }

            _hitCount = 0;
        }

        // How fast what flutters swings, in radians per second.
        private const float SWINGS = 2.6f;

        private float Swing(int i) => _pool.Age[i] * SWINGS + _pool.Random[i] * MathF.PI * 2f;

        // So far from its middle (tiles) may lie on a tile what is more than a pixel or two: the next tile's ground would be drawn over it.
        private const float ON_TILE = 0.4f;

        private void Rest(int i, EmitterDefinition def)
        {
            _pool.Flags[i] |= ParticlePool.FLAG_RESTING;

            if (def.Stirs > 0f)
            {
                if (_pool.CY[i] == STIRRED)
                {
                    // It stays turned as it came down.
                    _pool.Random[i] = StirredTurn(i);
                }

                int x = Tile(_pool.X[i]), y = Tile(_pool.Y[i]);
                _pool.X[i] = Math.Min(_pool.X[i], x + ON_TILE);
                _pool.Y[i] = Math.Min(_pool.Y[i], y + ON_TILE);
            }
        }

        // How near someone must come (tiles, z) to stir what lies there, the least and how much more for some; and how long it
        // is left alone after (seconds), for it not to be driven along before them.
        private const float STIRS_AT = 0.3f, STIRS_MORE = 0.4f, STIRS_HIGH = 6f, STIRRED_FOR = 2.5f;

        // How what was stirred comes down: no faster than this (z a second), so far to either side (tiles), and how fast it swings and
        // turns (radians a second).
        private const float SETTLES = 4.5f, STIRRED_ASIDE = 0.1f, STIRRED_SWINGS = 6f;

        // Which way it is turned in the air, 0..1: from how it lay.
        private float StirredTurn(int i)
        {
            float turn = _pool.Random[i] + (_pool.Age[i] - _pool.CX[i]) * (STIRRED_SWINGS / (MathF.PI * 2f));

            return turn - MathF.Floor(turn);
        }

        /// <summary>A little air off someone who walks by: it pops up a few pixels, higher if they run, and flutters down about where it lay.</summary>
        private void Stir(int i, float stirs)
        {
            ParticlePool p = _pool;

            // What lies there does not turn about a centre: that holds when it was last stirred.
            if (p.Orbit[i] != 0f || p.Age[i] - p.CX[i] < STIRRED_FOR && p.CY[i] == STIRRED)
            {
                return;
            }

            float reach = STIRS_AT + STIRS_MORE * p.Random[i];

            foreach (Walker w in _walkers)
            {
                var off = new Vector2(p.X[i] - w.At.X, p.Y[i] - w.At.Y);
                float speed = w.Speed.Length(), far = off.Length();

                if (far >= reach || speed < 0.1f || Math.Abs(p.Z[i] - w.Z) > STIRS_HIGH)
                {
                    continue;
                }

                Vector2 way = w.Speed / speed * 0.7f + (far > 0.01f ? off / far : Vector2.Zero) * 0.8f;
                float much = stirs * (1f - 0.4f * far / reach) * (0.6f + 0.8f * NextFloat());
                // Walking is 2.5 tiles a second, running 5, and riding twice that.
                float runs = Math.Clamp((speed - 3f) / 1.5f, 0f, 1f);
                float push = (0.2f + 0.02f * Math.Min(speed, 8f)) * (1f + 0.4f * runs) * much;
                p.VX[i] = way.X * push;
                p.VY[i] = way.Y * push;
                p.VZ[i] = (6f + 3f * runs) * much;
                p.Flags[i] = (byte)(p.Flags[i] & ~ParticlePool.FLAG_RESTING);
                (p.CX[i], p.CY[i]) = (p.Age[i], STIRRED);

                return;
            }
        }

        // No centre is there.
        private const float STIRRED = -12345f;

        // How far from the water, in tiles, and how high over it the sea washes up a beach (shaders/Water.fxh).
        private const float WASH = 0.4f, WASH_HIGH = 6.5f;

        /// <summary>
        /// Whether what sticks to the ground is gone here instead: snow lying on water would keep still while the water
        /// moves, as it would where waves run up the shore. What stands over the water, as a dock, is ground like any.
        /// </summary>
        private static bool FallsInWater(IParticleTerrain terrain, float x, float y, float z, float ground)
        {
            float water = terrain.GetWaterZ(Tile(x), Tile(y));

            if (ground <= water)
            {
                return z <= water;
            }

            return z <= ground && ground - WASH_HIGH <= Math.Max(
                Math.Max(terrain.GetWaterZ(Tile(x - WASH), Tile(y)), terrain.GetWaterZ(Tile(x + WASH), Tile(y))),
                Math.Max(terrain.GetWaterZ(Tile(x), Tile(y - WASH)), terrain.GetWaterZ(Tile(x), Tile(y + WASH))));
        }

        private void AddHit(EmitterDefinition def, Vector3 position, float cover, Color tint)
        {
            if (_hitCount == _hits.Length)
            {
                if (_hits.Length >= 16384)
                {
                    return; // enough splashes for one frame
                }

                Array.Resize(ref _hits, _hits.Length * 2);
            }

            _hits[_hitCount++] = new Hit { Def = def, Position = position, Cover = cover, Tint = tint };
        }

        // --------------------------------------------------------------------------------
        // Rendering data
        // --------------------------------------------------------------------------------

        // From the depth of what is in the air over a tile to over its ground (drawn at half a tile less), under who stands there. Well
        // over it: with this range the depth buffer only tells steps of 0.004 apart, and paving is a little higher than bare land.
        internal const float UNDERFOOT = -0.4f;

        /// <summary>Builds GPU instances for every visible particle, split by blend mode.</summary>
        public void BuildInstances(out ReadOnlySpan<ParticleInstance> additive, out ReadOnlySpan<ParticleInstance> alpha)
        {
            additive = alpha = ReadOnlySpan<ParticleInstance>.Empty;
            ParticlePool p = _pool;

            if (p == null || p.Count == 0)
            {
                return;
            }

            if (_additive.Length < p.Capacity)
            {
                _additive = new ParticleInstance[p.Capacity];
                _alpha = new ParticleInstance[p.Capacity];
            }

            EmitterDefinition[] slots = _library.Slots;
            bool[] hidden = HiddenSlots();
            int addCount = 0, alphaCount = 0, standingCount = 0;

            for (int i = 0; i < p.Count; i++)
            {
                if (hidden != null && hidden[p.Slot[i]])
                {
                    continue;
                }

                EmitterDefinition def = slots[p.Slot[i]];
                AtlasRegion[] regions = def.Regions;

                if (regions.Length == 0 || IsCut(p.Z[i], p.ObjectZ[i], p.ObjectTop[i]) && def.Shape != SpawnShape.View || p.Cover[i] < CutZ)
                {
                    continue;
                }

                float t = p.Age[i] / p.Life[i];
                Color c = def.Color.Sample(t);
                float a = c.A * (1f / 255f) * def.AlphaOverLife.Sample(t);

                if (a <= 0.004f)
                {
                    continue;
                }

                float scale = p.Size[i] * def.SizeOverLife.Sample(t);

                if (scale <= 0f)
                {
                    continue;
                }

                bool lies = (p.Flags[i] & ParticlePool.FLAG_RESTING) != 0;

                int frame = def.Frames <= 1
                    ? 0
                    : def.Flutter > 0f ? (int)((lies ? p.Random[i] : p.CY[i] == STIRRED ? StirredTurn(i) : Swing(i) / (MathF.PI * 2f)) * def.Frames)
                    : def.FrameMode switch
                    {
                        FrameMode.Fps => (int)(p.Age[i] * def.Fps),
                        FrameMode.Random => (int)(p.Random[i] * def.Frames),
                        _ => (int)(t * def.Frames)
                    };

                ref readonly AtlasRegion r = ref regions[(int)((uint)frame % (uint)regions.Length)];
                int rows = r.Height;

                if (def.RiseOverLife != null)
                {
                    // Only the top of the sprite is out of the ground yet; its bottom edge stays put.
                    rows = (int)MathF.Round(Math.Clamp(def.RiseOverLife.Sample(t), 0f, 1f) * r.Height);

                    if (rows <= 0)
                    {
                        continue;
                    }
                }

                float x = p.X[i], y = p.Y[i], z = p.Z[i];
                bool standing = def.Blend == ParticleBlend.Alpha && (def.Shape == SpawnShape.Tiles || def.RiseOverLife != null);

                if (standing)
                {
                    if (standingCount == _standing.Length)
                    {
                        Array.Resize(ref _standing, standingCount * 2);
                        Array.Resize(ref _standingRow, standingCount * 2);
                    }

                    _standingRow[standingCount] = x + y;
                }

                ref ParticleInstance inst = ref standing ? ref _standing[standingCount++] : ref def.Blend == ParticleBlend.Alpha ? ref _alpha[alphaCount++] : ref _additive[addCount++];

                inst.PosRot = new Vector4((x - y) * 22f, (x + y) * 22f - z * 4f + (r.Height - rows) * 0.5f * scale, (float.IsNaN(p.Depth[i]) ? Depth(x, y, z) : p.Depth[i]) + def.DepthBias + (lies && def.Underfoot ? UNDERFOOT : 0f), p.Rotation[i]);
                inst.UV = new Short4(r.X, r.Y, r.Width, rows);
                float flags = (def.Dither ? ParticleInstance.FLAG_DITHER : ParticleInstance.FLAG_NONE) + (def.Shape == SpawnShape.View ? ParticleInstance.FLAG_WEATHER : ParticleInstance.FLAG_NONE);
                inst.SizeFlags = new HalfVector4(scale, scale, flags, def.Brightness);
                c.A = (byte)(a * 255f);

                if (p.Tint[i] != Color.White)
                {
                    Color tint = p.Tint[i];
                    c = new Color(c.R * tint.R / 255, c.G * tint.G / 255, c.B * tint.B / 255, c.A);
                }

                inst.Color = c;
            }

            if (standingCount > 0)
            {
                // Particles do not write depth, so solid things standing on the ground are drawn far to
                // near to hide each other, and before the rest: dust and stones fly over them.
                Array.Sort(_standingRow, _standing, 0, standingCount);
                Array.Copy(_alpha, 0, _alpha, standingCount, alphaCount);
                Array.Copy(_standing, 0, _alpha, 0, standingCount);
                alphaCount += standingCount;
            }

            additive = new ReadOnlySpan<ParticleInstance>(_additive, 0, addCount);
            alpha = new ReadOnlySpan<ParticleInstance>(_alpha, 0, alphaCount);
        }

        /// <summary>Builds light instances (effect lights and lit particles), scaled by <paramref name="multiplier"/>.</summary>
        public ReadOnlySpan<ParticleInstance> BuildLights(float multiplier)
        {
            ParticleConfig config = _library.Config;
            _lightPointCount = 0;

            if (!config.Enabled || !GivesLight || multiplier <= 0f)
            {
                return ReadOnlySpan<ParticleInstance>.Empty;
            }

            if (_lights.Length != config.MaxLights)
            {
                _lights = new ParticleInstance[config.MaxLights];
                _lightPoints = new LightPoint[config.MaxLights];
            }

            AtlasRegion defaultRegion = _library.LightRegion;
            int count = 0;

            for (int i = 0; i < _active.Count && count < _lights.Length; i++)
            {
                ParticleEffectInstance fx = _active[i];
                LightDefinition light = fx.Def.Light;

                if (light == null || fx.LightIntensity <= 0f || IsCut(fx.Position.Z, fx.ObjectZ, ObjectTop(fx)) || (_hiddenLights.Count != 0 && _hiddenLights.Contains(fx.Def.Id)))
                {
                    continue;
                }

                AtlasRegion region = light.Region.Width > 0 ? light.Region : defaultRegion;
                Vector3 pos = fx.Position;
                float z = pos.Z + light.Z;
                // Under a floor or roof, drawn or not, the light still lights what is below it.
                float ceiling = CeilingOf(fx.CoverZ, pos.X, pos.Y, z);
                LightFlame flame = light.FlameWidth > 0f ? Dance(light, fx.Time * light.FlameSpeed + fx.Seed) : default;
                AddLight(ref count, pos.X, pos.Y, z, light.Radius, light.Color, fx.LightIntensity * multiplier, region, ceiling: ceiling, flame: flame);

                // Indoors a second, wider and dimmer pool fills the room (walls keep it in). Indoors
                // is judged from the floor under the light: a flame up near the ceiling has little
                // room left above it.
                float interiorRadius = InteriorRadius(light, config);

                if (interiorRadius > 0f && Indoors != null && Indoors(pos.X, pos.Y, FloorUnder(pos.X, pos.Y, z)))
                {
                    float share = light.InteriorIntensity >= 0f ? light.InteriorIntensity : config.InteriorIntensity;
                    AddLight(ref count, pos.X, pos.Y, z, interiorRadius, light.Color, fx.LightIntensity * share * multiplier, defaultRegion, interior: true, ceiling: ceiling, flame: flame);
                }
            }

            ParticlePool p = _pool;

            if (p != null)
            {
                EmitterDefinition[] slots = _library.Slots;
                bool[] hidden = HiddenSlots();

                for (int i = 0; i < p.Count && count < _lights.Length; i++)
                {
                    if ((p.Flags[i] & ParticlePool.FLAG_LIGHT) == 0 || (hidden != null && hidden[p.Slot[i]]))
                    {
                        continue;
                    }

                    EmitterDefinition def = slots[p.Slot[i]];
                    ParticleLightDefinition pl = def.Light;

                    if (pl == null || IsCut(p.Z[i], p.ObjectZ[i], p.ObjectTop[i]) && def.Shape != SpawnShape.View)
                    {
                        continue;
                    }

                    float t = p.Age[i] / p.Life[i];
                    Color c = def.Color.Sample(t);
                    float a = c.A * (1f / 255f) * def.AlphaOverLife.Sample(t);

                    if (a <= 0.01f)
                    {
                        continue;
                    }

                    Vector3 color = pl.UseParticleColor ? c.ToVector3() : pl.Color;
                    AddLight(ref count, p.X[i], p.Y[i], p.Z[i], pl.Radius, color, pl.Intensity * a * multiplier, defaultRegion, ceiling: CeilingOf(p.Cover[i], p.X[i], p.Y[i], p.Z[i]));
                }
            }

            return new ReadOnlySpan<ParticleInstance>(_lights, 0, count);
        }

        /// <summary>The radius in tiles of a light's second pool indoors, 0 for none.</summary>
        internal static float InteriorRadius(LightDefinition light, ParticleConfig config) =>
            light.InteriorRadius >= 0f ? light.InteriorRadius : light.Radius * config.InteriorScale;

        /// <summary>The ceiling of a light at (x, y, z) with something at <paramref name="cover"/> over it (float.MaxValue for none).</summary>
        private float CeilingOf(float cover, float x, float y, float z) =>
            cover < CutZ || cover == float.MaxValue ? cover : Materials.TileGrid.HiddenCeiling(cover, FloorUnder(x, y, z));

        /// <summary>The top of the floor under world (x, y, z), or z when there is none.</summary>
        private float FloorUnder(float x, float y, float z)
        {
            float ground = _terrain == null ? ParticleTerrainConstants.NO_GROUND : _terrain.GetGroundZ(Tile(x), Tile(y), z);

            return ground > ParticleTerrainConstants.NO_GROUND + 1f ? ground : z;
        }

        private void AddLight(ref int count, float x, float y, float z, float radiusTiles, Vector3 color, float intensity, AtlasRegion region, bool interior = false, float ceiling = float.MaxValue, LightFlame flame = default)
        {
            if (region.Width <= 0 || intensity <= 0f || count >= _lights.Length)
            {
                return;
            }

            if (LandOver != null)
            {
                ceiling = Math.Min(ceiling, LandOver(x, y, z));
            }

            float scale = radiusTiles * TILE_PIXELS * 2f / region.Width;
            _lightPoints[count] = new LightPoint(x, y, z, radiusTiles * TILE_PIXELS, intensity, interior, ceiling, flame);
            _lightPointCount = count + 1;
            ref ParticleInstance inst = ref _lights[count++];
            // The pool of light lies on the ground under the light, as the client's own lights do,
            // not around the flame up in the air: a lantern lights the ground all round its bearer.
            float ground = _terrain == null ? ParticleTerrainConstants.NO_GROUND : _terrain.GetGroundZ(Tile(x), Tile(y), z);
            float poolZ = ground > ParticleTerrainConstants.NO_GROUND + 1f ? ground : z;

            inst.PosRot = new Vector4((x - y) * 22f, (x + y) * 22f - poolZ * 4f, 0f, 0f);
            inst.UV = new Short4(region.X, region.Y, region.Width, region.Height);
            inst.SizeFlags = new HalfVector4(scale, scale, ParticleInstance.FLAG_NONE, intensity);
            inst.Color = new Color(color.X, color.Y, color.Z, 1f);
        }

        // --------------------------------------------------------------------------------
        // Helpers
        // --------------------------------------------------------------------------------

        /// <summary>Tile index for a world coordinate (tile centres are at integers).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Tile(float v) => (int)MathF.Floor(v + 0.5f);

        /// <summary>Same depth convention as world sprites (View.CalculateDepthZ), placed just in front.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Depth(float x, float y, float z) => Tile(x) + Tile(y) + (127f + z) * 0.01f + 1f;

        /// <summary>World position at height <paramref name="z"/> that projects to the given absolute screen point.</summary>
        public static Vector3 ScreenToWorld(float screenX, float screenY, float z)
        {
            float a = screenX / 22f;            // x - y
            float b = (screenY + z * 4f) / 22f; // x + y

            return new Vector3((a + b) * 0.5f, (b - a) * 0.5f, z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private float NextFloat()
        {
            uint x = _rng;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rng = x;

            return (x >> 8) * (1f / 16777216f);
        }

        /// <summary>How a flame's light is at time <paramref name="t"/>: slow swings with a quicker flutter on them.</summary>
        private static LightFlame Dance(LightDefinition light, float t)
        {
            float Swing(float of) => (ValueNoise(t + of) * 0.7f + ValueNoise(t * 2.7f + of * 3f) * 0.3f) * 2f - 1f;

            return new LightFlame
            (
                Swing(17.3f) * light.FlameSway,
                Swing(41.9f) * light.FlameSway,
                new Vector3(Swing(73.1f), Swing(101.7f), Swing(139.3f) * 0.5f) * light.FlameRim,
                light.FlameWidth,
                light.FlameSway
            );
        }

        /// <summary>Smooth 1D value noise in 0..1.</summary>
        private static float ValueNoise(float t)
        {
            float i = MathF.Floor(t);
            float f = t - i;
            f = f * f * (3f - 2f * f);

            return Hash(i) + (Hash(i + 1f) - Hash(i)) * f;
        }

        private static float Hash(float n)
        {
            float s = MathF.Sin(n * 12.9898f) * 43758.5453f;

            return s - MathF.Floor(s);
        }
    }
}
