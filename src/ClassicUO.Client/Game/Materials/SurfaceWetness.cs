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

        // A step further than this, in tiles, is a journey: the rain there is another.
        internal const int JOURNEY = 64;

        // Under this nothing shows.
        private const float DRY = 0.004f;

        private readonly float[] _wet = new float[MaterialNames.COUNT];
        private int _map = -1, _x, _y;

        /// <summary>Whether anything is wet enough to show.</summary>
        public bool IsWet { get; private set; }

        /// <summary>How wet things of <paramref name="material"/> are out in the open, 0..1.</summary>
        public float this[TileMaterial material] => _wet[(int)material];

        /// <summary>Says where the player is: far from where they were, all is dry until it has rained on them there.</summary>
        /// <returns>Whether it is a journey: you arrive somewhere else, or for the first time.</returns>
        public bool MoveTo(int map, int x, int y)
        {
            bool journey = map != _map || Math.Max(Math.Abs(x - _x), Math.Abs(y - _y)) > JOURNEY;

            if (journey)
            {
                Reset(0f);
            }

            (_map, _x, _y) = (map, x, y);

            return journey;
        }

        /// <summary>Makes everything as wet as <paramref name="wet"/>.</summary>
        public void Reset(float wet)
        {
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

            for (int i = 0; i < _wet.Length; i++)
            {
                float wet = _wet[i];
                wet = wet < most ? Math.Min(most, wet + soaked) : Math.Max(most, wet - seconds / rules.Wet((TileMaterial)i).Dry);
                _wet[i] = wet;
                IsWet |= wet > DRY;
            }
        }

        /// <summary>
        /// The renderer's table (WorldLightRenderer.DrawWet): for each material how much darker it is
        /// now (red), how much it gleams (green) and how sharply (blue).
        /// </summary>
        public void Fill(Color[] table, MaterialRules rules)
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
