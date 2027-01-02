// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Particles.Data
{
    // ------------------------------------------------------------------------------------
    // On-disk JSON model for Data/Particles. These classes are plain DTOs: they are parsed,
    // validated and then compiled into the runtime types in ParticleDefinitions.cs.
    //
    // Units:
    //   x / y distances and speeds: tiles, tiles per second
    //   z distances and speeds:     UO z units (4 screen pixels), z per second
    //   times:                       seconds
    //   ranges:                      [value] or [min, max]
    //   curves:                      [[t, value], ...] with t in 0..1 over the particle's life
    //   colours:                     "#rrggbb" or "#rrggbbaa"
    // ------------------------------------------------------------------------------------

    internal sealed class ParticleConfigFile
    {
        public bool Enabled { get; set; } = true;
        public int MaxParticles { get; set; } = 65536;
        public int MaxLights { get; set; } = 2048;

        /// <summary>Multiplier for dynamic lights while the world is not dark (0 disables daytime lighting).</summary>
        public float DaylightIntensity { get; set; } = 0.35f;

        /// <summary>Snap unrotated particles to whole art pixels.</summary>
        public bool PixelSnap { get; set; } = true;

        /// <summary>Number of light bands in the built-in "light" texture; 0 is a smooth falloff.</summary>
        public int LightBands { get; set; } = 0;

        /// <summary>
        /// Indoors (under a floor or roof) a light also casts a second, wider and dimmer pool that
        /// fills its room; walls keep it in. For lights that do not set their own "interior": the
        /// second radius as a multiple of the light's, and its intensity as a share of the light's.
        /// The client's own lights (lamps, candles, braziers) use these too. Scale 0 turns it off.
        /// </summary>
        public float InteriorScale { get; set; } = 2f;
        public float InteriorIntensity { get; set; } = 0.35f;

        /// <summary>Write particle/light counts to the log every few seconds.</summary>
        public bool LogStats { get; set; }

        /// <summary>Server rain/snow at or above this density (0-70) uses the heavy weather effect.</summary>
        public int WeatherHeavyAt { get; set; } = 40;
    }

    internal sealed class ParticleEffectFile
    {
        /// <summary>Optional; defaults to the file name without extension.</summary>
        public string Id { get; set; }

        /// <summary>Free text for people editing the effect (shown in the particle editor); not used by the game.</summary>
        public string Description { get; set; }

        /// <summary>How long emitters run when the effect is played (not attached). -1 runs until stopped.</summary>
        public float Duration { get; set; } = 0.1f;

        public LightFile Light { get; set; }
        public List<EmitterFile> Emitters { get; set; }
    }

    internal sealed class LightFile
    {
        public float Radius { get; set; } = 3f;
        public string Color { get; set; } = "#ffffff";
        public float Intensity { get; set; } = 1f;

        /// <summary>Seconds. 0 means the light lives as long as the effect is active.</summary>
        public float Life { get; set; }

        /// <summary>Intensity multiplier over <see cref="Life"/>.</summary>
        public float[][] IntensityOverLife { get; set; }

        /// <summary>Random flicker amplitude, 0..1.</summary>
        public float Flicker { get; set; }
        public float FlickerSpeed { get; set; } = 10f;

        /// <summary>Seconds to fade out after the effect stops.</summary>
        public float FadeOut { get; set; } = 0.15f;

        /// <summary>Seconds to fade in when the effect starts.</summary>
        public float FadeIn { get; set; }

        /// <summary>The light of an open flame: it dances, and its shadows are soft. Unset: a steady lamp's.</summary>
        public FlameFile Flame { get; set; }

        /// <summary>Indoors, a second wider and dimmer pool; unset uses the config's interiorScale and interiorIntensity.</summary>
        public InteriorLightFile Interior { get; set; }

        /// <summary>Z offset of the light from the effect position (negative puts it on the ground).</summary>
        public float Z { get; set; }

        /// <summary>Optional texture; defaults to the built-in "light".</summary>
        public string Texture { get; set; }
    }

    internal sealed class EmitterFile
    {
        public string Name { get; set; }
        public string Texture { get; set; } = "px2";

        /// <summary>Number of frames laid out horizontally in the texture.</summary>
        public int Frames { get; set; } = 1;

        /// <summary>"life" (spread frames over the lifetime), "fps", or "random".</summary>
        public string FrameMode { get; set; } = "life";
        public float Fps { get; set; } = 10f;

        /// <summary>"additive" or "alpha".</summary>
        public string Blend { get; set; } = "additive";

        /// <summary>"smooth" or "dither".</summary>
        public string Fade { get; set; } = "smooth";

        public float Delay { get; set; }

        /// <summary>-1 uses the effect's duration.</summary>
        public float Duration { get; set; } = -1f;

        /// <summary>Particles per second.</summary>
        public float Rate { get; set; }

        /// <summary>Particles per tile the effect moves; keeps trails gap-free at any speed or frame rate.</summary>
        public float RatePerTile { get; set; }

        /// <summary>Particles emitted once when the emitter starts.</summary>
        public float[] Burst { get; set; }

        /// <summary>
        /// When above 0, the burst repeats every this many seconds while the emitter runs (pulses,
        /// ripples). Each burst spawns where the effect was at that moment. A number, or [min, max]
        /// for a random wait before each repeat, so copies of one effect don't pulse in step.
        /// </summary>
        [JsonConverter(typeof(NumberOrRangeConverter))]
        public float[] BurstEvery { get; set; }

        public float[] Life { get; set; } = { 0.5f };
        public SpawnFile Spawn { get; set; }
        public VelocityFile Velocity { get; set; }

        /// <summary>z per second squared; positive pulls down, negative makes particles rise.</summary>
        public float Gravity { get; set; }

        /// <summary>Velocity damping per second.</summary>
        public float Drag { get; set; }

        /// <summary>Random acceleration in tiles per second squared.</summary>
        public float Turbulence { get; set; }

        /// <summary>How far it swings to either side as it falls, in tiles (44 pixels), as a leaf does.</summary>
        public float Flutter { get; set; }

        public float[] Size { get; set; } = { 1f };
        public float[][] SizeOverLife { get; set; }

        /// <summary>
        /// How much of the texture stands out of the ground over the lifetime, 0..1, with its bottom
        /// edge kept in place: things that push up out of the ground and sink back.
        /// </summary>
        public float[][] RiseOverLife { get; set; }

        /// <summary>Degrees.</summary>
        public float[] Rotation { get; set; }

        /// <summary>When true, the rotation counts from the way the particle flies on screen as it starts.</summary>
        public bool Along { get; set; }

        /// <summary>Multiplies the colour. Where the game has a colour of its own (see hits.json) that takes its place.</summary>
        public string Tint { get; set; }

        /// <summary>Degrees per second.</summary>
        public float[] Spin { get; set; }

        public List<GradientKeyFile> Color { get; set; }

        /// <summary>Quantise the colour gradient into this many steps; 0 is smooth.</summary>
        public int ColorSteps { get; set; }

        public float[][] AlphaOverLife { get; set; }

        public float Brightness { get; set; } = 1f;

        public CollisionFile Collision { get; set; }
        public ParticleLightFile Light { get; set; }

        /// <summary>Added to the computed depth; positive draws in front of more of the world.</summary>
        public float DepthBias { get; set; }

        /// <summary>Spawns another emitter of this effect where a particle touches the ground.</summary>
        public OnHitFile OnHit { get; set; }
    }

    internal sealed class SpawnFile
    {
        /// <summary>
        /// "point" (default): around the effect position.
        /// "view": anywhere on screen, <see cref="Z"/> above the effect's height (weather).
        /// For "view", rate and burst are per 1280x720 pixels of visible world and scale with it.
        /// </summary>
        public string Shape { get; set; }

        /// <summary>Tiles from the effect position.</summary>
        public float[] Radius { get; set; }

        /// <summary>Z offset.</summary>
        public float[] Z { get; set; }

        /// <summary>
        /// Screen pixels: when above 0, particles spawn at the two ends of a line this far either
        /// side of the effect, square to the way it moves (the tips of a flying sprite drawn across
        /// its path). The orbit turns the opposite way at each end, like wingtip vortices.
        /// </summary>
        public float Across { get; set; }

        /// <summary>
        /// Screen pixels: particles spawn this far back along the way the effect moves, so a trail
        /// starts at the end of a flying sprite (an arrow's feathers) rather than over its middle.
        /// </summary>
        public float Behind { get; set; }
    }

    internal sealed class OnHitFile
    {
        /// <summary>Name of another emitter in the same effect. It then only spawns on hits, burst particles per hit.</summary>
        public string Emitter { get; set; }

        /// <summary>0..1 chance that a hit spawns anything.</summary>
        public float Chance { get; set; } = 1f;
    }

    internal sealed class VelocityFile
    {
        /// <summary>Horizontal speed in tiles per second.</summary>
        public float[] Speed { get; set; }

        /// <summary>Horizontal direction in degrees on screen: 0 = right, 90 = down.</summary>
        public float[] Angle { get; set; }

        /// <summary>Vertical speed in z per second.</summary>
        public float[] Up { get; set; }

        /// <summary>Fraction of the effect's own velocity that particles inherit.</summary>
        public float Inherit { get; set; }

        /// <summary>When true, horizontal velocity points away from the spawn centre.</summary>
        public bool Radial { get; set; }

        /// <summary>
        /// Turn around the spawn centre in degrees per second (positive is clockwise on
        /// screen). With radial speed the particles spiral out, or in with a negative speed.
        /// </summary>
        public float[] Orbit { get; set; }
    }

    internal sealed class CollisionFile
    {
        public bool Enabled { get; set; } = true;

        /// <summary>0..1 fraction of vertical speed kept on a bounce.</summary>
        public float Bounce { get; set; } = 0.3f;

        /// <summary>0..1 fraction of horizontal speed lost per bounce.</summary>
        public float Friction { get; set; } = 0.4f;

        /// <summary>"bounce" (then rest), "die", or "stick" (rest on first contact).</summary>
        public string OnGround { get; set; } = "bounce";

        /// <summary>How easily whoever walks by stirs what lies on the ground: 0 not at all, 1 a leaf.</summary>
        public float Stirs { get; set; }

        /// <summary>Particles slower than this (z/s) stop bouncing and rest.</summary>
        public float RestSpeed { get; set; } = 6f;

        /// <summary>Bounce off walls and other blocking statics.</summary>
        public bool Walls { get; set; } = true;
    }

    internal sealed class FlameFile
    {
        /// <summary>How wide the flame is taken to be, in tiles: the wider, the softer the edges of shadows. Up to 2.</summary>
        public float Softness { get; set; } = 1f;

        /// <summary>How far it sways, in tiles, and the edges of shadows with it. Up to 0.15.</summary>
        public float Sway { get; set; } = 0.05f;

        /// <summary>How much the rim of its light wavers, as a share of the radius; the middle stays steady. Up to 0.5.</summary>
        public float Rim { get; set; } = 0.1f;

        /// <summary>How fast it does both.</summary>
        public float Speed { get; set; } = 3f;
    }

    internal sealed class InteriorLightFile
    {
        /// <summary>Tiles; 0 casts no second pool. Unset: the light's radius times the config's interiorScale.</summary>
        public float? Radius { get; set; }

        /// <summary>Share of the light's intensity. Unset: the config's interiorIntensity.</summary>
        public float? Intensity { get; set; }
    }

    internal sealed class ParticleLightFile
    {
        /// <summary>0..1 fraction of particles that carry a light.</summary>
        public float Chance { get; set; } = 0.1f;

        /// <summary>Tiles.</summary>
        public float Radius { get; set; } = 0.75f;
        public float Intensity { get; set; } = 0.5f;

        /// <summary>Optional; defaults to the particle's current colour.</summary>
        public string Color { get; set; }
    }

    internal sealed class GradientKeyFile
    {
        public float T { get; set; }
        public string C { get; set; }
    }

    internal sealed class ParticleBindingsFile
    {
        public List<BindingFile> Bindings { get; set; }
    }

    internal sealed class BindingFile
    {
        public string Name { get; set; }

        /// <summary>Match the 0xC7 particle effect number (e.g. 9502 for fireball).</summary>
        public int? Particle { get; set; }

        /// <summary>Match the effect graphic, e.g. "0x36D4".</summary>
        public string Graphic { get; set; }

        /// <summary>"moving", "fixed", "drag", "lightning" or "any".</summary>
        public string Type { get; set; } = "any";

        /// <summary>Effect attached to the game effect while it exists.</summary>
        public string Attach { get; set; }

        /// <summary>Effect played where a moving effect lands.</summary>
        public string Impact { get; set; }

        /// <summary>Height (z) of the attached effect above the ground under the sprite.</summary>
        public float Height { get; set; }

        /// <summary>Z of the impact effect above the target tile.</summary>
        public float ImpactHeight { get; set; } = 6f;

        /// <summary>Screen-pixel nudge applied to the sprite anchor.</summary>
        public float[] Offset { get; set; }

        /// <summary>Hide the original sprite and draw only the particle effect.</summary>
        public bool HideSprite { get; set; }

        /// <summary>
        /// Buff icon name (e.g. "Bless") or number: the attach effect stays on your character
        /// while the server shows that buff. Replaces particle/graphic matching.
        /// </summary>
        public string Buff { get; set; }

        /// <summary>
        /// Sound number (e.g. "0x1F2"). With a particle/graphic: the binding only matches when this
        /// sound plays at the effect (spells that share a graphic differ by sound). On its own:
        /// the binding fires when the sound plays, and plays <see cref="Impact"/> there.
        /// </summary>
        public string Sound { get; set; }

        /// <summary>For a sound-only binding: "any" (default), "self" (you cast it) or "others".</summary>
        public string Caster { get; set; }

        /// <summary>For a sound-only binding cast by you: the effect covers a square area sized from your Magery.</summary>
        public AreaFile Area { get; set; }

        /// <summary>Item graphics (e.g. "0x398C"): the attach effect stays on every such item on the ground.</summary>
        public List<string> Items { get; set; }

        /// <summary>
        /// For an item binding: the effect sits on the item's chimney (smoke out of the top). It runs only
        /// while the chimney top shows, not when a floor above cuts it off, and a roof or floor over the
        /// item does not hide it. An item can have one such binding besides its usual one.
        /// </summary>
        public bool Chimney { get; set; }

        /// <summary>
        /// For an item binding: the effect follows the item while a character holds it (a lit lantern
        /// in hand), at the character's feet raised by height and nudged by offset, instead of sitting
        /// on the item on the ground. Ground copies of the same graphics use the other bindings. An
        /// effect with a light replaces the client's light for the held item.
        /// </summary>
        public bool Held { get; set; }
    }

    internal sealed class AreaFile
    {
        /// <summary>Tiles from the centre to the edge before Magery: 1 for Earthquake.</summary>
        public float Base { get; set; }

        /// <summary>Magery points per extra tile: 15 for Earthquake (7 tiles at 100.0).</summary>
        public float PerMagery { get; set; }
    }

    // ------------------------------------------------------------------------------------
    // Particle editor link (.editor/ in the data folder). The editor writes command.json;
    // the client writes client.json so the editor can show that the game is connected and
    // what each command did. See ParticleEditorLink.
    // ------------------------------------------------------------------------------------

    internal sealed class EditorCommandFile
    {
        /// <summary>Increases with every command; the client runs each one once.</summary>
        public long Seq { get; set; }

        /// <summary>Unix time in milliseconds when the editor wrote the command.</summary>
        public long Time { get; set; }

        /// <summary>"play", "stop", "fire" or "hide".</summary>
        public string Action { get; set; }

        public string Effect { get; set; }
        public float? Height { get; set; }
        public string Binding { get; set; }
        public int? Tiles { get; set; }

        /// <summary>
        /// Emitters the editor hides, as "effectId/emitterName". Any command may carry it; when
        /// present it replaces what was hidden (with <see cref="HiddenLights"/>).
        /// </summary>
        public List<string> Hidden { get; set; }

        /// <summary>Effect ids whose light the editor hides.</summary>
        public List<string> HiddenLights { get; set; }
    }

    internal sealed class EditorAckFile
    {
        public long Seq { get; set; }
        public bool Ok { get; set; }
        public string Message { get; set; }
    }

    internal sealed class EditorStatusFile
    {
        public int Pid { get; set; }

        /// <summary>Unix time in milliseconds of this heartbeat.</summary>
        public long Time { get; set; }

        public bool InGame { get; set; }
        public string Player { get; set; }
        public int Version { get; set; }
        public int Effects { get; set; }
        public int Warnings { get; set; }
        public int Particles { get; set; }

        /// <summary>The player's current buffs as the server sent them (buff icon names), for buff bindings.</summary>
        public List<string> Buffs { get; set; }

        /// <summary>Buffs worked out from stat changes (Bless, Curse) on servers that send none.</summary>
        public List<string> DetectedBuffs { get; set; }

        public EditorAckFile Ack { get; set; }
    }

    /// <summary>Reads a plain number as [number] and an array as is; writes [n] back as n.</summary>
    internal sealed class NumberOrRangeConverter : JsonConverter<float[]>
    {
        public override float[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return null;

                case JsonTokenType.Number:
                    return new[] { reader.GetSingle() };

                case JsonTokenType.StartArray:
                    var values = new List<float>(2);

                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.Number)
                        {
                            throw new JsonException("expected a number or [min, max]");
                        }

                        values.Add(reader.GetSingle());
                    }

                    return values.ToArray();

                default:
                    throw new JsonException("expected a number or [min, max]");
            }
        }

        public override void Write(Utf8JsonWriter writer, float[] value, JsonSerializerOptions options)
        {
            if (value.Length == 1)
            {
                writer.WriteNumberValue(value[0]);

                return;
            }

            writer.WriteStartArray();

            foreach (float v in value)
            {
                writer.WriteNumberValue(v);
            }

            writer.WriteEndArray();
        }
    }

    /// <summary>hits.json: what creatures give off when they are struck.</summary>
    internal sealed class HitsFile
    {
        /// <summary>For every body that is in none of the lists.</summary>
        public HitFile Default { get; set; }

        public List<HitFile> Hits { get; set; }
    }

    internal sealed class HitFile
    {
        public string Name { get; set; }

        /// <summary>The body numbers, as in the client's Body.def.</summary>
        public int[] Bodies { get; set; }

        public string Effect { get; set; }

        /// <summary>A colour for the effect, "own" for the creature's, or none for the effect's.</summary>
        public string Color { get; set; }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true)]
    [JsonSerializable(typeof(ParticleConfigFile))]
    [JsonSerializable(typeof(ParticleEffectFile))]
    [JsonSerializable(typeof(ParticleBindingsFile))]
    [JsonSerializable(typeof(HitsFile))]
    [JsonSerializable(typeof(EditorCommandFile))]
    [JsonSerializable(typeof(EditorStatusFile))]
    internal sealed partial class ParticleJsonContext : JsonSerializerContext
    {
    }
}
