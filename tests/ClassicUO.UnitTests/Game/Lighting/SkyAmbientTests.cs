// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game;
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

        [Fact]
        public void TheMoonGivesALittlePaleBlueLight()
        {
            Vector3 night = At(0f);

            night.X.Should().BeGreaterThan(NIGHT);
            night.Z.Should().BeGreaterThan(night.Y).And.BeLessThan(0.5f, "it is still quite dark");
            night.Y.Should().BeGreaterThan(night.X);

            At(0f, level: 0f).X.Should().BeGreaterThan(0.05f, "even where the server leaves no light at all");
        }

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
        public void WeatherTakesNothingFromNightSight()
        {
            At(2f, personal: 0.6f).Should().Be(new Vector3(0.6f));
            SkyAmbient.FullDay(Settings, 0f, 2f).Should().Be(Vector3.One);
        }

        [Theory]
        [InlineData(0.1f)]
        [InlineData(0.5f)]
        [InlineData(2f)]
        public void TheOptionsScaleSunAndMoonAlike(float strength)
        {
            (SkyAmbient.At(Settings, NIGHT, 0f, 0f, 2f, strength) - At(2f) * strength).Length().Should().BeLessThan(0.0001f);
            SkyAmbient.FullDay(Settings, 1f, 2f, strength).X.Should().BeApproximately(SkyAmbient.FullDay(Settings, 1f, 2f).X * strength, 0.0001f);

            // No step between dusk and full day.
            SkyAmbient.At(Settings, 1f, 0f, 1f, 0f, strength).X.Should().BeApproximately(SkyAmbient.FullDay(Settings, 1f, 0f, strength).X, 0.0001f);
        }

        [Fact]
        public void TheOptionsTakeNothingFromNightSight()
        {
            SkyAmbient.At(Settings, NIGHT, 0.6f, 0f, 0f, 0.1f).Should().Be(new Vector3(0.6f));
            SkyAmbient.FullDay(Settings, 0f, 0f, 0.1f, 0.8f).Should().Be(Vector3.One);
            SkyAmbient.FullDay(Settings, 1f, 0f, 0.1f, 0.8f).Should().Be(new Vector3(0.8f), "a day turned down is seen by it too");
            SkyAmbient.FullDay(Settings, 1f, 2f, 1f, 0.9f).Should().Be(SkyAmbient.FullDay(Settings, 1f, 2f), "at 1 all is as without the option");
        }

        [Fact]
        public void TheStrengthStaysInItsRange()
        {
            SkyAmbient.Strength(null, 1f).Should().Be(1f);
            var profile = new Profile { DaytimeIllumination = 0f, NighttimeIllumination = 50f };
            SkyAmbient.Strength(profile, 1f).Should().BeApproximately(SkyAmbient.MIN_STRENGTH, 0.0001f);
            SkyAmbient.Strength(profile, 0f).Should().Be(SkyAmbient.MAX_STRENGTH);
            SkyAmbient.Strength(new Profile { DaytimeIllumination = float.NaN }, 1f).Should().Be(1f);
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

        [Fact]
        public void HeavyWeatherSoftensTheSunsShadows()
        {
            SkyAmbient.ShadowCut(Settings, 0f).Should().Be(0f);
            SkyAmbient.ShadowCut(Settings, 1f).Should().Be(0f, "light rain leaves them as they are");
            SkyAmbient.ShadowCut(Settings, 1.5f).Should().BeApproximately(0.3f, 0.0001f, "they fade as clouds gather");
            SkyAmbient.ShadowCut(Settings, 2f).Should().BeApproximately(0.6f, 0.0001f);
            SkyAmbient.ShadowCut(new WorldLightSettings { WeatherLight = false }, 2f).Should().Be(0f);

            SkyAmbient.ShadowSoftness(Settings, 1f).Should().Be(Settings.SunSoftness);
            SkyAmbient.ShadowSoftness(Settings, 2f).Should().BeGreaterThan(Settings.SunSoftness * 2f);
        }

        [Fact]
        public void EachPartCanBeTurnedOff()
        {
            var off = new WorldLightSettings { Moonlight = false, WeatherLight = false };

            SkyAmbient.At(off, NIGHT, 0f, 0f, 2f).Should().Be(new Vector3(NIGHT));
            SkyAmbient.FullDay(off, 1f, 2f).Should().Be(Vector3.One);
        }

        [Fact]
        public void CloudsGatherOverSomeSecondsAndClearAgain()
        {
            float cover = SkyAmbient.Ease(0f, (float)WeatherCover.Heavy, 1f);
            cover.Should().BeInRange(0.1f, 1f);
            SkyAmbient.Cut(Settings, 0f, cover).Should().BeInRange(0.01f, 0.24f);

            SkyAmbient.Ease(cover, (float)WeatherCover.Heavy, 60f).Should().Be(2f);
            SkyAmbient.Ease(cover, (float)WeatherCover.None, 60f).Should().Be(0f);
        }

        [Theory]
        [InlineData((int)WeatherType.WT_RAIN, 10, (int)WeatherCover.Light)]
        [InlineData((int)WeatherType.WT_RAIN, 40, (int)WeatherCover.Heavy)]
        [InlineData((int)WeatherType.WT_SNOW, 39, (int)WeatherCover.Light)]
        [InlineData((int)WeatherType.WT_SNOW, 70, (int)WeatherCover.Heavy)]
        [InlineData((int)WeatherType.WT_STORM_APPROACH, 10, (int)WeatherCover.Heavy)]
        [InlineData((int)WeatherType.WT_STORM_BREWING, 70, (int)WeatherCover.None)]
        [InlineData((int)WeatherType.WT_RAIN, 0, (int)WeatherCover.None)]
        public void TheServersWeatherIsLightOrHeavyAsItIsDrawn(int type, byte count, int want)
        {
            var weather = new ParticleWeather(null);

            ((int)weather.Cover(WeatherPreview.Server, (WeatherType)type, count, 40, out bool snow)).Should().Be(want);
            snow.Should().Be(type == (int)WeatherType.WT_SNOW, "snow takes nothing from the light");
            weather.Cover(WeatherPreview.None, (WeatherType)type, count, 40, out _).Should().Be(WeatherCover.None, "the preview shows no weather");
            weather.Cover(WeatherPreview.SnowHeavy, null, 0, 40, out snow).Should().Be(WeatherCover.Heavy);
            snow.Should().BeTrue();
        }
    }
}
