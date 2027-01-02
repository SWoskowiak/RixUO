// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How wet the rain has left things of each material: they soak while it rains, more in heavy
    /// rain, and dry afterwards, each material in its own time. Where the rain reaches is
    /// for the renderer to tell (WorldLight.fx WetPixelShader).
    /// </summary>
    internal sealed class SurfaceWetness
    {
        // How wet the lightest rain gets things in the end, and how fast it does, against the heaviest.
        private const float LIGHT_WETS = 0.45f;
        private const float LIGHT_SOAKS = 0.35f;

        // Under this nothing shows.
        private const float DRY = 0.004f;

        private readonly float[] _wet = new float[MaterialNames.COUNT];

        /// <summary>Whether anything is wet enough to show.</summary>
        public bool IsWet { get; private set; }

        /// <summary>How wet things of <paramref name="material"/> are out in the open, 0..1.</summary>
        public float this[TileMaterial material] => _wet[(int)material];

        // How much water stands on stone in light rain, against the most there can be; how heavy rain is that leaves so much, from
        // when on it leaves more, and when all; and the seconds until all of it is gone.
        private const float LIGHT_POOLS = 0.55f, POOLS_LIGHT = 0.2f, POOLS_FROM = 0.6f, POOLS_ALL = 0.9f, POOLS_DRAIN = 25f;

        /// <summary>How much water stands on stone, for things to be mirrored in, 0..1: less in light rain than in heavy.</summary>
        public float Pools { get; private set; }

        /// <summary>Makes everything as wet as <paramref name="wet"/>, with no water standing.</summary>
        public void Reset(float wet)
        {
            Pools = 0f;
            Array.Fill(_wet, Math.Clamp(wet, 0f, 1f));
            IsWet = wet > DRY;
        }

        /// <param name="rain">How much it rains, 0 (not at all) to 1.</param>
        public void Update(float rain, float seconds, MaterialRules rules)
        {
            rain = Math.Clamp(rain, 0f, 1f);
            float most = rain > 0f ? MathHelper.Lerp(LIGHT_WETS, 1f, rain) : 0f;
            float soaked = seconds * MathHelper.Lerp(LIGHT_SOAKS, 1f, rain) / rules.SoakSeconds;
            IsWet = false;

            float stands = MathHelper.Lerp(LIGHT_POOLS * Math.Min(rain / POOLS_LIGHT, 1f), 1f, MathHelper.Clamp((rain - POOLS_FROM) / (POOLS_ALL - POOLS_FROM), 0f, 1f));
            Pools = Pools < stands ? Math.Min(stands, Pools + seconds / rules.SoakSeconds) : Math.Max(stands, Pools - seconds / POOLS_DRAIN);

            for (int i = 0; i < _wet.Length; i++)
            {
                float wet = _wet[i];
                wet = wet < most ? Math.Min(most, wet + soaked) : Math.Max(most, wet - seconds / rules.Wet((TileMaterial)i).Dry);
                _wet[i] = wet;
                IsWet |= wet > DRY;
            }
        }

        /// <summary>
        /// Its row in the renderer's table (WorldLightRenderer.DrawWet): for each material how much darker it is
        /// now (red), how much it gleams (green) and how sharply (blue).
        /// </summary>
        public void Fill(Span<Color> table, MaterialRules rules)
        {
            for (int i = 0; i < table.Length; i++)
            {
                if (i >= _wet.Length)
                {
                    table[i] = default;

                    continue;
                }

                WetLook look = rules.Wet((TileMaterial)i);

                // Damp is dark at once; water has to stand on a surface for it to shine.
                float dark = MathF.Sqrt(_wet[i]);
                float shine = _wet[i] * _wet[i] * (3f - 2f * _wet[i]);
                table[i] = new Color(look.Darken * dark, look.Shine * shine, look.Sharp, 1f);
            }

            // The same stone, laid smooth.
            table[WorldAnchor.PAVING] = table[(int)TileMaterial.Stone];
        }
    }

    /// <summary>What water does to a material.</summary>
    /// <param name="Darken">How much darker it gets, 0..1.</param>
    /// <param name="Shine">How much it gleams in the light of lamps, sun and sky, 0..1.</param>
    /// <param name="Sharp">How sharp the gleam is: 0 a wide sheen, 1 a small bright spot.</param>
    /// <param name="Dry">Seconds from soaked to dry.</param>
    internal readonly record struct WetLook(float Darken, float Shine, float Sharp, float Dry);
}
