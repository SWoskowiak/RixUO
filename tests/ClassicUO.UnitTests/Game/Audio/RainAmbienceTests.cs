// SPDX-License-Identifier: BSD-2-Clause

using System.IO;
using System.Text.Json;
using ClassicUO.Game;
using ClassicUO.Game.Audio;
using ClassicUO.Game.Particles;
using ClassicUO.UnitTests.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Audio
{
    public class RainAmbienceTests
    {
        [Fact]
        public void RainAmountFollowsTheServerAndThePreview()
        {
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 0, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 35, 40).Should().BeApproximately(0.5f, 0.001f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 70, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_STORM_APPROACH, 20, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_SNOW, 50, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_STORM_BREWING, 50, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, null, 0, 40).Should().Be(0f);

            RainAmbience.RainAmount(WeatherPreview.RainLight, null, 0, 40).Should().BeInRange(0.1f, 0.5f);
            RainAmbience.RainAmount(WeatherPreview.RainHeavy, null, 0, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.None, WeatherType.WT_RAIN, 70, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.SnowHeavy, WeatherType.WT_RAIN, 70, 40).Should().Be(0f);
        }

        private static string SoundsDirectory() => Path.Combine(ParticleTestLibrary.ShippedDataDirectory(), "..", "Sounds");

        [Fact]
        public void ShippedSettingsParse()
        {
            string json = File.ReadAllText(Path.Combine(SoundsDirectory(), RainAmbience.SETTINGS_FILE));
            RainAmbienceSettings s = JsonSerializer.Deserialize(json, AudioJsonContext.Default.RainAmbienceSettings);

            s.Should().NotBeNull();
            s.File.Should().Be("rain-ambience.mp3");
            s.HeavyVolume.Should().BeGreaterThan(s.LightVolume);
            s.IndoorVolume.Should().BeInRange(0.1f, 1f);
            s.Gain.Should().BeInRange(1f, 4.2f, "more clips the recording");
        }
    }
}
