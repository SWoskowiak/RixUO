// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Snow settles while it snows and melts afterwards, and does not stay around fires.
    public class SnowCoverTests
    {
        private readonly MaterialRules _rules = new MaterialRules(null);

        private static SnowCover At(int x = 100, int y = 100)
        {
            var snow = new SnowCover();
            snow.MoveTo(0, x, y);

            return snow;
        }

        private void Pass(SnowCover snow, WeatherCover weather, float seconds, float rain = 0f)
        {
            for (float t = 0f; t < seconds; t += 0.25f)
            {
                snow.Update(weather, rain, 0.25f, _rules);
            }
        }

        private static Vector4[] Warm(SnowCover snow)
        {
            var warm = new Vector4[WorldLightRenderer.WARM_PLACES];
            snow.FillWarm(warm, new Vector2(100f, 100f));

            return warm;
        }

        [Fact]
        public void HeavySnowCoversAllAndLightSnowHalf()
        {
            SnowCover heavy = At(), light = At();
            heavy.Lies.Should().BeFalse();

            Pass(heavy, WeatherCover.Heavy, _rules.SnowSettleSeconds * 0.5f);
            heavy.Depth.Should().BeApproximately(0.5f, 0.02f);
            Pass(heavy, WeatherCover.Heavy, _rules.SnowSettleSeconds);
            heavy.Depth.Should().Be(1f);

            Pass(light, WeatherCover.Light, _rules.SnowSettleSeconds * 3f);
            light.Depth.Should().Be(0.5f);
        }

        [Fact]
        public void LightSnowLeavesDeepSnowAsItIs()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            Pass(snow, WeatherCover.Light, 30f);
            snow.Depth.Should().Be(1f);
            snow.Water.Should().Be(0f, "it does not melt while it snows");
        }

        [Fact]
        public void ItMeltsIntoWaterAndSoonerInRain()
        {
            SnowCover dry = At(), rain = At();
            dry.Reset(1f);
            rain.Reset(1f);
            Pass(dry, WeatherCover.None, 10f);
            Pass(rain, WeatherCover.None, 10f, rain: 1f);

            dry.Water.Should().BeGreaterThan(0f);
            rain.Depth.Should().BeLessThan(dry.Depth);

            Pass(dry, WeatherCover.None, _rules.SnowMeltSeconds);
            dry.Lies.Should().BeFalse();
            dry.Depth.Should().Be(0f);
            dry.Water.Should().Be(0f, "all of it has gone");
        }

        [Fact]
        public void ThereIsNoneWhereItHasNotSnowedOnThePlayer()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            snow.MoveTo(0, 130, 100);
            snow.Depth.Should().Be(1f, "a walk");
            snow.MoveTo(0, 1500, 100);
            snow.Lies.Should().BeFalse("a journey");
            snow.Reset(1f);
            snow.MoveTo(1, 1500, 100);
            snow.Lies.Should().BeFalse("another map");
        }

        [Fact]
        public void FiresThereFromTheStartKeepItOff()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            snow.SetFires(new List<Vector4> { new Vector4(103f, 98f, 5f, 2.5f) });

            Vector4[] warm = Warm(snow);
            warm[0].Should().Be(new Vector4(3f, -2f, 5f, 2.5f));
            warm.Skip(1).Should().OnlyContain(w => w == Vector4.Zero);
        }

        [Fact]
        public void AFireLitInTheSnowClearsItBitByBitAndItComesBackOnceOut()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            snow.SetFires(new List<Vector4>());
            var fire = new List<Vector4> { new Vector4(101f, 100f, 0f, 2f) };
            snow.SetFires(fire);
            Warm(snow)[0].W.Should().Be(0f);

            Pass(snow, WeatherCover.Heavy, 4f);
            Warm(snow)[0].W.Should().BeInRange(0.5f, 1.5f);
            Pass(snow, WeatherCover.Heavy, 10f);
            Warm(snow)[0].W.Should().Be(2f);

            snow.SetFires(new List<Vector4>());
            Pass(snow, WeatherCover.Heavy, 5f);
            Warm(snow)[0].W.Should().BeInRange(1f, 1.9f);
            Pass(snow, WeatherCover.Heavy, 30f);
            Warm(snow).Should().OnlyContain(w => w == Vector4.Zero);
        }

        [Fact]
        public void OneThatComesIntoViewFarOffHasClearedItAlready()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            snow.SetFires(new List<Vector4>());
            snow.SetFires(new List<Vector4> { new Vector4(120f, 100f, 0f, 3f) });
            Warm(snow)[0].W.Should().Be(3f);
        }

        [Fact]
        public void TheNearestFiresCountAndPiecesOfOneForgeAreOne()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            var found = new List<Vector4> { new Vector4(102f, 100f, 0f, 3f), new Vector4(103f, 100f, 0f, 3f) };

            for (int i = 0; i < 20; i++)
            {
                found.Add(new Vector4(125f, 80f + i * 2f, 0f, 1f));
            }

            snow.SetFires(found);
            Vector4[] warm = Warm(snow);
            warm[0].X.Should().Be(2f);
            warm.Count(w => w.W == 3f).Should().Be(1);
            warm.Should().OnlyContain(w => w.W > 0f);
        }

        [Theory]
        [InlineData("forge", 4f)]
        [InlineData("small forge", 3f)]
        [InlineData("forge and bellows", 4f)]
        [InlineData("elven forge", 4f)]
        [InlineData("campfire", 2.5f)]
        [InlineData("fire pit", 2.5f)]
        [InlineData("embers", 1.5f)]
        [InlineData("Field of fire", 1.5f)]
        [InlineData("forged metal", 0f)]
        [InlineData("fire elemental", 0f)]
        [InlineData("barrel", 0f)]
        [InlineData("fireplace", 2.5f, true)]
        [InlineData("fireplace", 0f)]
        [InlineData("home hearth", 2.5f, true)]
        [InlineData("oven", 2.5f, true)]
        [InlineData("wall torch", 0.6f, true)]
        [InlineData("wall torch", 0f)]
        [InlineData("torch", 0f, true)]
        [InlineData("chimney", 0f)]
        public void FiresAreKnownByTheirNames(string name, float tiles, bool lit = false)
        {
            TileFlag flags = lit ? TileFlag.LightSource : 0;
            new MaterialRules(MaterialRulesTests.ShippedSettings()).Warmth(name, flags, out bool fire).Should().Be(tiles);
            _rules.Warmth(name, flags, out bool alone).Should().Be(tiles);
            alone.Should().Be(fire);
        }

        [Theory]
        [InlineData("wall sconce")]
        [InlineData("wall torch")]
        [InlineData("torch holder")]
        [InlineData("wall carving")]
        [InlineData("wooden door")]
        [InlineData("iron gate")]
        [InlineData("elven wall map")]
        [InlineData("wall painting")]
        public void NoSnowLiesOnWhatHangsOnWallsOrOnDoors(string name)
        {
            // Named after the wall, they are stone, and would be snowed under like a rock.
            foreach (MaterialRules rules in new[] { _rules, new MaterialRules(MaterialRulesTests.ShippedSettings()) })
            {
                rules.Warmth(name, 0, out bool bare).Should().Be(0f);
                bare.Should().BeTrue();
            }

            _rules.Warmth("stone wall", 0, out bool wall);
            wall.Should().BeFalse("snow lies on top of a wall");
        }

        [Fact]
        public void ATorchByAForgeTakesNothingFromIt()
        {
            SnowCover snow = At();
            snow.Reset(1f);
            snow.SetFires(new List<Vector4> { new Vector4(103f, 100f, 0f, 0.9f), new Vector4(103f, 101f, 0f, 3f), new Vector4(104f, 100f, 0f, 0.9f) });
            Vector4[] warm = Warm(snow);
            warm[0].W.Should().Be(3f, "the most of it reaches the player first");
            warm.Count(w => w.W == 0.9f).Should().Be(2, "torches a tile apart each melt their own");
        }

        [Fact]
        public void TheShippedFileSaysHowFastAsTheClientDoesByItself()
        {
            var shipped = new MaterialRules(MaterialRulesTests.ShippedSettings());
            shipped.SnowSettleSeconds.Should().Be(_rules.SnowSettleSeconds);
            shipped.SnowMeltSeconds.Should().Be(_rules.SnowMeltSeconds);
        }
    }
}
