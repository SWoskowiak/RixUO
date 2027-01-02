// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Biomes
{
    // Where two biomes meet, one's weather goes over into the other's bit by bit.
    public class WeatherBlendTests
    {
        private static readonly DateTime Now = BiomeWeatherTests.Start.AddHours(1);
        private readonly MaterialRules _rules = new MaterialRules(null);

        internal static WeatherNow Looks(BiomeWeatherKind? kind) => kind switch
        {
            BiomeWeatherKind.SnowHeavy => new WeatherNow(WeatherCover.Heavy, true, 0f),
            BiomeWeatherKind.SnowLight => new WeatherNow(WeatherCover.Light, true, 0f),
            BiomeWeatherKind.RainHeavy => new WeatherNow(WeatherCover.Heavy, false, 1f),
            _ => default
        };

        private static WeatherBlend At(BiomeMap map, int x, int y)
        {
            var blend = new WeatherBlend();
            blend.SetBiomes(map, x, y, Now, Looks);

            return blend;
        }

        private static float Snow(WeatherBlend blend, float x, float y)
        {
            var shares = new float[WeatherBlend.MOST];
            blend.Shares(x, y, shares);
            shares.Sum().Should().BeApproximately(1f, 0.001f);

            return Enumerable.Range(0, WeatherBlend.MOST).Where(i => blend.Has(i) && blend[i].Snow).Sum(i => shares[i]);
        }

        [Fact]
        public void TheSharesGoOverEvenlyAcrossTheBorder()
        {
            BiomeMap map = BiomeWeatherTests.Painted("SSRR", "SSRR");
            WeatherBlend blend = At(map, 128, 64);

            Snow(blend, 100, 64).Should().Be(1f);
            Snow(blend, 127.5f, 64).Should().BeApproximately(0.5f, 0.001f, "the border is between tiles 127 and 128");
            Snow(blend, 119.5f, 64).Should().BeApproximately(0.75f, 0.001f);
            Snow(blend, 150, 64).Should().Be(0f);

            for (int x = 90; x < 170; x++)
            {
                (Snow(blend, x, 64) - Snow(blend, x + 1, 64)).Should().BeInRange(-0.001f, 0.04f, $"no step at {x}");
            }

            // Where you stand does not matter: walking over there nothing on the ground changes.
            foreach (int stand in new[] { 70, 110, 128, 150, 190 })
            {
                Snow(At(map, stand, 70), 119.5f, 64).Should().BeApproximately(0.75f, 0.001f);
            }
        }

        [Fact]
        public void WalkingUpToASnowyAreaYouSeeItSnowedIn()
        {
            // From far off, where nothing is known of it yet.
            BiomeMap map = BiomeWeatherTests.Painted("NNNNNNSS", "NNNNNNSS");
            var blend = new WeatherBlend();
            var ground = new SettledWeather();
            int snowy = map.AreaAt(400, 64), first = 0;

            for (int x = 100; x < 384; x++)
            {
                blend.SetBiomes(map, x, 64, Now, Looks);
                ground.Update(blend, 0, x, 64, Now, true, 0.2f, _rules);
                int i = Enumerable.Range(0, WeatherBlend.MOST).FirstOrDefault(n => blend.AreaOf(n) == snowy, -1);

                if (i >= 0)
                {
                    first = first == 0 ? x : first;
                    ground.Snow(i).Depth.Should().Be(1f, $"it has snowed there for an hour, seen from {x}");
                }
            }

            first.Should().BeInRange(200, 384 - 100, "it is known long before it comes into view");
        }
    }
}
