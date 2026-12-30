using ClassicUO.Configuration;
using ClassicUO.Game.Managers;
using ClassicUO.IO.Audio;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Audio
{
    public class WeatherVolumeTests
    {
        private const float CLOSE = 0.0001f;

        private static Profile With(int sound, int weather, bool enabled = true)
        {
            return new Profile { EnableSound = enabled, SoundVolume = sound, WeatherVolume = weather };
        }

        [Fact]
        public void TheWeatherBarScalesTheRainAndTheWeathersOwnSounds()
        {
            Profile full = With(80, 100), half = With(80, 50);

            AudioManager.RainVolume(half).Should().BeApproximately(AudioManager.RainVolume(full) / 2f, CLOSE);
            AudioManager.SoundVolume(half, true).Should().BeApproximately(AudioManager.SoundVolume(full, true) / 2f, CLOSE);
            AudioManager.SoundVolume(half, false).Should().Be(AudioManager.SoundVolume(full, false), "a sword is no weather");
        }

        [Fact]
        public void AtNothingTheWeatherIsSilent()
        {
            AudioManager.RainVolume(With(100, 0)).Should().Be(0f);
            AudioManager.SoundVolume(With(100, 0), true).Should().Be(0f);
            AudioManager.SoundVolume(With(100, 0), false).Should().BeGreaterThan(0f);
        }

        [Fact]
        public void WithSoundsOffSoIsTheWeather()
        {
            AudioManager.RainVolume(With(100, 100, false)).Should().Be(0f);
            AudioManager.SoundVolume(With(100, 100, false), true).Should().Be(0f);
        }

        [Fact]
        public void ThunderAlreadyPlayingFollowsTheBar()
        {
            var thunder = new UOSound("thunder", 0x28, new byte[64]) { IsWeather = true, Falloff = 0.5f };
            var sword = new UOSound("sword", 0x23B, new byte[64]);

            AudioManager.UpdateVolume(thunder, With(100, 25));
            AudioManager.UpdateVolume(sword, With(100, 25));

            thunder.Volume.Should().BeApproximately(sword.Volume / 4f, CLOSE);
            thunder.VolumeFactor.Should().BeApproximately(thunder.Volume / 2f, CLOSE, "it's as far off as it was");
        }
    }
}
