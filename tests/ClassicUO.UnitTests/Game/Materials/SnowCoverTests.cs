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

        private static SnowCover At() => new SnowCover();

        private static SnowFires Fires()
        {
            var fires = new SnowFires();
            fires.MoveTo(100, 100);

            return fires;
        }

        private static void Pass(SnowFires fires, float seconds, bool lies = true)
        {
            for (float t = 0f; t < seconds; t += 0.25f)
            {
                fires.Update(0.25f, lies);
            }
        }

        private void Pass(SnowCover snow, WeatherCover weather, float seconds, float rain = 0f)
        {
            for (float t = 0f; t < seconds; t += 0.25f)
            {
                snow.Update(weather, rain, 0.25f, _rules);
            }
        }

        private static Vector4[] Warm(SnowFires snow)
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
        public void TheOptionsSayHowDeepItLooks()
        {
            SnowCover light = At(), heavy = At();
            Pass(light, WeatherCover.Light, _rules.SnowSettleSeconds * 3f);
            Pass(heavy, WeatherCover.Heavy, _rules.SnowSettleSeconds * 2f);

            light.Shown(0.5f, 1f).Should().Be(light.Depth, "that is how it comes");
            heavy.Shown(0.5f, 1f).Should().Be(heavy.Depth);

            light.Shown(0.2f, 0.7f).Should().BeApproximately(0.2f, 0.001f);
            heavy.Shown(0.2f, 0.7f).Should().BeApproximately(0.7f, 0.001f);
            light.Shown(0f, 1f).Should().Be(0f);
            heavy.Shown(0f, 0f).Should().Be(0f);

            heavy.Shown(0.8f, 0.3f).Should().BeApproximately(0.8f, 0.001f, "heavy snow never leaves less than light");
            light.Shown(float.NaN, 9f).Should().Be(0.5f);

            // Melting, it goes down evenly, whatever the options.
            float last = heavy.Shown(0.2f, 0.7f);

            while (heavy.Depth > 0f)
            {
                Pass(heavy, WeatherCover.None, 0.25f);
                float now = heavy.Shown(0.2f, 0.7f);
                now.Should().BeLessThanOrEqualTo(last).And.BeGreaterThan(last - 0.05f);
                last = now;
            }
        }

        [Fact]
        public void FiresThereFromTheStartKeepItOff()
        {
            SnowFires snow = Fires();
            snow.SetFires(new List<Vector4> { new Vector4(103f, 98f, 5f, 2.5f) });

            Vector4[] warm = Warm(snow);
            warm[0].Should().Be(new Vector4(3f, -2f, 5f, 2.5f));
            warm.Skip(1).Should().OnlyContain(w => w == Vector4.Zero);
        }

        [Fact]
        public void AFireLitInTheSnowClearsItBitByBitAndItComesBackOnceOut()
        {
            SnowFires snow = Fires();
            snow.SetFires(new List<Vector4>());
            var fire = new List<Vector4> { new Vector4(101f, 100f, 0f, 2f) };
            snow.SetFires(fire);
            Warm(snow)[0].W.Should().Be(0f);

            Pass(snow, 4f);
            Warm(snow)[0].W.Should().BeInRange(0.5f, 1.5f);
            Pass(snow, 10f);
            Warm(snow)[0].W.Should().Be(2f);

            snow.SetFires(new List<Vector4>());
            Pass(snow, 5f);
            Warm(snow)[0].W.Should().BeInRange(1f, 1.9f);
            Pass(snow, 30f);
            Warm(snow).Should().OnlyContain(w => w == Vector4.Zero);
        }

        [Fact]
        public void OneThatComesIntoViewFarOffHasClearedItAlready()
        {
            SnowFires snow = Fires();
            snow.SetFires(new List<Vector4>());
            snow.SetFires(new List<Vector4> { new Vector4(120f, 100f, 0f, 3f) });
            Warm(snow)[0].W.Should().Be(3f);
        }

        [Fact]
        public void TheNearestFiresCountAndPiecesOfOneForgeAreOne()
        {
            SnowFires snow = Fires();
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
            SnowFires snow = Fires();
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
