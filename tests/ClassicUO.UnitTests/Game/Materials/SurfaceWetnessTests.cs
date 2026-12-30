// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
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
        public void NothingIsWetWithoutRain()
        {
            var wetness = new SurfaceWetness();
            Pass(wetness, 0f, 10f);
            wetness.IsWet.Should().BeFalse();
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
        public void LightRainWetsThingsLessAndMoreSlowly()
        {
            SurfaceWetness light = new SurfaceWetness(), heavy = new SurfaceWetness();
            Pass(light, 0.2f, 10f);
            Pass(heavy, 1f, 10f);
            light[TileMaterial.Wood].Should().BeLessThan(heavy[TileMaterial.Wood]);

            Pass(light, 0.2f, 600f);
            light[TileMaterial.Wood].Should().BeInRange(0.45f, 0.65f);
        }

        [Fact]
        public void RainEasingOffLetsThingsDryOnlyToWhatItKeepsWet()
        {
            var wetness = new SurfaceWetness();
            wetness.Reset(1f);
            Pass(wetness, 0.2f, 600f);
            wetness[TileMaterial.Stone].Should().BeInRange(0.45f, 0.65f);
        }

        [Fact]
        public void StoneDriesBeforeDirtAndAllIsDryInTheEnd()
        {
            var wetness = new SurfaceWetness();
            wetness.Reset(1f);
            Pass(wetness, 0f, _rules.Wet(TileMaterial.Stone).Dry + 1f);
            wetness[TileMaterial.Stone].Should().Be(0f);
            wetness[TileMaterial.Dirt].Should().BeGreaterThan(0.3f);
            wetness.IsWet.Should().BeTrue();

            Pass(wetness, 0f, 600f);
            wetness.IsWet.Should().BeFalse();
        }

        [Fact]
        public void WalkingKeepsThingsWetAndAJourneyDoesNot()
        {
            var wetness = new SurfaceWetness();
            wetness.MoveTo(0, 1400, 1600);
            wetness.Reset(1f);

            for (int i = 0; i < 200; i++)
            {
                wetness.MoveTo(0, 1400 + i, 1600);
            }

            wetness.IsWet.Should().BeTrue();
            wetness.MoveTo(0, 2500, 1600);
            wetness.IsWet.Should().BeFalse();

            wetness.Reset(1f);
            wetness.MoveTo(1, 2500, 1600);
            wetness.IsWet.Should().BeFalse("it is another map");
        }

        [Fact]
        public void TheTableHoldsHowEachMaterialLooks()
        {
            var wetness = new SurfaceWetness();
            var table = new Color[WorldLightRenderer.MATERIALS];
            table.Length.Should().BeGreaterThanOrEqualTo(MaterialNames.COUNT);

            wetness.Fill(table, _rules);
            table.Should().OnlyContain(c => c.R == 0 && c.G == 0);

            wetness.Reset(1f);
            wetness.Fill(table, _rules);
            WetLook stone = _rules.Wet(TileMaterial.Stone);
            Color made = table[(int)TileMaterial.Stone];
            made.Should().Be(new Color(stone.Darken, stone.Shine, stone.Sharp, 1f));
            table[WorldAnchor.PAVING].Should().Be(made, "paving is stone too");
            table[(int)TileMaterial.None].R.Should().Be(0);
            table[(int)TileMaterial.Water].R.Should().Be(0);
        }

        [Fact]
        public void TheShippedFileSaysWhatTheClientDoesByItself()
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            var shipped = new MaterialRules(settings);
            shipped.SoakSeconds.Should().Be(_rules.SoakSeconds);
            settings.PavingWords.Should().Equal(new MaterialSettings().PavingWords);
            settings.TreeWords.Should().Equal(new MaterialSettings().TreeWords);

            foreach (TileMaterial material in Enum.GetValues<TileMaterial>())
            {
                shipped.Wet(material).Should().Be(_rules.Wet(material), material.ToString());
            }
        }

        [Fact]
        public void AFileFromBeforeWetSurfacesKeepsTheirLooks()
        {
            var old = new MaterialSettings();
            old.Materials["stone"] = new MaterialProperties { Light = 0f };
            new MaterialRules(old).Wet(TileMaterial.Stone).Should().Be(_rules.Wet(TileMaterial.Stone));
        }
    }
}
