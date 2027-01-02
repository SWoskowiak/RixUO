// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Mountains are bare at their foot and white higher up, however their tiles jump up and down.
    public class RockMapTests
    {
        private const ushort GRASS = 3, ROCK = 0x22C;
        private static readonly Point Corner = RoadMap.CornerFor(1000, 1000);

        private static MaterialLibrary Library(Action<MountainRule> change = null)
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            change?.Invoke(settings.Mountains);
            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(settings);

            return library;
        }

        private static MountainSnow.LandAt Land(Func<int, int, ushort> graphic, Func<int, int, int> height) =>
            (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (graphic(x, y), (sbyte)height(x, y));

                return true;
            };

        private static ushort Slope(int x, int y) => x >= 1000 ? ROCK : GRASS;

        // From grass at z 0 up to 45 over five tiles, and then up and down at random by up to 10.
        private static int Peaks(int x, int y) => x < 1000 ? 0 : Math.Min((x - 999) * 9, 45) + (x >= 1005 ? (x * 7919 + y * 104729) % 21 - 10 : 0);

        private static Color At(RockMap map, int x, int y) => map.Tiles[(y - Corner.Y) * RoadMap.SIZE + x - Corner.X];

        // How far up it is from bare (0) to white (1).
        private static float Up(RockMap map, int x, int y) => At(map, x, y).R / 255f * 2f - 0.5f;

        [Fact]
        public void WhereThereIsNoMountainThereIsNoMap()
        {
            new RockMap().Fill(Corner, Land((_, _) => GRASS, (_, _) => 20), Library()).Should().BeFalse();
        }

        [Fact]
        public void TheFootIsBareAndThePeaksAreWhite()
        {
            var map = new RockMap();
            map.Fill(Corner, Land(Slope, Peaks), Library()).Should().BeTrue();

            Up(map, 1000, 1000).Should().BeLessThan(0.1f);

            // None for two tiles in, however high they are.
            At(map, 1000, 1000).B.Should().Be(0);
            At(map, 1001, 1000).B.Should().Be(0);
            At(map, 1004, 1000).B.Should().Be(255);

            // The last tile of grass is pulled up the side by its corners: what climbs begins where it does.
            At(map, 999, 1000).A.Should().Be(0);
            At(map, 1000, 1000).A.Should().Be(255);

            for (int y = 990; y < 1010; y++)
            {
                for (int x = 1012; x < 1030; x++)
                {
                    Up(map, x, y).Should().BeGreaterThan(0.9f);
                }
            }
        }
    }
}
