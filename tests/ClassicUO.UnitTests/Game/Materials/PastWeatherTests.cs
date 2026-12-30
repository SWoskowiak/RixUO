// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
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
        public void HeavySnowForAMinuteIsAllThere()
        {
            Arrive(s => s < 60f ? HeavySnow : Clear).snow.Depth.Should().Be(1f);
            Arrive(s => s < 10f ? HeavySnow : Clear).snow.Depth.Should().BeApproximately(10f / _rules.SnowSettleSeconds, 0.02f, "it has only just begun");
            Arrive(_ => LightSnow).snow.Depth.Should().Be(0.5f, "light snow leaves no more however long it falls");
        }

        [Fact]
        public void SnowThatStoppedIsPartlyMelted()
        {
            (SnowCover snow, SurfaceWetness wet) = Arrive(s => s < 30f ? Clear : HeavySnow);
            snow.Depth.Should().BeApproximately(1f - 30f / _rules.SnowMeltSeconds, 0.02f);
            wet[TileMaterial.Stone].Should().BeGreaterThan(0.3f, "the melt water is on the ground");

            Arrive(s => s < 200f ? Clear : HeavySnow).snow.Lies.Should().BeFalse("that is long gone");
        }

        [Fact]
        public void RainLeavesThingsWet()
        {
            Arrive(s => s < 60f ? HeavyRain : Clear).wet[TileMaterial.Stone].Should().Be(1f);

            float dry = _rules.Wet(TileMaterial.Stone).Dry;
            Arrive(s => s < dry / 2f ? Clear : HeavyRain).wet[TileMaterial.Stone].Should().BeApproximately(0.5f, 0.03f, "it has half dried");
            Arrive(_ => Clear).wet.IsWet.Should().BeFalse();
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

        [Fact]
        public void WithoutSnowOnlyTheWetIsWorkedOut()
        {
            var wet = new SurfaceWetness();
            PastWeather.Replay(_ => HeavyRain, null, wet, _rules);
            wet[TileMaterial.Stone].Should().Be(1f);
        }

        [Fact]
        public void OnlyAJourneyIsAnArrival()
        {
            var wet = new SurfaceWetness();
            wet.MoveTo(0, 1000, 1000).Should().BeTrue("you log in");
            wet.MoveTo(0, 1001, 1000).Should().BeFalse();
            wet.MoveTo(0, 1001 + SurfaceWetness.JOURNEY + 1, 1000).Should().BeTrue("you recall");
            wet.MoveTo(1, 1001 + SurfaceWetness.JOURNEY + 1, 1000).Should().BeTrue("you take a gate to the same place on another facet");
        }
    }
}
