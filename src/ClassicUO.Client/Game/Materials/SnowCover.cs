// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How deep the snow lies out in the open: it settles while it snows, further in heavy snow, and
    /// melts afterwards, faster in rain. On what, and where, is for the renderer to tell
    /// (WorldLight.fx SnowPixelShader), but for the places around fires (<see cref="SnowFires"/>).
    /// </summary>
    internal sealed class SnowCover
    {
        // How deep light snow gets in the end, and how fast it settles, against heavy.
        private const float LIGHT_DEPTH = 0.5f;
        private const float LIGHT_SETTLES = 0.5f;

        // How much faster it melts in the heaviest rain, and how much water it gives, as rain.
        private const float RAIN_MELTS = 2f;
        private const float MELT_WATER = 0.5f;

        // Under this nothing shows.
        internal const float NONE = 0.01f;

        /// <summary>How much snow there is, 0..1: 0.5 is all that light snow leaves.</summary>
        public float Depth { get; private set; }

        /// <summary>Whether there is enough to show.</summary>
        public bool Lies => Depth > NONE;

        /// <summary>How wet it leaves things while it melts, as if it rained this much (0..1).</summary>
        public float Water { get; private set; }

        /// <summary>Makes it this deep.</summary>
        public void Reset(float depth)
        {
            Depth = Math.Clamp(depth, 0f, 1f);
            Water = 0f;
        }

        /// <summary>Lets <paramref name="seconds"/> pass in this weather.</summary>
        /// <param name="rain">How much it rains, 0 (not at all) to 1.</param>
        public void Update(WeatherCover snow, float rain, float seconds, MaterialRules rules)
        {
            Water = 0f;

            if (snow != WeatherCover.None)
            {
                bool heavy = snow == WeatherCover.Heavy;
                float most = heavy ? 1f : LIGHT_DEPTH;

                // Light snow on deep snow leaves it as it is.
                Depth = Math.Max(Depth, Math.Min(most, Depth + seconds * (heavy ? 1f : LIGHT_SETTLES) / rules.SnowSettleSeconds));
            }
            else if (Depth > 0f)
            {
                Water = Lies ? MELT_WATER : 0f;
                Depth = Math.Max(0f, Depth - seconds * (1f + RAIN_MELTS * Math.Clamp(rain, 0f, 1f)) / rules.SnowMeltSeconds);
            }
        }

        /// <summary>
        /// How deep to draw it, 0..1, where all that light snow leaves is to look <paramref name="light"/> deep
        /// and heavy snow <paramref name="heavy"/> (the options): what lies is the same, so this shows at once.
        /// </summary>
        public float Shown(float light, float heavy)
        {
            light = InRange(light, LIGHT_DEPTH);
            heavy = Math.Max(light, InRange(heavy, 1f));

            return Depth <= LIGHT_DEPTH ? light * Depth / LIGHT_DEPTH : MathHelper.Lerp(light, heavy, (Depth - LIGHT_DEPTH) / (1f - LIGHT_DEPTH));
        }

        private static float InRange(float depth, float otherwise) => float.IsFinite(depth) ? Math.Clamp(depth, 0f, 1f) : otherwise;
    }
}
