// SPDX-License-Identifier: BSD-2-Clause

using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The two lighting systems of the Video options: each option counts only with its own.
    public class LightLevelsTests
    {
        [Fact]
        public void DynamicLightingIsTheDefaultAlsoForProfilesFromBefore()
        {
            foreach (Profile p in new[] { new Profile(), JsonSerializer.Deserialize<Profile>("{ \"UseColoredLights\": true }") })
            {
                (p.RixUOGraphics && p.DynamicLighting).Should().BeTrue();
                p.DaytimeIllumination.Should().Be(1f);
                p.NighttimeIllumination.Should().Be(1f);
                p.WeatherSystem.Should().Be(0);
                (p.ParticleEffects && p.ParticleStatics && p.ParticleSpells && p.ParticleCombat).Should().BeTrue();
            }

            JsonSerializer.Serialize(new Profile()).Should().Contain("LightingSystem").And.NotContain("DynamicLighting", "what is worked out is not saved");
        }

        [Fact]
        public void WithoutRixUOGraphicsAllIsClassicAndTheOptionsAreKept()
        {
            var p = new Profile { UseCustomLightLevel = true, AnimatedWaterEffect = true, UseTimeOfDay = true };

            p.RixUOGraphics = false;
            (p.DynamicLighting || p.MovingWaterOn || p.ParticleEffectsOn || p.StaticsCacheOn || p.FixedHour != null).Should().BeFalse();
            (p.CustomLightLevelOn && p.StretchesWater).Should().BeTrue("ClassicUO's options count again");
            ParticleWeather.Choice(p).Should().Be(WeatherPreview.Classic);

            p.RixUOGraphics = true;
            (p.DynamicLighting && p.MovingWaterOn && p.ParticleEffectsOn && p.StaticsCacheOn && p.FixedHour != null).Should().BeTrue();
            (p.CustomLightLevelOn || p.StretchesWater).Should().BeFalse();
            ParticleWeather.Choice(p).Should().Be(WeatherPreview.Biomes);
        }

        [Fact]
        public void AnIlluminationFromBeforeCountsForDayAndNight()
        {
            Profile p = JsonSerializer.Deserialize("{ \"global_illumination\": 1.5 }", ProfileJsonContext.DefaultToUse.Profile);
            p.DaytimeIllumination.Should().Be(1.5f);
            p.NighttimeIllumination.Should().Be(1.5f);

            p.NighttimeIllumination = 0.5f;
            string json = JsonSerializer.Serialize(p, ProfileJsonContext.DefaultToUse.Profile);
            json.Should().Contain("nighttime_illumination").And.NotContain("global_illumination", "it would set both again");
            p = JsonSerializer.Deserialize(json, ProfileJsonContext.DefaultToUse.Profile);
            p.DaytimeIllumination.Should().Be(1.5f);
            p.NighttimeIllumination.Should().Be(0.5f);
        }
    }
}
