// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Game.Particles;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// The snow and wet you find where you arrive, from the weather there was before you came. Only for
    /// weather whose past is known, the biomes'; a server says just what it is now.
    /// </summary>
    internal static class PastWeather
    {
        private const float STEP = 0.25f;
        private const float MOST_STEPS = 4000f;

        /// <summary>How long ago (seconds) weather can still show: enough to settle, soak, melt and dry, twice over.</summary>
        public static float Window(MaterialRules rules)
        {
            float dry = 0f;

            for (int i = 0; i < MaterialNames.COUNT; i++)
            {
                dry = Math.Max(dry, rules.Wet((TileMaterial)i).Dry);
            }

            return 2f * (rules.SnowSettleSeconds + rules.SnowMeltSeconds + rules.SoakSeconds + dry);
        }

        /// <summary>Lets the weather of the last while pass over <paramref name="snow"/> and <paramref name="wet"/>, both bare before it.</summary>
        /// <param name="ago">The weather so many seconds ago: how much it snowed, and how much it rained (0..1).</param>
        /// <param name="snow">Null when no snow settles.</param>
        public static void Replay(Func<float, (WeatherCover snow, float rain)> ago, SnowCover snow, SurfaceWetness wet, MaterialRules rules)
        {
            float window = Window(rules);
            int steps = (int)MathF.Ceiling(Math.Min(window / STEP, MOST_STEPS));
            float step = window / steps;

            snow?.Reset(0f);
            wet.Reset(0f);

            for (int i = steps - 1; i >= 0; i--)
            {
                (WeatherCover cover, float rain) = ago((i + 0.5f) * step);
                snow?.Update(cover, rain, step, rules);
                wet.Update(Math.Max(rain, snow?.Water ?? 0f), step, rules);
            }
        }
    }
}
