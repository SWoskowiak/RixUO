// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Tuning for shape lighting, read from Data/Lighting/shape-lighting.json and reloaded when the
    /// file changes: which graphics are shaded as round, and how strongly.
    /// </summary>
    internal sealed class ShapeLightingSettings
    {
        public bool Enabled { get; set; } = true;

        /// <summary>Brightness of the side turned away from a light (1 = unchanged).</summary>
        public float Shadow { get; set; } = 0.4f;

        /// <summary>Brightness of the side facing a light.</summary>
        public float Highlight { get; set; } = 1.5f;

        /// <summary>Shading steps from shadow to highlight; 0 is smooth. A few keep the hand-shaded look.</summary>
        public int Bands { get; set; } = 3;

        /// <summary>Height (z) above its tile that a classic light (a lamp, a lit torch) shines from.</summary>
        public float ClassicLightHeight { get; set; } = 8f;

        /// <summary>The same for a light a character carries (a torch), above their feet: chest height, over most window sills.</summary>
        public float CarriedLightHeight { get; set; } = 12f;

        public List<ShapeEntry> Shapes { get; set; } = new List<ShapeEntry>();

        /// <summary>Shadows of trees, rocks and characters, from the sun and the lights around them.</summary>
        public ShadowSettings Shadows { get; set; } = new ShadowSettings();

        /// <summary>How windows glow at night by the lights inside (see Game.Scenes.WindowGlow).</summary>
        public WindowGlowSettings Windows { get; set; } = new WindowGlowSettings();

        /// <summary>Lighting by the world's true shape (see Game.Scenes.GameScene's light map).</summary>
        public WorldLightSettings World { get; set; } = new WorldLightSettings();
    }

    internal sealed class WindowGlowSettings
    {
        /// <summary>How far a light brightens windows, as a multiple of its radius.</summary>
        public float Reach { get; set; } = 1.5f;

        /// <summary>Glow per unit of light reaching a window.</summary>
        public float Gain { get; set; } = 1f;

        /// <summary>The brightest a window glows, however many lights are near (1 = the classic full glow).</summary>
        public float Max { get; set; } = 0.6f;
    }

    internal sealed class ShadowSettings
    {
        /// <summary>Off: the classic fixed shadow (when the client's shadow options are on).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Trees, rocks and other statics cast shadows too (the shape lighting already shades them).</summary>
        public bool Statics { get; set; } = false;

        /// <summary>Darkness of the sun's shadow at full day (1 = the classic shadow's).</summary>
        public float SunOpacity { get; set; } = 0.9f;

        /// <summary>Darkness of a light's shadow right by a full-strength light.</summary>
        public float LightOpacity { get; set; } = 0.9f;

        /// <summary>Fainter shadows are not drawn.</summary>
        public float MinOpacity { get; set; } = 0.05f;

        /// <summary>Sun shadow length at noon, and at most (sunrise, sunset), per height of the thing.</summary>
        public float SunLengthNoon { get; set; } = 0.25f;
        public float SunLengthLow { get; set; } = 0.9f;

        /// <summary>Sun shadow length when the hour is unknown (the classic direction, north).</summary>
        public float SunLengthClassic { get; set; } = 0.5f;

        /// <summary>A light's shadow length right by it, growing per tile away, and at most; per height of the thing.</summary>
        public float LightLengthNear { get; set; } = 0.25f;
        public float LightLengthPerTile { get; set; } = 0.15f;
        public float LightLengthMax { get; set; } = 0.9f;

        /// <summary>Darkness of the cast shadow at its tip, as a share of at the feet.</summary>
        public float TipFade { get; set; } = 0.15f;

        /// <summary>How far the cast shadow's edges spread at its tip, as a share of its length.</summary>
        public float Softness { get; set; } = 0.12f;

        /// <summary>Seconds a character's shadow takes to (mostly) follow a change of light.</summary>
        public float Easing { get; set; } = 0.25f;

        /// <summary>Darkness of the contact shadow under the feet in full light (1 = the classic shadow's).</summary>
        public float ContactOpacity { get; set; } = 0.9f;

        /// <summary>Contact shadow width in pixels under a person on foot.</summary>
        public float ContactWidth { get; set; } = 26f;

        /// <summary>Under creatures and mounts: a share of the sprite's width, from min to max pixels.</summary>
        public float ContactScale { get; set; } = 0.6f;
        public float ContactMin { get; set; } = 14f;
        public float ContactMax { get; set; } = 96f;

        /// <summary>Contact shadow height as a share of its width.</summary>
        public float ContactAspect { get; set; } = 0.5f;

        /// <summary>Pixels the contact shadow sits below the character's standing point.</summary>
        public float ContactOffsetY { get; set; } = 0f;
    }

    internal sealed class ShapeEntry
    {
        /// <summary>A label for people reading the file.</summary>
        public string Name { get; set; }

        /// <summary>"cylinder": upright and round, like a keg or barrel. "box": a top and two front faces, like a chest. "top": lit as the plane of its top, unshaded, like a counter or table.</summary>
        public string Shape { get; set; } = "cylinder";

        /// <summary>Graphic ids, "0x0E77" or decimal; "0x1AD6-0x1AD7" for a range.</summary>
        public List<string> Graphics { get; set; } = new List<string>();

        /// <summary>
        /// Words of tiledata names picking more graphics: "counter" or "chest*" ("*" matches any
        /// ending). Only solid things (impassable or a surface) from <see cref="MinHeight"/> to
        /// <see cref="MaxHeight"/> z tall, and no walls, doors, windows, roofs, plants or lights.
        /// </summary>
        public List<string> Words { get; set; } = new List<string>();

        public int MinHeight { get; set; } = 2;

        public int MaxHeight { get; set; } = 12;

        /// <summary>Height of the round top on screen as a share of its width (a circle seen from above is 1).</summary>
        public float Cap { get; set; } = 0.6f;

        /// <summary>How far the sides tilt up near the top and down near the bottom (a barrel's belly), 0..1.</summary>
        public float Bulge { get; set; } = 0.3f;

        /// <summary>Every graphic listed; entries that do not parse are left out.</summary>
        public IEnumerable<ushort> EnumerateGraphics()
        {
            foreach (string text in Graphics)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                string[] parts = text.Split('-', 2, StringSplitOptions.TrimEntries);

                if (!TryParse(parts[0], out ushort first))
                {
                    continue;
                }

                ushort last = first;

                if (parts.Length == 2 && (!TryParse(parts[1], out last) || last < first))
                {
                    continue;
                }

                for (int g = first; g <= last; g++)
                {
                    yield return (ushort)g;
                }
            }
        }

        internal static bool TryParse(string text, out ushort value)
        {
            text = text.Trim();

            return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ushort.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
                : ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(ShapeLightingSettings))]
    internal sealed partial class LightingJsonContext : JsonSerializerContext
    {
    }
}
