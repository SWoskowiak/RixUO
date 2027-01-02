// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Rain soaks things over a while, heavy rain more than light, and each material dries in its own time.
    public class SurfaceWetnessTests
    {
        private static readonly MaterialRules _rules = new MaterialRules(null);

        private static void Pass(SurfaceWetness wetness, float rain, float seconds)
        {
            for (float t = 0f; t < seconds; t += 0.25f)
            {
                wetness.Update(rain, 0.25f, _rules);
            }
        }

        [Fact]
        public void HeavyRainSoaksThingsOverAWhile()
        {
            var wetness = new SurfaceWetness();
            Pass(wetness, 1f, _rules.SoakSeconds / 2f);
            wetness.IsWet.Should().BeTrue();
            wetness[TileMaterial.Stone].Should().BeApproximately(0.5f, 0.02f);
            Pass(wetness, 1f, _rules.SoakSeconds);
            wetness[TileMaterial.Stone].Should().Be(1f);
        }

        [Fact]
        public void RainLeavesWaterStandingAndHeavyRainTheMost()
        {
            var wetness = new SurfaceWetness();
            Pass(wetness, 20f / 70f, 60f); // light rain as the options have it, and the heaviest the biomes call light
            wetness.Pools.Should().BeApproximately(0.55f, 0.001f);
            Pass(wetness, 39f / 70f, 60f);
            wetness.Pools.Should().BeApproximately(0.55f, 0.001f);
            Pass(wetness, 1f, _rules.SoakSeconds + 1f);
            wetness.Pools.Should().Be(1f);
            Pass(wetness, 0f, 30f);
            wetness.Pools.Should().Be(0f);
        }

        [Fact]
        public void TheShippedFileSaysWhatTheClientDoesByItself()
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            var shipped = new MaterialRules(settings);
            shipped.SoakSeconds.Should().Be(_rules.SoakSeconds);
            settings.PavingWords.Should().Equal(new MaterialSettings().PavingWords);
            settings.TreeWords.Should().Equal(new MaterialSettings().TreeWords);
            settings.LittleSnowWords.Should().Equal(new MaterialSettings().LittleSnowWords);
            settings.StreetLampWords.Should().Equal(new MaterialSettings().StreetLampWords);
            settings.StairWords.Should().Equal(new MaterialSettings().StairWords);
            settings.NoSnowWords.Should().Equal(new MaterialSettings().NoSnowWords);
            settings.NoSnowGraphics.Should().Equal(new MaterialSettings().NoSnowGraphics);
            settings.StoneFurnitureWords.Should().Equal(new MaterialSettings().StoneFurnitureWords);
            settings.Roads.Dirt.Should().Equal(new MaterialSettings().Roads.Dirt);
            settings.Roads.Cobbles.Should().Equal(new MaterialSettings().Roads.Cobbles);
            settings.Roads.Planks.Should().Equal(new MaterialSettings().Roads.Planks);

            foreach (TileMaterial material in Enum.GetValues<TileMaterial>())
            {
                shipped.Wet(material).Should().Be(_rules.Wet(material), material.ToString());
                shipped.IsSoft(material).Should().Be(_rules.IsSoft(material), material.ToString());
            }
        }
    }
}
