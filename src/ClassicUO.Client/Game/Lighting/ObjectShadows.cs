// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Lighting
{
    /// <summary>One shadow of a sprite: where its top falls and how dark it is.</summary>
    internal readonly struct ShadowCast
    {
        /// <summary>Screen offset of the shadow's top from the sprite's foot line, per pixel of sprite height.</summary>
        public readonly Vector2 Shear;

        /// <summary>0..1 of the full shadow darkness.</summary>
        public readonly float Opacity;

        /// <summary>
        /// Share of it that is the sun's, 0..1, to be left out pixel by pixel where a building's or
        /// tree's shadow lies already; 0 when those are not drawn.
        /// </summary>
        public readonly float Sun;

        public ShadowCast(Vector2 shear, float opacity, float sun = 0f)
        {
            Shear = shear;
            Opacity = opacity;
            Sun = sun;
        }
    }

    /// <summary>What the light around a spot makes of a shadow there.</summary>
    internal readonly struct ShadowSample
    {
        /// <summary>The one shadow cast: every light's, blended by strength.</summary>
        public readonly ShadowCast Cast;

        /// <summary>0..1: how lit the spot is (daylight, or the brightest light reaching it).</summary>
        public readonly float Light;

        public ShadowSample(ShadowCast cast, float light)
        {
            Cast = cast;
            Light = light;
        }
    }

    /// <summary>A character's shadow as drawn, easing toward where the light puts it.</summary>
    internal struct ShadowState
    {
        public Vector2 Shear;
        public float Opacity;
        public float Sun;
        public float Contact;
        public float Width;
        public uint Ticks;
        public uint WidthTicks;
    }

    /// <summary>
    /// The shadows of characters (and of trees and rocks, when asked for). Each has two:
    ///
    /// A contact shadow, a soft oval under the feet that grounds it. It is as dark as the spot is
    /// lit: full by day, lighter by a far lantern, none in the dark.
    ///
    /// A cast shadow, the sprite laid on the ground away from the light: from the sun by day
    /// (moving with the hour when it is known, none under a roof or where the shadow of a building or
    /// tree already lies, see SunShadows) and from the lights around at
    /// night (none through walls). Lights pull it their way by strength, so between two it falls
    /// in between, and between two opposite ones it fades out. It is darkest at the feet and
    /// fades and widens toward its tip, as a real shadow softens away from what casts it. A
    /// character's eases to a new light over a moment instead of jumping.
    ///
    /// The ground is drawn without foreshortening (a tile step is the same length on screen in every
    /// direction), so a ground direction (x, y) lies along ((x - y), (x + y)) on screen.
    /// </summary>
    internal sealed class ObjectShadows
    {
        public static ObjectShadows Instance { get; } = new ObjectShadows();

        /// <summary>The fixed shadow of the classic client: half the sprite's height, up and to the right (north).</summary>
        public static readonly Vector2 ClassicShear = new Vector2(0.5f, -0.5f);

        /// <summary>Hours the sun is up: it rises in the east and sets in the west (TimeOfDayLight's dawn and dusk).</summary>
        public const float SUNRISE = 6f, SUNSET = 20f;

        /// <summary>The world shader draws a shadow of opacity 1 this dark (its SHADOW mode).</summary>
        private const float SHADER_DARKNESS = 0.4f;

        private const float TILE_PIXELS = 22f * 1.41421356f; // a tile step on screen
        private const float CASTER_HEIGHT = 8f; // z above its tile where a light reaching an object is tested
        private const uint SNAP_AFTER_MS = 1000; // not drawn this long: take the new light at once
        private const int SOFT_COPIES = 4;

        // Past a character's own depth, for its shadows: over the ground it stands on (ground is
        // drawn half a row nearer than what stands there, ChunkMesh).
        private const float GROUND_DEPTH = 0.99f;
        private const float ROW_PIXELS = 22f;

        private static Texture2D _blob;

        private readonly List<ShapeLighting.SceneLight> _lights = new List<ShapeLighting.SceneLight>();
        private ShadowSettings _settings = new ShadowSettings();
        private ShadowCast _sun;
        private float _daylight;
        private bool _sunShaded;

        /// <summary>Share of a light reaching a point from another (walls in between), or null for all of it.</summary>
        public Func<Vector3, Vector3, float> Transmission { get; set; }

        /// <summary>Whether a floor or roof covers (x, y) above z: no sun reaches it. Null: nothing is covered.</summary>
        public Func<int, int, int, bool> Covered { get; set; }

        public bool Enabled => _settings.Enabled;

        public ShadowSettings Settings => _settings;

        /// <summary>
        /// Starts a frame. <paramref name="daylight"/> is 0 at night to 1 at full day; <paramref name="hours"/>
        /// the time of day if known (the sun then moves across the sky), else null (the classic direction).
        /// <paramref name="sunlight"/>: how much of the sun is out when buildings and trees cast shadows from it
        /// too, 0..1; characters' shadows then end where theirs begin. Null when they do not.
        /// <paramref name="clear"/>: how strong the sun's shadows are, 1 under a clear sky, less under clouds.
        /// </summary>
        public void BeginFrame(ShadowSettings settings, float daylight, float? hours, float? sunlight = null, float clear = 1f)
        {
            _settings = settings ?? new ShadowSettings();
            _lights.Clear();
            _daylight = Math.Clamp(daylight, 0f, 1f);
            _sunShaded = sunlight.HasValue;
            _sun = Sun(_settings, (sunlight ?? daylight) * clear, hours);
        }

        /// <summary>A light this frame at world (x, y, z) reaching <paramref name="radiusPixels"/> on screen.</summary>
        public void AddLight(float x, float y, float z, float radiusPixels, float intensity, float ceiling = float.MaxValue)
        {
            if (_settings.Enabled && intensity > 0f && radiusPixels > 0f)
            {
                _lights.Add(new ShapeLighting.SceneLight(new Vector3(x, y, z), radiusPixels, intensity, ceiling));
            }
        }

        /// <summary>The sun's shadow: away from the sun, by the hour when known.</summary>
        internal static ShadowCast Sun(ShadowSettings settings, float daylight, float? hours)
        {
            float opacity = Math.Clamp(daylight, 0f, 1f) * settings.SunOpacity;

            if (!settings.Enabled || opacity <= 0f)
            {
                return default;
            }

            if (hours == null)
            {
                return new ShadowCast(ClassicShear * (settings.SunLengthClassic / 0.70710678f), opacity);
            }

            // 0 at sunrise, 1 at sunset; the sun goes east, south, west.
            float t = (hours.Value - SUNRISE) / (SUNSET - SUNRISE);

            if (t <= 0f || t >= 1f)
            {
                return default;
            }

            float angle = MathF.PI * t;
            var toSun = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            float elevation = MathF.Sin(angle);
            float length = Math.Clamp(settings.SunLengthNoon / Math.Max(elevation, 0.05f), settings.SunLengthNoon, settings.SunLengthLow);

            return new ShadowCast(Screen(-toSun) * length, opacity);
        }

        /// <summary>
        /// The light at world <paramref name="at"/> (an object's tile, and z at its feet) and the one
        /// shadow it casts there.
        /// </summary>
        public ShadowSample Sample(Vector3 at)
        {
            if (!_settings.Enabled)
            {
                return default;
            }

            float light = _daylight;
            Vector2 sum = Vector2.Zero;
            float weights = 0f, lengths = 0f, strongest = 0f, sun = 0f;

            void Add(in ShadowCast cast)
            {
                sum += cast.Shear * cast.Opacity;
                weights += cast.Opacity;
                lengths += cast.Shear.Length() * cast.Opacity;
                strongest = Math.Max(strongest, cast.Opacity);
            }

            if (_sun.Opacity >= _settings.MinOpacity && (_sunShaded || Covered == null || !Covered((int)MathF.Round(at.X), (int)MathF.Round(at.Y), (int)MathF.Floor(at.Z))))
            {
                Add(_sun);
                sun = _sun.Opacity;
            }

            foreach (ShapeLighting.SceneLight l in _lights)
            {
                if (LightShadow(l, at, out ShadowCast cast, out float reaching))
                {
                    Add(cast);
                }

                light = Math.Max(light, reaching);
            }

            if (weights <= 0f)
            {
                return new ShadowSample(default, Math.Min(1f, light));
            }

            // Lights pulling opposite ways cancel: the shadow fades as much as their pulls do.
            Vector2 shear = sum / weights;
            float agreement = lengths > 0f ? sum.Length() / lengths : 0f;

            return new ShadowSample(new ShadowCast(shear, Math.Min(1f, strongest * agreement), _sunShaded ? sun / weights : 0f), Math.Min(1f, light));
        }

        /// <summary>
        /// A light's shadow at <paramref name="at"/>, and how strongly it reaches there
        /// (<paramref name="reaching"/>, also when it casts none: too faint, or right overhead).
        /// </summary>
        private bool LightShadow(in ShapeLighting.SceneLight light, Vector3 at, out ShadowCast cast, out float reaching)
        {
            cast = default;
            reaching = 0f;

            if (light.Above(at.Z))
            {
                return false;
            }

            var away = new Vector2(at.X - light.World.X, at.Y - light.World.Y);
            float tiles = away.Length();
            float reach = tiles * TILE_PIXELS / light.Radius;

            if (reach >= 1f)
            {
                return false;
            }

            float strength = light.Intensity * (1f - reach);

            if (Transmission != null && tiles >= 0.25f)
            {
                strength *= Transmission(light.World, new Vector3(at.X, at.Y, at.Z + CASTER_HEIGHT));
            }

            reaching = Math.Min(1f, strength);
            strength *= _settings.LightOpacity;

            // Too faint, or right under the light (no direction to fall in).
            if (tiles < 0.25f || strength < _settings.MinOpacity)
            {
                return false;
            }

            float length = Math.Clamp(_settings.LightLengthNear + tiles * _settings.LightLengthPerTile, _settings.LightLengthNear, _settings.LightLengthMax);
            cast = new ShadowCast(Screen(away / tiles) * length, Math.Min(1f, strength));

            return true;
        }

        /// <summary>
        /// Eases <paramref name="state"/> toward the shadow the light casts now, once per
        /// <paramref name="now"/> (ms). A state not drawn for a while takes it at once.
        /// </summary>
        internal static void Ease(ref ShadowState state, in ShadowCast cast, float contact, uint now, float seconds)
        {
            if (state.Ticks == now && now != 0)
            {
                return;
            }

            float k = Step(state.Ticks, now, seconds);
            state.Shear = Vector2.Lerp(state.Shear, cast.Shear, k);
            state.Opacity = MathHelper.Lerp(state.Opacity, cast.Opacity, k);
            state.Sun = MathHelper.Lerp(state.Sun, cast.Sun, k);
            state.Contact = MathHelper.Lerp(state.Contact, contact, k);
            state.Ticks = now;
        }

        /// <summary>Eases the contact shadow's width (sprite frames differ in width as a character moves).</summary>
        internal static void EaseWidth(ref ShadowState state, float width, uint now, float seconds)
        {
            if (state.WidthTicks == now && now != 0)
            {
                return;
            }

            state.Width = MathHelper.Lerp(state.Width, width, Step(state.WidthTicks, now, seconds));
            state.WidthTicks = now;
        }

        private static float Step(uint last, uint now, float seconds)
        {
            if (last == 0 || now - last > SNAP_AFTER_MS || seconds <= 0f)
            {
                return 1f;
            }

            return 1f - MathF.Exp(-(now - last) / (seconds * 1000f));
        }

        /// <summary>
        /// Draws the shadows of <paramref name="caster"/>'s sprite (see UltimaBatcher2D.DrawShadow),
        /// or the classic one when shadows do not follow the light or there is no caster.
        /// <paramref name="feet"/> is where a character stands on screen; <paramref name="contact"/>
        /// whether this sprite carries its contact shadow (a mount's does, not its rider's).
        /// </summary>
        public static void Draw(UltimaBatcher2D batcher, GameObject caster, Texture2D texture, Vector2 position, Rectangle uv, bool flip, float depth, Vector2 feet = default, bool contact = false)
        {
            ObjectShadows shadows = Instance;

            if (caster == null || !shadows.Enabled)
            {
                batcher.DrawShadow(texture, position, uv, flip, depth);

                return;
            }

            ShadowSettings settings = shadows._settings;

            if (caster is not Mobile mobile)
            {
                if (settings.Statics)
                {
                    ShadowSample sample = shadows.Sample(new Vector3(caster.X, caster.Y, caster.Z));
                    DrawCast(batcher, texture, position, uv, flip, depth, sample.Cast, settings, position.X + uv.Width * 0.5f);
                }

                return;
            }

            // A walking character is drawn between tiles.
            Vector3 at = new Vector3(mobile.X, mobile.Y, mobile.Z);
            float d = mobile.Offset.X / 22f;
            float s = mobile.Offset.Y / 22f;
            at.X += (s + d) * 0.5f;
            at.Y += (s - d) * 0.5f;

            depth += GROUND_DEPTH;
            ref ShadowState state = ref mobile.ShadowState;
            uint now = Time.Ticks;

            if (state.Ticks != now || now == 0)
            {
                ShadowSample sample = shadows.Sample(at);
                Ease(ref state, sample.Cast, sample.Light * settings.ContactOpacity, now, settings.Easing);
            }

            if (contact)
            {
                float width = mobile.IsHuman && !mobile.IsMounted
                    ? settings.ContactWidth
                    : Math.Clamp(uv.Width * settings.ContactScale, settings.ContactMin, settings.ContactMax);

                EaseWidth(ref state, width, now, settings.Easing * 2f);
                DrawContact(batcher, feet + new Vector2(0f, settings.ContactOffsetY), state.Width, state.Contact, depth, settings);
            }

            DrawCast(batcher, texture, position, uv, flip, depth, new ShadowCast(state.Shear, state.Opacity, state.Sun), settings, feet.X);
        }

        private static void DrawContact(UltimaBatcher2D batcher, Vector2 centre, float width, float opacity, float depth, ShadowSettings settings)
        {
            if (opacity < settings.MinOpacity || width < 1f)
            {
                return;
            }

            _blob ??= MakeBlob(batcher.GraphicsDevice);
            batcher.DrawShadowBlob(_blob, centre, new Vector2(width, width * settings.ContactAspect), Math.Min(1f, opacity), depth);
        }

        /// <summary>
        /// The sprite laid on the ground: darkest at the feet, fading toward its tip, and drawn a few
        /// times spread sideways toward the tip so its edges soften away from the feet. It is as wide
        /// as the sprite across the way it falls, turned about <paramref name="feetX"/>.
        /// </summary>
        private static void DrawCast(UltimaBatcher2D batcher, Texture2D texture, Vector2 position, Rectangle uv, bool flip, float depth, in ShadowCast cast, ShadowSettings settings, float feetX)
        {
            if (cast.Opacity < settings.MinOpacity)
            {
                return;
            }

            Vector2 tip = cast.Shear * uv.Height;
            float length = tip.Length();
            float spread = settings.Softness * length;
            int copies = spread >= 1f ? SOFT_COPIES : 1;

            float foot = Layer(cast.Opacity, copies);
            float end = Layer(cast.Opacity * settings.TipFade, copies);
            Vector2 side = length > 0f ? new Vector2(-tip.Y, tip.X) / length * spread : Vector2.Zero;

            Vector2 across = Across(tip);

            // Falling sideways or toward the viewer it lies on the rows of ground in front.
            float tipDepth = depth + Math.Max(0f, MathF.Abs(tip.X) + tip.Y) / ROW_PIXELS;

            for (int i = 0; i < copies; i++)
            {
                float t = copies == 1 ? 0f : (i / (copies - 1f)) * 2f - 1f;
                batcher.DrawShadow(texture, position, uv, flip, depth, cast.Shear, foot, end, side * t, cast.Sun, across, feetX, tipDepth);
            }
        }

        /// <summary>
        /// The way a shadow falling along <paramref name="tip"/> is wide on screen, unit length: across
        /// it, the sprite's left kept left. A shadow falling sideways would else be flat as a line.
        /// </summary>
        internal static Vector2 Across(Vector2 tip)
        {
            float length = tip.Length();

            if (length < 0.001f)
            {
                return Vector2.UnitX;
            }

            var across = new Vector2(-tip.Y, tip.X) / length;

            return across.X < 0f ? -across : across;
        }

        /// <summary>
        /// The opacity of each of <paramref name="copies"/> overlapping shadows that together are as
        /// dark as one of <paramref name="opacity"/>.
        /// </summary>
        internal static float Layer(float opacity, int copies)
        {
            float dark = Math.Clamp(opacity, 0f, 1f) * SHADER_DARKNESS;

            if (copies <= 1 || dark <= 0f)
            {
                return dark / SHADER_DARKNESS;
            }

            return (1f - MathF.Pow(1f - dark, 1f / copies)) / SHADER_DARKNESS;
        }

        /// <summary>A soft round shadow: dark in the middle, fading smoothly to nothing at its edge.</summary>
        private static Texture2D MakeBlob(GraphicsDevice device)
        {
            const int SIZE = 64;
            var pixels = new Color[SIZE * SIZE];

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    float dx = (x + 0.5f) / SIZE * 2f - 1f;
                    float dy = (y + 0.5f) / SIZE * 2f - 1f;
                    float r = MathF.Sqrt(dx * dx + dy * dy);
                    float a = r >= 1f ? 0f : 1f - r * r;
                    a *= a;
                    byte b = (byte)MathF.Round(a * 255f);
                    pixels[y * SIZE + x] = new Color(b, b, b, b);
                }
            }

            var texture = new Texture2D(device, SIZE, SIZE, false, SurfaceFormat.Color);
            texture.SetData(pixels);

            return texture;
        }

        /// <summary>A unit ground direction as a unit screen direction.</summary>
        internal static Vector2 Screen(Vector2 ground) => new Vector2(ground.X - ground.Y, ground.X + ground.Y) * 0.70710678f;
    }
}
