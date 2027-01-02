// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Renderer.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>Inclusive [Min, Max] range.</summary>
    internal readonly struct FloatRange
    {
        public readonly float Min, Max;

        public FloatRange(float min, float max)
        {
            Min = Math.Min(min, max);
            Max = Math.Max(min, max);
        }

        public static FloatRange Of(float v) => new FloatRange(v, v);

        public bool IsZero => Min == 0f && Max == 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Lerp(float t) => Min + (Max - Min) * t;
    }

    /// <summary>A curve baked into a fixed-size lookup table so sampling is O(1).</summary>
    internal sealed class CurveLut
    {
        public const int SIZE = 64;
        private const float SCALE = SIZE - 1;

        public readonly float[] Values = new float[SIZE];

        public static readonly CurveLut One = Constant(1f);

        public static CurveLut Constant(float v)
        {
            var lut = new CurveLut();
            Array.Fill(lut.Values, v);

            return lut;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Sample(float t)
        {
            int i = (int)(t * SCALE + 0.5f);

            if ((uint)i > SCALE)
            {
                i = i < 0 ? 0 : SIZE - 1;
            }

            return Values[i];
        }

        /// <summary>Keys are (t, value) pairs; t is clamped to 0..1 and sorted.</summary>
        public static CurveLut FromKeys(ReadOnlySpan<Vector2> keys)
        {
            if (keys.IsEmpty)
            {
                return One;
            }

            var sorted = keys.ToArray();
            Array.Sort(sorted, (a, b) => a.X.CompareTo(b.X));

            var lut = new CurveLut();

            for (int i = 0; i < SIZE; i++)
            {
                float t = i / SCALE;
                lut.Values[i] = Evaluate(sorted, t);
            }

            return lut;
        }

        private static float Evaluate(Vector2[] keys, float t)
        {
            if (t <= keys[0].X)
            {
                return keys[0].Y;
            }

            for (int i = 1; i < keys.Length; i++)
            {
                if (t <= keys[i].X)
                {
                    Vector2 a = keys[i - 1];
                    Vector2 b = keys[i];
                    float span = b.X - a.X;
                    float f = span <= 0f ? 1f : (t - a.X) / span;

                    return a.Y + (b.Y - a.Y) * f;
                }
            }

            return keys[keys.Length - 1].Y;
        }
    }

    /// <summary>A colour gradient baked into a lookup table, optionally quantised into steps.</summary>
    internal sealed class GradientLut
    {
        public const int SIZE = 64;
        private const float SCALE = SIZE - 1;

        public readonly Color[] Values = new Color[SIZE];

        public static readonly GradientLut White = Solid(Color.White);

        public static GradientLut Solid(Color c)
        {
            var lut = new GradientLut();
            Array.Fill(lut.Values, c);

            return lut;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Color Sample(float t)
        {
            int i = (int)(t * SCALE + 0.5f);

            if ((uint)i > SCALE)
            {
                i = i < 0 ? 0 : SIZE - 1;
            }

            return Values[i];
        }

        public static GradientLut FromKeys(ReadOnlySpan<(float t, Vector4 c)> keys, int steps)
        {
            if (keys.IsEmpty)
            {
                return White;
            }

            var sorted = keys.ToArray();
            Array.Sort(sorted, (a, b) => a.t.CompareTo(b.t));

            var lut = new GradientLut();

            for (int i = 0; i < SIZE; i++)
            {
                float t = i / SCALE;

                if (steps > 1)
                {
                    // Posterise the lifetime so colours change in discrete, palette-like steps.
                    t = MathF.Min(MathF.Floor(t * steps) / (steps - 1), 1f);
                }

                lut.Values[i] = new Color(Evaluate(sorted, t));
            }

            return lut;
        }

        private static Vector4 Evaluate((float t, Vector4 c)[] keys, float t)
        {
            if (t <= keys[0].t)
            {
                return keys[0].c;
            }

            for (int i = 1; i < keys.Length; i++)
            {
                if (t <= keys[i].t)
                {
                    var a = keys[i - 1];
                    var b = keys[i];
                    float span = b.t - a.t;
                    float f = span <= 0f ? 1f : (t - a.t) / span;

                    return Vector4.Lerp(a.c, b.c, f);
                }
            }

            return keys[keys.Length - 1].c;
        }
    }

    internal enum FrameMode : byte
    {
        Life,
        Fps,
        Random
    }

    internal enum SpawnShape : byte
    {
        /// <summary>Around the effect position.</summary>
        Point,

        /// <summary>Anywhere in the visible world, at a height above the effect (weather).</summary>
        View,

        /// <summary>Anywhere in the square of tiles the effect covers (its area; e.g. Earthquake).</summary>
        Area,

        /// <summary>Along the edge of that square, to mark its boundary.</summary>
        Edge,

        /// <summary>On the middle of each tile of that square, standing on that tile's own ground.</summary>
        Tiles
    }

    internal enum GroundMode : byte
    {
        Bounce,
        Die,
        Stick
    }

    /// <summary>A rectangle in the particle atlas.</summary>
    internal struct AtlasRegion
    {
        public short X, Y, Width, Height;
    }

    internal sealed class LightDefinition
    {
        public float Radius;
        public Vector3 Color;
        public float Intensity;
        public float Life;
        public CurveLut IntensityOverLife = CurveLut.One;
        public float Flicker;
        public float FlickerSpeed;

        /// <summary>A flame's light (<see cref="Data.FlameFile"/>): how wide it is, 0 for none.</summary>
        public float FlameWidth, FlameSway, FlameRim, FlameSpeed;
        public float FadeOut;
        public float FadeIn;
        public float Z;
        public string Texture;

        /// <summary>Indoors: the second pool's radius in tiles (0 none) and share of intensity; below 0 uses the config's.</summary>
        public float InteriorRadius = -1f;
        public float InteriorIntensity = -1f;

        /// <summary>Atlas region of <see cref="Texture"/>; empty means the built-in light.</summary>
        public AtlasRegion Region;
    }

    internal sealed class ParticleLightDefinition
    {
        public float Chance;
        public float Radius;
        public float Intensity;
        public bool UseParticleColor;
        public Vector3 Color;
    }

    /// <summary>
    /// Compiled emitter. Live particles hold a slot index that points at one of these, so a
    /// hot reload that replaces the object immediately changes how existing particles look.
    /// </summary>
    internal sealed class EmitterDefinition
    {
        public string Name;
        public string Texture;
        public int Frames = 1;
        public FrameMode FrameMode;
        public float Fps;
        public ParticleBlend Blend;
        public bool Dither;

        public float Delay;
        public float Duration;
        public float Rate;
        public float RatePerTile;
        public FloatRange Burst;
        public FloatRange BurstEvery;

        public FloatRange Life;
        public SpawnShape Shape;
        public FloatRange SpawnRadius;
        public FloatRange SpawnZ;
        public float SpawnAcross;
        public float SpawnBehind;

        public FloatRange Speed;
        public FloatRange AngleRadians;
        public FloatRange Up;
        public float Inherit;
        public bool Radial;
        public FloatRange OrbitRadians;
        public bool Orbits => !OrbitRadians.IsZero;

        public float Gravity;
        public float Drag;
        public float Turbulence;

        /// <summary>How far it swings to either side as it falls, in tiles: a leaf. Its frames are then its turns in the air.</summary>
        public float Flutter;

        public FloatRange Size;
        public CurveLut SizeOverLife = CurveLut.One;

        /// <summary>Share of the texture out of the ground, its bottom edge fixed; null always shows all of it.</summary>
        public CurveLut RiseOverLife;
        public FloatRange RotationRadians;

        /// <summary>The rotation counts from the way it flies as it starts.</summary>
        public bool Along;

        /// <summary>Multiplies its colour, unless the game gives it another; null for neither.</summary>
        public Color? Tint;
        public FloatRange SpinRadians;
        public GradientLut Color = GradientLut.White;
        public CurveLut AlphaOverLife = CurveLut.One;
        public float Brightness = 1f;

        public bool Collide;
        public float Bounce;
        public float Friction;
        public GroundMode OnGround;
        public float RestSpeed;
        public bool CollideWalls;

        /// <summary>How easily whoever walks by stirs it where it lies; 0 for not at all.</summary>
        public float Stirs;

        public ParticleLightDefinition Light;
        public float DepthBias;

        /// <summary>Emitter of the same effect spawned where a particle touches the ground.</summary>
        public EmitterDefinition OnHit;
        public float OnHitChance;

        /// <summary>True when another emitter's <see cref="OnHit"/> names this one: it only spawns on hits.</summary>
        public bool IsSubEmitter;

        /// <summary>Atlas frames; filled in when the atlas is built.</summary>
        public AtlasRegion[] Regions = Array.Empty<AtlasRegion>();

        /// <summary>What the effect it belongs to is for.</summary>
        public EffectKind Kind;

        /// <summary>Where it lies, people stand over it: leaves, and what blows knock off.</summary>
        public bool Underfoot => Stirs > 0f || Kind == EffectKind.Combat;

        /// <summary>Global slot this emitter occupies; assigned by the library.</summary>
        public int Slot;
    }

    internal sealed class EffectDefinition
    {
        public string Id;
        public float Duration;
        public LightDefinition Light;
        public EmitterDefinition[] Emitters = Array.Empty<EmitterDefinition>();

        /// <summary>True when an emitter spawns across the view (weather); such effects run attached to the player.</summary>
        public bool IsWeather;
    }

    internal enum BindingEffectType : byte
    {
        Any,
        Moving,
        Fixed,
        Drag,
        Lightning
    }

    internal sealed class BindingDefinition
    {
        public string Name;
        public int Particle = -1;
        public int Graphic = -1;
        public BindingEffectType Type;
        public string Attach;
        public string Impact;
        public float Height;
        public float ImpactHeight;
        public Vector2 Offset;
        public bool HideSprite;

        /// <summary>The buff (a BuffIconType value) whose effect this binding shows on the player, or -1.</summary>
        public int Buff = -1;

        public bool IsBuff => Buff >= 0;

        /// <summary>Sound that must play at the effect (or that fires a sound-only binding), or -1.</summary>
        public int Sound = -1;

        /// <summary>Fires on a sound alone (no particle or graphic): plays Impact where the sound plays.</summary>
        public bool IsSoundOnly => Sound >= 0 && Particle < 0 && Graphic < 0 && !IsBuff && !IsItem;

        public BindingCaster Caster;

        /// <summary>Square area from the caster's Magery (sound-only bindings cast by you), or null.</summary>
        public AreaDefinition Area;

        /// <summary>Item graphics whose ground items carry the attach effect, or null.</summary>
        public int[] Items;

        /// <summary>An item binding on a chimney top (see BindingFile.Chimney).</summary>
        public bool Chimney;

        /// <summary>An item binding on the item while a character holds it (see BindingFile.Held).</summary>
        public bool Held;

        public bool IsItem => Items != null && Items.Length != 0;
    }

    internal enum BindingCaster : byte
    {
        Any,
        Self,
        Others
    }

    internal sealed class AreaDefinition
    {
        public float Base;
        public float PerMagery;

        /// <summary>Half-size in tiles for this Magery: Base + whole tiles of Magery / PerMagery.</summary>
        public float Tiles(float magery)
        {
            return Base + (PerMagery > 0f ? MathF.Floor(magery / PerMagery) : 0f);
        }
    }

    internal sealed class ParticleConfig
    {
        public bool Enabled = true;
        public int MaxParticles = 65536;
        public int MaxLights = 2048;
        public float DaylightIntensity = 0.35f;
        public float InteriorScale = 2f;
        public float InteriorIntensity = 0.35f;
        public bool PixelSnap = true;
        public int LightBands;
        public bool LogStats;
        public int WeatherHeavyAt = 40;
    }
}
