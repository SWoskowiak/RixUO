// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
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
        public void TheMapForTheRendererSaysTheSame()
        {
            BiomeMap map = BiomeWeatherTests.Painted("SSRR", "SNRR");
            WeatherBlend blend = At(map, 110, 60);
            var texels = new Color[WeatherBlend.MAP_SIZE * WeatherBlend.MAP_SIZE];
            Point corner = WeatherBlend.MapCorner(110, 60);
            blend.Fill(texels, corner);
            var shares = new float[WeatherBlend.MOST];

            Vector4 Texel(int x, int y) => texels[y * WeatherBlend.MAP_SIZE + x].ToVector4();

            // As the graphics card reads it: evenly between texels.
            for (int y = 10; y < 118; y += 3)
            {
                for (int x = 10; x < 200; x += 3)
                {
                    float u = (x + 0.5f - corner.X) / WeatherBlend.MAP_TILES, v = (y + 0.5f - corner.Y) / WeatherBlend.MAP_TILES;
                    int tx = (int)u, ty = (int)v;
                    Vector4 read = Vector4.Lerp(Vector4.Lerp(Texel(tx, ty), Texel(tx + 1, ty), u - tx), Vector4.Lerp(Texel(tx, ty + 1), Texel(tx + 1, ty + 1), u - tx), v - ty);
                    blend.Shares(x, y, shares);
                    Vector4.Distance(read, new Vector4(shares[0], shares[1], shares[2], shares[3])).Should().BeLessThan(0.01f, $"at {x}, {y}");
                }
            }
        }

        [Fact]
        public void TheMapReachesWellPastThePlayer()
        {
            for (int at = 0; at < 6000; at += 7)
            {
                Point corner = WeatherBlend.MapCorner(at, 100);
                (at - corner.X).Should().BeInRange(112, 144);
                (corner.X % WeatherBlend.MAP_TILES).Should().Be(0);
            }
        }

        [Fact]
        public void AreasKeepTheirPlaceWhileTheyAreNear()
        {
            BiomeMap map = BiomeWeatherTests.Painted("SRLNSRLN", "NSRLNSRL", "SRLNSRLN");
            var blend = new WeatherBlend();
            blend.SetBiomes(map, 96, 96, Now, Looks);
            int layout = blend.Layout;

            for (int x = 96; x < 104; x++)
            {
                blend.SetBiomes(map, x, 96, Now, Looks);
                blend.Layout.Should().Be(layout);
            }

            for (int x = 104; x < 400; x++)
            {
                int[] before = Enumerable.Range(0, WeatherBlend.MOST).Select(blend.AreaOf).ToArray();
                blend.SetBiomes(map, x, 96, Now, Looks);
                int[] after = Enumerable.Range(0, WeatherBlend.MOST).Select(blend.AreaOf).ToArray();
                after.Should().OnlyHaveUniqueItems();
                after.Should().Contain(map.AreaAt(x, 96));

                foreach (int kept in before.Intersect(after))
                {
                    Array.IndexOf(after, kept).Should().Be(Array.IndexOf(before, kept));
                }
            }
        }

        [Fact]
        public void CloudsAndTheSoundOfRainFollowTheMix()
        {
            BiomeMap map = BiomeWeatherTests.Painted("SSRR", "SSRR");
            WeatherBlend rain = At(map, 180, 64), border = At(map, 128, 64), snow = At(map, 70, 64);

            rain.Rain(out float share).Should().Be(1f);
            share.Should().Be(1f);
            border.Rain(out share).Should().BeApproximately(1f, 0.001f, "it is the same rain");
            share.Should().BeApproximately(0.5f, 0.02f, "half as near");
            snow.Rain(out share).Should().Be(0f);
            share.Should().Be(0f);

            border.Clouds(out float raining).Should().BeApproximately(2f, 0.001f);
            raining.Should().BeApproximately(1f, 0.04f);
            snow.Clouds(out raining).Should().BeApproximately(2f, 0.001f);
            raining.Should().Be(0f, "snow keeps no light off");
        }

        [Fact]
        public void WhichAreInViewIsKnown()
        {
            WeatherBlend blend = At(BiomeWeatherTests.Painted("SSRR", "SSRR"), 60, 64);
            int snow = 1 << Enumerable.Range(0, WeatherBlend.MOST).First(i => blend.Has(i) && blend[i].Snow);
            (blend.Within(60, 64, 20) & snow).Should().Be(snow);
            System.Numerics.BitOperations.PopCount((uint)At(BiomeWeatherTests.Painted("SSSSSS", "SSSSSS", "SSSSSS", "SSSSSS"), 128, 128).Within(128, 128, 40)).Should().Be(1);
            System.Numerics.BitOperations.PopCount((uint)At(BiomeWeatherTests.Painted("SSSRRR", "SSSRRR", "SSSRRR", "SSSRRR"), 180, 128).Within(180, 128, 40)).Should().Be(2);
        }

        [Fact]
        public void EachAreaHasSnowAndWetOfItsOwnFromTheStart()
        {
            BiomeMap map = BiomeWeatherTests.Painted("SSRR", "SSRR");
            var blend = new WeatherBlend();
            var ground = new SettledWeather();

            void Go(int x, float seconds = 0.05f)
            {
                blend.SetBiomes(map, x, 64, Now, Looks);
                ground.Update(blend, 0, x, 64, Now, true, seconds, _rules);
            }

            (float snow, float wet) Look(int x)
            {
                var shares = new float[WeatherBlend.MOST];
                blend.Shares(x, 64, shares);
                float snow = 0f, wet = 0f;

                for (int i = 0; i < shares.Length; i++)
                {
                    snow += shares[i] * (ground.Snow(i)?.Depth ?? 0f);
                    wet += shares[i] * (ground.Wet(i)?[TileMaterial.Stone] ?? 0f);
                }

                return (snow, wet);
            }

            Go(70);
            Look(80).Should().Be((1f, 0f), "it has snowed there for an hour");
            Look(180).Should().Be((0f, 1f), "and rained there");

            // Walking over changes nothing on either side, nor in between.
            (float, float) between = Look(120);

            for (int x = 70; x < 190; x++)
            {
                Go(x);
                Look(100).snow.Should().Be(1f);
                Look(160).Should().Be((0f, 1f));
                Look(120).Should().Be(between);
            }

            between.Item1.Should().BeInRange(0.6f, 0.8f);
            (between.Item1 + between.Item2).Should().BeApproximately(1f, 0.001f);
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

        [Fact]
        public void OtherWeatherStartsBareWhereYouArriveAndGoesOnWhereYouAre()
        {
            var blend = new WeatherBlend();
            var ground = new SettledWeather();

            void Go(int map, int x, float seconds = 0.25f, bool settles = true) => ground.Update(blend, map, x, 64, Now, settles, seconds, _rules);

            blend.SetEverywhere(new WeatherNow(WeatherCover.Heavy, true, 0f));
            Go(2, 100);
            ground.Snow(0).Depth.Should().BeLessThan(0.1f, "nobody knows how long it has snowed");
            Go(2, 130, 500f);
            ground.Snow(0).Depth.Should().Be(1f);
            Go(2, 160);
            ground.Snow(0).Depth.Should().Be(1f, "a walk");
            Go(2, 160 + SettledWeather.JOURNEY + 1);
            ground.Snow(0).Depth.Should().BeLessThan(0.1f, "a journey");
            Go(2, 230, 500f);
            Go(3, 230);
            ground.Snow(0).Depth.Should().BeLessThan(0.1f, "another facet");

            // The biomes are switched off right where it snows: that snow melts, it is not gone at once.
            BiomeMap map = BiomeWeatherTests.Painted("RRSS", "RRSS");
            blend.SetBiomes(map, 200, 64, Now, Looks);
            Go(0, 200);
            blend.SetEverywhere(default);
            Go(0, 200);
            ground.Snow(0).Depth.Should().BeInRange(0.9f, 1f);

            Go(0, 200, settles: false);
            ground.SnowLies.Should().BeFalse("the option is off");
        }
    }
}
