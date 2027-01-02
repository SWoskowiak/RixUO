// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // The sky's light over the whole world: moonlight at night, and what rain and snow keep off.
    public class SkyAmbientTests
    {
        private const float NIGHT = 6f / 32f; // what the server's usual night leaves
        private static readonly WorldLightSettings Settings = new WorldLightSettings { MoonLevel = 0.2f };

        private static Vector3 At(float cover, float daylight = 0f, float level = NIGHT, float personal = 0f) =>
            SkyAmbient.At(Settings, level, personal, daylight, cover);

        [Theory]
        [InlineData((int)WeatherCover.Light, 0.75f, 0.8f)]
        [InlineData((int)WeatherCover.Heavy, 0.5f, 0.7f)]
        public void WeatherKeepsOffItsShare(int cover, float night, float day)
        {
            (At(cover) - At(0f) * night).Length().Should().BeLessThan(0.0001f);
            SkyAmbient.FullDay(Settings, 1f, cover).X.Should().BeApproximately(day, 0.0001f);

            // The last of the day before dusk goes over into it without a step.
            At(cover, daylight: 1f, level: 1f).X.Should().BeApproximately(day, 0.0001f);
        }

        [Fact]
        public void AClearDayIsAsItWas()
        {
            SkyAmbient.FullDay(Settings, 1f, 0f).Should().Be(Vector3.One);
            At(0f, daylight: 1f, level: 1f).Should().Be(Vector3.One);
        }

        [Fact]
        public void DayAndNightHaveAStrengthEach()
        {
            var profile = new Profile { DaytimeIllumination = 0.8f, NighttimeIllumination = 1.6f };
            SkyAmbient.Strength(profile, 1f).Should().Be(0.8f);
            SkyAmbient.Strength(profile, 0f).Should().Be(1.6f);
            SkyAmbient.Strength(profile, 0.5f).Should().BeApproximately(1.2f, 0.0001f, "dusk goes from one to the other");

            profile.LightingSystem = 1;
            SkyAmbient.Strength(profile, 0f).Should().Be(1f, "ClassicUO's lighting has neither");
        }
    }
}
