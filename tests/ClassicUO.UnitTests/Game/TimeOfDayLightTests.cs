// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class TimeOfDayLightTests
    {
        [Theory]
        [InlineData(0f, TimeOfDayLight.NIGHT_LEVEL)]
        [InlineData(3f, TimeOfDayLight.NIGHT_LEVEL)]
        [InlineData(12f, 0)]
        [InlineData(18.75f, 0)]
        [InlineData(22f, TimeOfDayLight.NIGHT_LEVEL)]
        [InlineData(24f, TimeOfDayLight.NIGHT_LEVEL)]
        public void DayIsBrightNightIsDark(float hour, int expected)
        {
            TimeOfDayLight.LevelAt(hour).Should().Be(expected);
        }

        [Fact]
        public void DawnAndDuskChangeGradually()
        {
            int previous = TimeOfDayLight.LevelAt(5f);

            for (float h = 5.25f; h <= 7f; h += 0.25f)
            {
                int level = TimeOfDayLight.LevelAt(h);
                level.Should().BeLessThanOrEqualTo(previous, $"it only gets brighter during dawn ({h})");
                previous = level;
            }

            TimeOfDayLight.LevelAt(6f).Should().BeInRange(10, 16, "dawn is half lit");
            TimeOfDayLight.LevelAt(20f).Should().BeInRange(10, 16, "dusk is half lit");
        }

        [Theory]
        [InlineData(0f, "00:00")]
        [InlineData(6.25f, "06:15")]
        [InlineData(23.75f, "23:45")]
        [InlineData(-1f, "23:00")]
        public void FormatsAsClockTime(float hours, string expected)
        {
            TimeOfDayLight.Format(hours).Should().Be(expected);
        }

        [Fact]
        public void SliderStepsRoundTrip()
        {
            TimeOfDayLight.StepFromHours(TimeOfDayLight.HoursFromStep(37)).Should().Be(37);
            TimeOfDayLight.HoursFromStep(TimeOfDayLight.MAX_STEP).Should().Be(23.75f);
        }

        [Fact]
        public void PreviewOverridesServerLightAndRestoresItWhenTurnedOff()
        {
            var light = new IsometricLight { Overall = 0, Personal = 0 };
            float serverDay = light.IsometricLevel;

            light.TimeOfDayLevel = TimeOfDayLight.NIGHT_LEVEL;
            light.IsometricLevel.Should().BeLessThan(serverDay);

            light.Overall = 0; // a server light packet arriving during the preview
            light.IsometricLevel.Should().Be((32 - TimeOfDayLight.NIGHT_LEVEL) * 0.03125f);

            light.TimeOfDayLevel = -1;
            light.HasTimeOfDayOverride.Should().BeFalse();
            light.IsometricLevel.Should().Be(serverDay);
        }

        [Fact]
        public void ApplyFollowsTheProfile()
        {
            var world = new World();
            var profile = new Profile { UseTimeOfDay = true, TimeOfDay = 0f };

            TimeOfDayLight.Apply(world, profile);
            world.Light.TimeOfDayLevel.Should().Be(TimeOfDayLight.NIGHT_LEVEL);

            profile.UseTimeOfDay = false;
            TimeOfDayLight.Apply(world, profile);
            world.Light.HasTimeOfDayOverride.Should().BeFalse();
        }
    }
}
