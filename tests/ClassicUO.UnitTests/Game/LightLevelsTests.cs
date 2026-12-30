// SPDX-License-Identifier: BSD-2-Clause

using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The two lighting systems of the Video options: each option counts only with its own.
    public class LightLevelsTests
    {
        private static Profile Everything(int system) => new Profile
        {
            LightingSystem = system,
            UseAlternativeLights = true,
            UseCustomLightLevel = true,
            LightLevel = 5,
            UseDarkNights = true,
            UseColoredLights = false,
            ShadowsStatics = false,
            TerrainShadowsLevel = 25,
            UseTimeOfDay = true,
            TimeOfDay = 0f,
            GlobalIllumination = 0.5f
        };

        [Fact]
        public void DynamicLightingIsTheDefaultAlsoForProfilesFromBefore()
        {
            foreach (Profile p in new[] { new Profile(), JsonSerializer.Deserialize<Profile>("{ \"UseColoredLights\": true }") })
            {
                p.DynamicLighting.Should().BeTrue();
                p.DaytimeIllumination.Should().Be(1f);
                p.NighttimeIllumination.Should().Be(1f);
                p.WeatherSystem.Should().Be(0);
                (p.ParticleEffects && p.ParticleStatics && p.ParticleSpells && p.ParticleCombat).Should().BeTrue();
            }

            JsonSerializer.Serialize(new Profile()).Should().Contain("LightingSystem").And.NotContain("DynamicLighting", "what is worked out is not saved");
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

        [Fact]
        public void DynamicLightingIgnoresTheClassicOptions()
        {
            Profile p = Everything(0);
            p.AlternativeLightsOn.Should().BeFalse();
            p.DarkNightsOn.Should().BeFalse();
            p.ColoredLightsOn.Should().BeTrue();
            p.StaticShadowsOn.Should().BeTrue();
            p.TerrainShadowsOn.Should().Be(15);
            p.FixedHour.Should().Be(0f);

            LightLevels.Overall(p, 26).Should().Be(26);
            LightLevels.Personal(p, 12).Should().Be(12);
        }

        [Fact]
        public void ClassicLightingIgnoresTheDynamicOptions()
        {
            Profile p = Everything(1);
            p.AlternativeLightsOn.Should().BeTrue();
            p.DarkNightsOn.Should().BeTrue();
            p.ColoredLightsOn.Should().BeFalse();
            p.StaticShadowsOn.Should().BeFalse();
            p.TerrainShadowsOn.Should().Be(25);
            p.FixedHour.Should().BeNull();
            ClassicUO.Game.Lighting.SkyAmbient.Strength(p, 1f).Should().Be(1f);

            LightLevels.Overall(p, 26).Should().Be(5);
            LightLevels.Personal(p, 12).Should().Be(0);

            p.LightLevelType = 1;
            LightLevels.Overall(p, 26).Should().Be(5);
            LightLevels.Overall(p, 2).Should().Be(2, "at least the level set, brighter if the server's is");

            p.UseCustomLightLevel = false;
            LightLevels.Overall(p, 26).Should().Be(26);
        }

        [Fact]
        public void SwitchingBringsTheServersLightBack()
        {
            var world = new World();
            world.Light.RealOverall = 26;
            world.Light.RealPersonal = 3;
            Profile p = Everything(1);

            LightLevels.Apply(world, p);
            TimeOfDayLight.Apply(world, p);
            world.Light.Overall.Should().Be(5);
            world.Light.HasTimeOfDayOverride.Should().BeFalse();

            p.LightingSystem = 0;
            LightLevels.Apply(world, p);
            TimeOfDayLight.Apply(world, p);
            world.Light.Overall.Should().Be(26);
            world.Light.Personal.Should().Be(3);
            world.Light.TimeOfDayLevel.Should().Be(TimeOfDayLight.NIGHT_LEVEL);
        }
    }
}
