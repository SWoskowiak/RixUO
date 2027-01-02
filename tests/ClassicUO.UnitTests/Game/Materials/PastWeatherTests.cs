// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Where you arrive, snow and wet are as the weather before you came has left them.
    public class PastWeatherTests
    {
        private static readonly (WeatherCover, float) Clear = (WeatherCover.None, 0f);
        private static readonly (WeatherCover, float) HeavySnow = (WeatherCover.Heavy, 0f);
        private static readonly (WeatherCover, float) LightSnow = (WeatherCover.Light, 0f);
        private static readonly (WeatherCover, float) HeavyRain = (WeatherCover.None, 1f);

        private readonly MaterialRules _rules = new MaterialRules(null);

        private (SnowCover snow, SurfaceWetness wet) Arrive(Func<float, (WeatherCover, float)> ago)
        {
            var snow = new SnowCover();
            var wet = new SurfaceWetness();
            PastWeather.Replay(ago, snow, wet, _rules);

            return (snow, wet);
        }

        [Fact]
        public void ItIsAsIfYouHadBeenThere()
        {
            // Snow, a break, rain, a break and snow again, seen from the start or found on arrival.
            (WeatherCover, float) Ago(float s) => s > 140f ? HeavySnow : s > 100f ? Clear : s > 70f ? HeavyRain : s > 15f ? Clear : LightSnow;
            var snow = new SnowCover();
            var wet = new SurfaceWetness();

            for (float s = 1000f; s > 0f; s -= 0.05f)
            {
                (WeatherCover cover, float rain) = Ago(s);
                snow.Update(cover, rain, 0.05f, _rules);
                wet.Update(Math.Max(rain, snow.Water), 0.05f, _rules);
            }

            var (found, foundWet) = Arrive(Ago);
            found.Depth.Should().BeApproximately(snow.Depth, 0.02f);

            foreach (TileMaterial m in Enum.GetValues<TileMaterial>())
            {
                foundWet[m].Should().BeApproximately(wet[m], 0.03f, $"{m}");
            }
        }
    }
}
