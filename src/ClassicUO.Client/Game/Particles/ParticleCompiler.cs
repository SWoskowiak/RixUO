// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using ClassicUO.Game.Particles.Data;
using ClassicUO.Renderer.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Turns the JSON files into runtime definitions. Pure and GPU-free so it can run on a
    /// background thread and be unit tested. Problems are collected, never thrown.
    /// </summary>
    internal static class ParticleCompiler
    {
        private const float DEG2RAD = MathF.PI / 180f;

        public static ParticleConfig CompileConfig(string json, List<string> errors)
        {
            var config = new ParticleConfig();

            if (string.IsNullOrWhiteSpace(json))
            {
                return config;
            }

            ParticleConfigFile file;

            try
            {
                file = JsonSerializer.Deserialize(json, ParticleJsonContext.Default.ParticleConfigFile);
            }
            catch (JsonException ex)
            {
                errors.Add($"config.json: {ex.Message}");

                return config;
            }

            if (file == null)
            {
                return config;
            }

            config.Enabled = file.Enabled;
            config.MaxParticles = Math.Clamp(file.MaxParticles, 256, 1 << 20);
            config.MaxLights = Math.Clamp(file.MaxLights, 16, 1 << 16);
            config.DaylightIntensity = Math.Clamp(file.DaylightIntensity, 0f, 4f);
            config.PixelSnap = file.PixelSnap;
            config.LightBands = Math.Clamp(file.LightBands, 0, 32);
            config.InteriorScale = Math.Clamp(file.InteriorScale, 0f, 8f);
            config.InteriorIntensity = Math.Clamp(file.InteriorIntensity, 0f, 2f);
            config.LogStats = file.LogStats;
            config.WeatherHeavyAt = Math.Clamp(file.WeatherHeavyAt, 0, 255);

            return config;
        }

        public static EffectDefinition CompileEffect(string fileId, string json, List<string> errors)
        {
            ParticleEffectFile file;

            try
            {
                file = JsonSerializer.Deserialize(json, ParticleJsonContext.Default.ParticleEffectFile);
            }
            catch (JsonException ex)
            {
                errors.Add($"{fileId}: {ex.Message}");

                return null;
            }

            if (file == null)
            {
                errors.Add($"{fileId}: file is empty");

                return null;
            }

            string ctx = fileId;
            var def = new EffectDefinition
            {
                Id = string.IsNullOrWhiteSpace(file.Id) ? fileId : file.Id.Trim(),
                Duration = file.Duration,
                Light = file.Light != null ? CompileLight(file.Light, $"{ctx}.light", errors) : null
            };

            if (file.Emitters != null)
            {
                var emitters = new List<EmitterDefinition>(file.Emitters.Count);

                for (int i = 0; i < file.Emitters.Count; i++)
                {
                    EmitterFile e = file.Emitters[i];

                    if (e == null)
                    {
                        continue;
                    }

                    emitters.Add(CompileEmitter(e, $"{ctx}.emitters[{i}]", i, errors));
                }

                def.Emitters = emitters.ToArray();
                LinkSubEmitters(file.Emitters, def.Emitters, ctx, errors);
            }

            foreach (EmitterDefinition e in def.Emitters)
            {
                def.IsWeather |= e.Shape == SpawnShape.View;
                e.Kind = EffectKinds.Of(def.Id);
            }

            return def;
        }

        /// <summary>Resolves each emitter's onHit name to a sibling, which then only spawns on hits.</summary>
        private static void LinkSubEmitters(List<EmitterFile> files, EmitterDefinition[] emitters, string ctx, List<string> errors)
        {
            // emitters skips null entries in files, so walk both in step.
            int d = 0;

            for (int i = 0; i < files.Count; i++)
            {
                EmitterFile file = files[i];

                if (file == null)
                {
                    continue;
                }

                EmitterDefinition parent = emitters[d++];
                string name = file.OnHit?.Emitter?.Trim();

                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                string where = $"{ctx}.emitters[{i}].onHit";
                EmitterDefinition child = Array.Find(emitters, e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

                if (child == null)
                {
                    errors.Add($"{where}: no emitter named '{name}' in this effect");

                    continue;
                }

                if (child == parent)
                {
                    errors.Add($"{where}: an emitter cannot spawn itself");

                    continue;
                }

                parent.OnHit = child;
                parent.OnHitChance = Math.Clamp(file.OnHit.Chance, 0f, 1f);
                child.IsSubEmitter = true;

                if (!parent.Collide)
                {
                    errors.Add($"{where}: '{parent.Name}' needs collision to hit the ground");
                }
            }

            foreach (EmitterDefinition e in emitters)
            {
                if (!e.IsSubEmitter)
                {
                    continue;
                }

                if (e.OnHit != null)
                {
                    // One level only, so hits can never chain into each other forever.
                    errors.Add($"{ctx}: '{e.Name}' is spawned on hits, so its own onHit is ignored");
                    e.OnHit = null;
                }

                if (e.Burst.Max <= 0f)
                {
                    errors.Add($"{ctx}: '{e.Name}' is spawned on hits but has no burst (particles per hit)");
                }
            }
        }

        public static HitTable CompileHits(string json, List<string> errors)
        {
            var table = new HitTable();

            if (string.IsNullOrWhiteSpace(json))
            {
                return table;
            }

            try
            {
                HitsFile file = JsonSerializer.Deserialize(json, ParticleJsonContext.Default.HitsFile);
                table.Default = Compile(file?.Default);

                foreach (HitFile f in file?.Hits ?? new List<HitFile>())
                {
                    foreach (int body in f?.Bodies ?? Array.Empty<int>())
                    {
                        table.ByBody[(ushort)body] = Compile(f);
                    }
                }
            }
            catch (JsonException ex)
            {
                errors.Add($"hits.json: {ex.Message}");
            }

            return table;

            HitDefinition Compile(HitFile f)
            {
                if (string.IsNullOrEmpty(f?.Effect))
                {
                    return null;
                }

                bool own = string.Equals(f.Color, "own", StringComparison.OrdinalIgnoreCase);

                return new HitDefinition
                {
                    Effect = f.Effect,
                    Own = own,
                    Colour = own || f.Color == null ? null : ParseColor(f.Color, $"hits.json '{f.Name}'", errors)
                };
            }
        }

        public static List<BindingDefinition> CompileBindings(string json, List<string> errors)
        {
            var result = new List<BindingDefinition>();

            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }

            ParticleBindingsFile file;

            try
            {
                file = JsonSerializer.Deserialize(json, ParticleJsonContext.Default.ParticleBindingsFile);
            }
            catch (JsonException ex)
            {
                errors.Add($"bindings.json: {ex.Message}");

                return result;
            }

            if (file?.Bindings == null)
            {
                return result;
            }

            for (int i = 0; i < file.Bindings.Count; i++)
            {
                BindingFile b = file.Bindings[i];

                if (b == null)
                {
                    continue;
                }

                string ctx = $"bindings[{i}]{(b.Name != null ? " (" + b.Name + ")" : "")}";
                var def = new BindingDefinition
                {
                    Name = b.Name,
                    Particle = b.Particle ?? -1,
                    Attach = NullIfEmpty(b.Attach),
                    Impact = NullIfEmpty(b.Impact),
                    Height = b.Height,
                    ImpactHeight = b.ImpactHeight,
                    HideSprite = b.HideSprite,
                    Type = ParseType(b.Type, ctx, errors)
                };

                if (!string.IsNullOrWhiteSpace(b.Sound))
                {
                    if (TryParseInt(b.Sound, out int sound) && sound >= 0 && sound <= ushort.MaxValue)
                    {
                        def.Sound = sound;
                    }
                    else
                    {
                        errors.Add($"{ctx}: sound '{b.Sound}' is not a number like 0x1F2");

                        continue;
                    }
                }

                if (!string.IsNullOrWhiteSpace(b.Buff))
                {
                    WarnUnused(b, ctx, errors, sound: true, caster: true, area: true, items: true);

                    if (CompileBuffBinding(def, b, ctx, errors))
                    {
                        def.Sound = -1;
                        result.Add(def);
                    }

                    continue;
                }

                if (b.Items != null && b.Items.Count != 0)
                {
                    if (CompileItemBinding(def, b, ctx, errors))
                    {
                        result.Add(def);
                    }

                    continue;
                }

                if (!string.IsNullOrWhiteSpace(b.Graphic))
                {
                    if (TryParseInt(b.Graphic, out int graphic) && graphic >= 0 && graphic <= ushort.MaxValue)
                    {
                        def.Graphic = graphic;
                    }
                    else
                    {
                        errors.Add($"{ctx}: graphic '{b.Graphic}' is not a number like 0x36D4");

                        continue;
                    }
                }

                if (b.Offset != null && b.Offset.Length >= 2)
                {
                    def.Offset = new Vector2(b.Offset[0], b.Offset[1]);
                }

                if (def.Particle < 0 && def.Graphic < 0)
                {
                    if (def.Sound >= 0)
                    {
                        if (CompileSoundBinding(def, b, ctx, errors))
                        {
                            result.Add(def);
                        }

                        continue;
                    }

                    errors.Add($"{ctx}: needs a 'particle', 'graphic', 'sound', 'buff' or 'items' to match");

                    continue;
                }

                WarnUnused(b, ctx, errors, caster: true, area: true);

                if (def.Attach == null && def.Impact == null)
                {
                    errors.Add($"{ctx}: needs an 'attach' or 'impact' effect");

                    continue;
                }

                result.Add(def);
            }

            return result;
        }

        /// <summary>
        /// A sound-only binding fires when its sound plays and plays the impact effect there, for
        /// spells that send no graphic (Recall, Earthquake). It can be limited to your own casts
        /// or others', and cover a square sized from your Magery.
        /// </summary>
        private static bool CompileSoundBinding(BindingDefinition def, BindingFile b, string ctx, List<string> errors)
        {
            if (def.Impact == null)
            {
                errors.Add($"{ctx}: a sound binding plays its 'impact' effect where the sound plays; it needs one");

                return false;
            }

            if (def.Attach != null)
            {
                errors.Add($"{ctx}: a sound binding only uses 'impact', so 'attach' is ignored");
                def.Attach = null;
            }

            def.Caster = (b.Caster ?? "").Trim().ToLowerInvariant() switch
            {
                "" or "any" => BindingCaster.Any,
                "self" => BindingCaster.Self,
                "others" => BindingCaster.Others,
                var other => Warn(errors, $"{ctx}.caster: unknown '{other}', using 'any' (use any, self or others)", BindingCaster.Any)
            };

            if (b.Area != null)
            {
                def.Area = new AreaDefinition { Base = MathF.Max(0f, b.Area.Base), PerMagery = MathF.Max(0f, b.Area.PerMagery) };

                if (def.Caster != BindingCaster.Self)
                {
                    errors.Add($"{ctx}.area: needs caster 'self' (only your own Magery is known), so it is ignored");
                    def.Area = null;
                }
            }

            return true;
        }

        /// <summary>An item binding keeps its attach effect on every ground item with one of its graphics.</summary>
        private static bool CompileItemBinding(BindingDefinition def, BindingFile b, string ctx, List<string> errors)
        {
            var items = new List<int>(b.Items.Count);

            foreach (string s in b.Items)
            {
                if (s != null && TryParseInt(s, out int g) && g >= 0 && g <= ushort.MaxValue)
                {
                    items.Add(g);
                }
                else
                {
                    errors.Add($"{ctx}.items: '{s}' is not a graphic like 0x398C");
                }
            }

            if (items.Count == 0)
            {
                return false;
            }

            def.Items = items.ToArray();
            def.Chimney = b.Chimney;
            def.Held = b.Held;

            if (def.Held && def.Chimney)
            {
                errors.Add($"{ctx}.chimney: a held item has no chimney, so it is ignored");
                def.Chimney = false;
            }

            if (b.Offset != null && b.Offset.Length >= 2)
            {
                def.Offset = new Vector2(b.Offset[0], b.Offset[1]);
            }

            WarnUnused(b, ctx, errors, sound: true, caster: true, area: true);
            def.Sound = -1;

            if (b.Particle != null || !string.IsNullOrWhiteSpace(b.Graphic))
            {
                errors.Add($"{ctx}: an item binding matches its items, so 'particle' and 'graphic' are ignored");
            }

            if (def.Impact != null)
            {
                errors.Add($"{ctx}: an item binding only uses 'attach', so 'impact' is ignored");
                def.Impact = null;
            }

            if (def.Attach == null)
            {
                errors.Add($"{ctx}: an item binding needs an 'attach' effect");

                return false;
            }

            return true;
        }

        private static void WarnUnused(BindingFile b, string ctx, List<string> errors, bool sound = false, bool caster = false, bool area = false, bool items = false)
        {
            if (sound && !string.IsNullOrWhiteSpace(b.Sound))
            {
                errors.Add($"{ctx}: 'sound' does not apply to this kind of binding and is ignored");
            }

            if (caster && !string.IsNullOrWhiteSpace(b.Caster))
            {
                errors.Add($"{ctx}: 'caster' only applies to sound-only bindings and is ignored");
            }

            if (area && b.Area != null)
            {
                errors.Add($"{ctx}: 'area' only applies to sound-only bindings and is ignored");
            }

            if (items && b.Items != null && b.Items.Count != 0)
            {
                errors.Add($"{ctx}: 'items' does not apply to this kind of binding and is ignored");
            }
        }

        /// <summary>
        /// A buff binding keeps its attach effect on the player while the buff is up. It matches
        /// by buff alone, so particle/graphic/type and the impact effect do not apply.
        /// </summary>
        private static bool CompileBuffBinding(BindingDefinition def, BindingFile b, string ctx, List<string> errors)
        {
            if (!TryParseBuff(b.Buff, out int buff))
            {
                errors.Add($"{ctx}: unknown buff '{b.Buff.Trim()}' (use a buff icon name like Bless, or its number)");

                return false;
            }

            def.Buff = buff;

            if (b.Offset != null && b.Offset.Length >= 2)
            {
                def.Offset = new Vector2(b.Offset[0], b.Offset[1]);
            }

            if (b.Particle != null || !string.IsNullOrWhiteSpace(b.Graphic))
            {
                errors.Add($"{ctx}: a buff binding matches the buff, so 'particle' and 'graphic' are ignored");
            }

            if (def.Impact != null)
            {
                errors.Add($"{ctx}: a buff binding only uses 'attach', so 'impact' is ignored");
                def.Impact = null;
            }

            if (def.Attach == null)
            {
                errors.Add($"{ctx}: a buff binding needs an 'attach' effect");

                return false;
            }

            return true;
        }

        /// <summary>A buff icon name (any case, e.g. "Bless") or its number (e.g. 1050 or 0x41A).</summary>
        public static bool TryParseBuff(string s, out int buff)
        {
            buff = -1;

            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }

            s = s.Trim();

            if (char.IsDigit(s[0]))
            {
                if (TryParseInt(s, out int n) && n >= 0 && n <= short.MaxValue)
                {
                    buff = n;

                    return true;
                }

                return false;
            }

            if (s.Contains(',') || !Enum.TryParse(s, ignoreCase: true, out ClassicUO.Game.Data.BuffIconType type) || !Enum.IsDefined(type))
            {
                return false;
            }

            buff = (int)type;

            return true;
        }

        private static LightDefinition CompileLight(LightFile l, string ctx, List<string> errors)
        {
            return new LightDefinition
            {
                Radius = MathF.Max(0.05f, l.Radius),
                Color = ParseColor(l.Color, ctx, errors).ToVector3(),
                Intensity = MathF.Max(0f, l.Intensity),
                Life = MathF.Max(0f, l.Life),
                IntensityOverLife = Curve(l.IntensityOverLife, $"{ctx}.intensityOverLife", errors),
                Flicker = Math.Clamp(l.Flicker, 0f, 1f),
                FlickerSpeed = MathF.Max(0f, l.FlickerSpeed),
                FlameWidth = l.Flame == null ? 0f : Math.Clamp(l.Flame.Softness, 0.05f, 2f),
                FlameSway = Math.Clamp(l.Flame?.Sway ?? 0f, 0f, 0.15f), // further, one on a wall would get into it
                FlameRim = Math.Clamp(l.Flame?.Rim ?? 0f, 0f, 0.5f),
                FlameSpeed = MathF.Max(0f, l.Flame?.Speed ?? 0f),
                FadeOut = MathF.Max(0f, l.FadeOut),
                FadeIn = MathF.Max(0f, l.FadeIn),
                Z = l.Z,
                Texture = NullIfEmpty(l.Texture),
                InteriorRadius = l.Interior?.Radius is float r ? Math.Clamp(r, 0f, 32f) : -1f,
                InteriorIntensity = l.Interior?.Intensity is float i ? Math.Clamp(i, 0f, 2f) : -1f
            };
        }

        private static EmitterDefinition CompileEmitter(EmitterFile e, string ctx, int index, List<string> errors)
        {
            var def = new EmitterDefinition
            {
                Name = string.IsNullOrWhiteSpace(e.Name) ? $"emitter{index}" : e.Name,
                Texture = string.IsNullOrWhiteSpace(e.Texture) ? "px2" : e.Texture.Trim(),
                Frames = Math.Clamp(e.Frames, 1, 256),
                Fps = MathF.Max(0f, e.Fps),
                Delay = MathF.Max(0f, e.Delay),
                Duration = e.Duration,
                Rate = MathF.Max(0f, e.Rate),
                RatePerTile = MathF.Max(0f, e.RatePerTile),
                Burst = Range(e.Burst, 0f, $"{ctx}.burst", errors),
                BurstEvery = BurstInterval(Range(e.BurstEvery, 0f, $"{ctx}.burstEvery", errors)),
                Life = Range(e.Life, 0.5f, $"{ctx}.life", errors),
                SpawnRadius = Range(e.Spawn?.Radius, 0f, $"{ctx}.spawn.radius", errors),
                SpawnZ = Range(e.Spawn?.Z, 0f, $"{ctx}.spawn.z", errors),
                SpawnAcross = MathF.Max(0f, e.Spawn?.Across ?? 0f),
                SpawnBehind = MathF.Max(0f, e.Spawn?.Behind ?? 0f),
                Speed = Range(e.Velocity?.Speed, 0f, $"{ctx}.velocity.speed", errors),
                AngleRadians = Scale(Range(e.Velocity?.Angle, 0f, $"{ctx}.velocity.angle", errors, 0f, 360f), DEG2RAD),
                Up = Range(e.Velocity?.Up, 0f, $"{ctx}.velocity.up", errors),
                Inherit = e.Velocity?.Inherit ?? 0f,
                Radial = e.Velocity?.Radial ?? false,
                OrbitRadians = Scale(Range(e.Velocity?.Orbit, 0f, $"{ctx}.velocity.orbit", errors), DEG2RAD),
                Gravity = e.Gravity,
                Drag = MathF.Max(0f, e.Drag),
                Turbulence = MathF.Max(0f, e.Turbulence),
                Flutter = Math.Clamp(e.Flutter, 0f, 4f),
                Size = Range(e.Size, 1f, $"{ctx}.size", errors),
                SizeOverLife = Curve(e.SizeOverLife, $"{ctx}.sizeOverLife", errors),
                RiseOverLife = e.RiseOverLife == null || e.RiseOverLife.Length == 0 ? null : Curve(e.RiseOverLife, $"{ctx}.riseOverLife", errors),
                RotationRadians = Scale(Range(e.Rotation, 0f, $"{ctx}.rotation", errors), DEG2RAD),
                Along = e.Along,
                Tint = e.Tint == null ? null : ParseColor(e.Tint, $"{ctx}.tint", errors),
                SpinRadians = Scale(Range(e.Spin, 0f, $"{ctx}.spin", errors), DEG2RAD),
                Color = Gradient(e.Color, e.ColorSteps, $"{ctx}.color", errors),
                AlphaOverLife = Curve(e.AlphaOverLife, $"{ctx}.alphaOverLife", errors),
                Brightness = MathF.Max(0f, e.Brightness),
                DepthBias = e.DepthBias
            };

            if (def.Life.Min <= 0f)
            {
                errors.Add($"{ctx}.life: must be greater than 0");
                def.Life = new FloatRange(MathF.Max(0.01f, def.Life.Min), MathF.Max(0.01f, def.Life.Max));
            }

            def.FrameMode = (e.FrameMode ?? "life").Trim().ToLowerInvariant() switch
            {
                "life" => FrameMode.Life,
                "fps" => FrameMode.Fps,
                "random" => FrameMode.Random,
                var other => Warn(errors, $"{ctx}.frameMode: unknown '{other}', using 'life'", FrameMode.Life)
            };

            def.Shape = (e.Spawn?.Shape ?? "point").Trim().ToLowerInvariant() switch
            {
                "point" or "" => SpawnShape.Point,
                "view" => SpawnShape.View,
                "area" => SpawnShape.Area,
                "edge" => SpawnShape.Edge,
                "tiles" => SpawnShape.Tiles,
                var other => Warn(errors, $"{ctx}.spawn.shape: unknown '{other}', using 'point' (use point, view, area, edge or tiles)", SpawnShape.Point)
            };

            def.Blend = (e.Blend ?? "additive").Trim().ToLowerInvariant() switch
            {
                "additive" or "add" => ParticleBlend.Additive,
                "alpha" or "normal" => ParticleBlend.Alpha,
                var other => Warn(errors, $"{ctx}.blend: unknown '{other}', using 'additive'", ParticleBlend.Additive)
            };

            def.Dither = (e.Fade ?? "smooth").Trim().ToLowerInvariant() switch
            {
                "smooth" => false,
                "dither" => true,
                var other => Warn(errors, $"{ctx}.fade: unknown '{other}', using 'smooth'", false)
            };

            if (e.Collision != null && e.Collision.Enabled)
            {
                def.Collide = true;
                def.Bounce = Math.Clamp(e.Collision.Bounce, 0f, 1f);
                def.Friction = Math.Clamp(e.Collision.Friction, 0f, 1f);
                def.RestSpeed = MathF.Max(0f, e.Collision.RestSpeed);
                def.CollideWalls = e.Collision.Walls;
                def.Stirs = Math.Clamp(e.Collision.Stirs, 0f, 4f);
                def.OnGround = (e.Collision.OnGround ?? "bounce").Trim().ToLowerInvariant() switch
                {
                    "bounce" => GroundMode.Bounce,
                    "die" => GroundMode.Die,
                    "stick" => GroundMode.Stick,
                    var other => Warn(errors, $"{ctx}.collision.onGround: unknown '{other}', using 'bounce'", GroundMode.Bounce)
                };
            }

            if (e.Light != null && e.Light.Chance > 0f)
            {
                def.Light = new ParticleLightDefinition
                {
                    Chance = Math.Clamp(e.Light.Chance, 0f, 1f),
                    Radius = MathF.Max(0.05f, e.Light.Radius),
                    Intensity = MathF.Max(0f, e.Light.Intensity),
                    UseParticleColor = string.IsNullOrWhiteSpace(e.Light.Color),
                    Color = string.IsNullOrWhiteSpace(e.Light.Color)
                        ? Vector3.One
                        : ParseColor(e.Light.Color, $"{ctx}.light.color", errors).ToVector3()
                };
            }

            if (def.Rate <= 0f && def.RatePerTile <= 0f && def.Burst.Max <= 0f)
            {
                errors.Add($"{ctx}: emits nothing (set rate, ratePerTile or burst)");
            }

            return def;
        }

        private static T Warn<T>(List<string> errors, string message, T fallback)
        {
            errors.Add(message);

            return fallback;
        }

        private static FloatRange Scale(FloatRange r, float s) => new FloatRange(r.Min * s, r.Max * s);

        // 0 bursts once; any repeat waits at least 0.01 s so a frame can't loop forever.
        private static FloatRange BurstInterval(FloatRange r) =>
            r.Max > 0f ? new FloatRange(MathF.Max(0.01f, r.Min), MathF.Max(0.01f, r.Max)) : default;

        private static FloatRange Range(float[] values, float fallback, string ctx, List<string> errors, float? fallbackMin = null, float? fallbackMax = null)
        {
            if (values == null || values.Length == 0)
            {
                return fallbackMin.HasValue ? new FloatRange(fallbackMin.Value, fallbackMax.Value) : FloatRange.Of(fallback);
            }

            if (values.Length > 2)
            {
                errors.Add($"{ctx}: expected [value] or [min, max], extra values ignored");
            }

            return values.Length == 1 ? FloatRange.Of(values[0]) : new FloatRange(values[0], values[1]);
        }

        private static CurveLut Curve(float[][] keys, string ctx, List<string> errors)
        {
            if (keys == null || keys.Length == 0)
            {
                return CurveLut.One;
            }

            var list = new List<Vector2>(keys.Length);

            foreach (float[] k in keys)
            {
                if (k == null || k.Length != 2)
                {
                    errors.Add($"{ctx}: each key must be [t, value]");

                    continue;
                }

                list.Add(new Vector2(Math.Clamp(k[0], 0f, 1f), k[1]));
            }

            return list.Count == 0 ? CurveLut.One : CurveLut.FromKeys(list.ToArray());
        }

        private static GradientLut Gradient(List<GradientKeyFile> keys, int steps, string ctx, List<string> errors)
        {
            if (keys == null || keys.Count == 0)
            {
                return GradientLut.White;
            }

            var list = new List<(float, Vector4)>(keys.Count);

            foreach (GradientKeyFile k in keys)
            {
                if (k == null)
                {
                    continue;
                }

                list.Add((Math.Clamp(k.T, 0f, 1f), ParseColor(k.C, ctx, errors).ToVector4()));
            }

            return GradientLut.FromKeys(list.ToArray(), Math.Clamp(steps, 0, GradientLut.SIZE));
        }

        private static BindingEffectType ParseType(string type, string ctx, List<string> errors)
        {
            return (type ?? "any").Trim().ToLowerInvariant() switch
            {
                "any" or "" => BindingEffectType.Any,
                "moving" => BindingEffectType.Moving,
                "fixed" => BindingEffectType.Fixed,
                "drag" => BindingEffectType.Drag,
                "lightning" => BindingEffectType.Lightning,
                var other => Warn(errors, $"{ctx}.type: unknown '{other}', using 'any'", BindingEffectType.Any)
            };
        }

        public static Color ParseColor(string s, string ctx, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return Color.White;
            }

            ReadOnlySpan<char> hex = s.AsSpan().Trim();

            if (hex.StartsWith("#"))
            {
                hex = hex.Slice(1);
            }

            if ((hex.Length == 6 || hex.Length == 8) && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
            {
                if (hex.Length == 6)
                {
                    return new Color((byte)(v >> 16), (byte)(v >> 8), (byte)v, (byte)255);
                }

                return new Color((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            }

            errors?.Add($"{ctx}: colour '{s}' should look like #rrggbb or #rrggbbaa");

            return Color.Magenta;
        }

        public static bool TryParseInt(string s, out int value)
        {
            s = s.Trim();

            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return int.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            }

            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static string NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }
}
