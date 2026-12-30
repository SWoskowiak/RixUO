// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Lighting by the world's true shape, the "world" section of shape-lighting.json. Each part can
    /// be turned off on its own; with all of them off, lights are drawn as in the classic client,
    /// stopped by walls.
    /// </summary>
    internal sealed class WorldLightSettings
    {
        /// <summary>Off: none of what follows.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// A light drawn at part strength (a window's glow) gets that strength. Off: the client's old
        /// mistake, its square (0.6 shows as 0.36).
        /// </summary>
        public bool TrueStrength { get; set; } = true;

        /// <summary>Lights fall by true distance and by how surfaces face them.</summary>
        public bool Shading { get; set; } = true;

        /// <summary>How far light wraps round to surfaces turned from it (0 none, 1 all the way).</summary>
        public float Wrap { get; set; } = 0.5f;

        /// <summary>Brightness of a surface turned away from a light, and one facing it (1 = flat ground).</summary>
        public float Darkest { get; set; } = 0.4f;
        public float Brightest { get; set; } = 1.35f;

        /// <summary>Lights over each other go on brightening, ever less, instead of ending in a flat patch.</summary>
        public bool HighRange { get; set; } = true;

        /// <summary>Daylight comes in through doors and windows, and lamp light bounces around rooms.</summary>
        public bool Spread { get; set; } = true;

        /// <summary>Share of light left a tile further on, 0..1.</summary>
        public float Carry { get; set; } = 0.82f;

        /// <summary>Strength of the bounced lamp light.</summary>
        public float Bounce { get; set; } = 0.3f;

        /// <summary>The same deep indoors, where walls and ceiling throw the light back.</summary>
        public float BounceIndoor { get; set; } = 0.5f;

        /// <summary>The least sky light deep indoors, by day and by night (1 = as outside).</summary>
        public float IndoorDay { get; set; } = 0.85f;
        public float IndoorNight { get; set; } = 0.9f;

        /// <summary>Buildings and trees cast shadows by their own shape: from the sun by day, the moon at night.</summary>
        public bool SunShadows { get; set; } = true;

        /// <summary>Share of the light that comes straight from the sun, and at night from the moon: how dark their shadows are.</summary>
        public float SunShare { get; set; } = 0.4f;
        public float MoonShare { get; set; } = 0.25f;

        /// <summary>How soft the edges of those shadows are, in pixels of the shadow map.</summary>
        public float SunSoftness { get; set; } = 1.5f;

        /// <summary>At night the sky gives a little pale moonlight everywhere, over the hour's own light.</summary>
        public bool Moonlight { get; set; } = true;

        /// <summary>How much of it, as a share of full day.</summary>
        public float MoonLevel { get; set; } = 0.25f;

        /// <summary>The colour of the night: a pale blue white.</summary>
        public float MoonRed { get; set; } = 0.86f;
        public float MoonGreen { get; set; } = 0.98f;
        public float MoonBlue { get; set; } = 1.2f;

        /// <summary>Rain keeps off some of the sky's light, and rain and snow soften the shadows of the sun and moon.</summary>
        public bool WeatherLight { get; set; } = true;

        /// <summary>Share of the light rain keeps off at night and by day, when light and when heavy. Snow takes none.</summary>
        public float MoonCutLight { get; set; } = 0.25f;
        public float MoonCutHeavy { get; set; } = 0.5f;
        public float SunCutLight { get; set; } = 0.2f;
        public float SunCutHeavy { get; set; } = 0.3f;

        /// <summary>How much fainter the sun's and moon's shadows are under light and heavy weather, 0..1; their edges soften with it.</summary>
        public float ShadowCutLight { get; set; } = 0f;
        public float ShadowCutHeavy { get; set; } = 0.6f;

        /// <summary>Rain makes what it falls on darker and shiny, by its material (materials.json), until it has dried.</summary>
        public bool WetSurfaces { get; set; } = true;

        /// <summary>Snow settles on the ground, roofs and trees, and melts afterwards (materials.json says how fast).</summary>
        public bool SnowSettles { get; set; } = true;

        /// <summary>Surfaces get relief worked out from their art.</summary>
        public bool ArtNormals { get; set; } = true;

        /// <summary>How deep that relief is: 1 as worked out, 0 flat.</summary>
        public float Relief { get; set; } = 1f;

        /// <summary>Every part's name, with how to read and set it, for the -lighting command.</summary>
        private static readonly (string Name, Func<WorldLightSettings, bool> Get, Action<WorldLightSettings, bool> Set)[] Parts =
        {
            ("enabled", s => s.Enabled, (s, v) => s.Enabled = v),
            ("trueStrength", s => s.TrueStrength, (s, v) => s.TrueStrength = v),
            ("shading", s => s.Shading, (s, v) => s.Shading = v),
            ("highRange", s => s.HighRange, (s, v) => s.HighRange = v),
            ("spread", s => s.Spread, (s, v) => s.Spread = v),
            ("sunShadows", s => s.SunShadows, (s, v) => s.SunShadows = v),
            ("moonlight", s => s.Moonlight, (s, v) => s.Moonlight = v),
            ("weatherLight", s => s.WeatherLight, (s, v) => s.WeatherLight = v),
            ("wetSurfaces", s => s.WetSurfaces, (s, v) => s.WetSurfaces = v),
            ("snowSettles", s => s.SnowSettles, (s, v) => s.SnowSettles = v),
            ("artNormals", s => s.ArtNormals, (s, v) => s.ArtNormals = v)
        };

        /// <summary>
        /// The -lighting command: turns the part called <paramref name="name"/> on or off (or changes
        /// nothing for none), and says what is on.
        /// </summary>
        public static string Command(WorldLightSettings settings, string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                int i = Array.FindIndex(Parts, p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

                if (i < 0)
                {
                    return $"lighting: no '{name}'; there is {string.Join(", ", Array.ConvertAll(Parts, p => p.Name))}";
                }

                Parts[i].Set(settings, !Parts[i].Get(settings));
            }

            return "lighting: " + string.Join(", ", Array.ConvertAll(Parts, p => $"{p.Name} {(p.Get(settings) ? "on" : "off")}"));
        }
    }
}
