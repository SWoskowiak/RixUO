// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Particles;
using ClassicUO.Game.Scenes;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // Windows glow in proportion to the light reaching them from lights inside on their floor.
    public class WindowGlowTests
    {
        private static LightPoint Light(float x, float y, float z, float radius, float intensity = 1f) => new LightPoint(x, y, z, radius, intensity);

        [Fact]
        public void LightFadesWithDistanceOverItsReach()
        {
            const float R = 1.5f;
            float reach = 100f * R;

            WindowGlow.From(Light(10, 10, 0, 100), 10, 10, 0, 1.5f).Should().BeApproximately(1f, 1e-4f, "at the window");

            // One tile along x is (22, 22) on screen: about 31 pixels.
            float d = 31.1127f;
            WindowGlow.From(Light(11, 10, 0, 100), 10, 10, 0, 1.5f).Should().BeApproximately(1f - d / reach, 1e-3f);
            WindowGlow.From(Light(13, 10, 0, 100), 10, 10, 0, 1.5f).Should().BeApproximately(1f - 3 * d / reach, 1e-3f);
            WindowGlow.From(Light(20, 10, 0, 100), 10, 10, 0, 1.5f).Should().Be(0f, "out of its reach");
        }

        [Fact]
        public void BiggerAndBrighterLightsReachFurther()
        {
            float candle = WindowGlow.From(Light(13, 10, 0, 55), 10, 10, 0, 1.5f);
            float torch = WindowGlow.From(Light(13, 10, 0, 150), 10, 10, 0, 1.5f);
            float dim = WindowGlow.From(Light(13, 10, 0, 150, 0.5f), 10, 10, 0, 1.5f);

            candle.Should().Be(0f, "a candle's light does not reach three tiles");
            torch.Should().BeGreaterThan(0.5f);
            dim.Should().BeApproximately(torch * 0.5f, 1e-4f, "half the intensity, half the light");
        }

        [Fact]
        public void OnlyLightsOnTheWindowsFloorCount()
        {
            WindowGlow.From(Light(11, 10, 26, 150), 10, 10, 6, 1.5f).Should().Be(0f, "a light upstairs");
            WindowGlow.From(Light(11, 10, -14, 150), 10, 10, 6, 1.5f).Should().Be(0f, "a light downstairs");
            WindowGlow.From(Light(11, 10, 9, 150), 10, 10, 6, 1.5f).Should().BeGreaterThan(0f, "a candle on a table");
        }

        [Fact]
        public void TheGlowSumsUpToItsMost()
        {
            WindowGlow.Strength(0f, 1f, 0.6f).Should().Be(0f);
            WindowGlow.Strength(0.2f, 1.5f, 0.6f).Should().BeApproximately(0.3f, 1e-5f);
            WindowGlow.Strength(5f, 1f, 0.6f).Should().Be(0.6f, "a well-lit room glows no brighter than the most");
            WindowGlow.Strength(5f, 1f, 3f).Should().Be(1f, "never brighter than the classic full glow");
        }
    }
}
