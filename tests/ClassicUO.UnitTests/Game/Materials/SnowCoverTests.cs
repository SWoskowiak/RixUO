// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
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
        public void TheShippedFileSaysHowFastAsTheClientDoesByItself()
        {
            var shipped = new MaterialRules(MaterialRulesTests.ShippedSettings());
            shipped.SnowSettleSeconds.Should().Be(_rules.SnowSettleSeconds);
            shipped.SnowMeltSeconds.Should().Be(_rules.SnowMeltSeconds);
        }
    }
}
