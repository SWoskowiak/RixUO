// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Snow ends at the edges of banks by how the land truly lies there, not by how it is shaded.
    public class LandMapTests
    {
        private const ushort GRASS = 3, BANK = 0x0095, ROCK = 0x22C, WATER = 0x00A8;
        private static readonly Point Corner = RoadMap.CornerFor(1000, 1000);

        private static MaterialLibrary Library()
        {
            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(MaterialRulesTests.ShippedSettings());

            return library;
        }

        private static MountainSnow.LandAt Land(Func<int, int, ushort> graphic, Func<int, int, int> height) =>
            (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (graphic(x, y), (sbyte)height(x, y));

                return true;
            };

        private static Color At(int x, int y, Func<int, int, ushort> graphic, Func<int, int, int> height)
        {
            var map = new LandMap();
            map.Fill(Corner, Land(graphic, height), Library());

            return map.Tiles[(y - Corner.Y) * RoadMap.SIZE + x - Corner.X];
        }

        // Flat land at z 20 that falls to 0 over the tile at x 1000, and is flat again past it.
        private static int Cliff(int x, int y) => x <= 1000 ? 20 : 0;

        [Fact]
        public void ABankIsBareAndTheGroundBesideItIsAsFlatAsAny()
        {
            static ushort Drawn(int x, int y) => x == 1000 ? BANK : GRASS;

            At(1000, 1000, Drawn, Cliff).Should().Be(new Color((byte)255, (byte)0, (byte)148, (byte)255));
            At(999, 1000, Drawn, Cliff).Should().Be(new Color((byte)0, (byte)0, (byte)148, (byte)255));
            At(1001, 1000, Drawn, Cliff).Should().Be(new Color((byte)0, (byte)0, (byte)128, (byte)255));
        }

        [Fact]
        public void WalkingOnReadsOnlyTheLandThatIsNew()
        {
            int read = 0;
            static int Hills(int x, int y) => (x * 7 + y * 13) % 23 - 11;
            static ushort Drawn(int x, int y) => (x + y * 3) % 5 == 0 ? BANK : (x * y) % 11 == 0 ? WATER : GRASS;

            MountainSnow.LandAt land = Land((x, y) =>
            {
                read++;

                return Drawn(x, y);
            }, Hills);

            MaterialLibrary library = Library();
            var map = new LandMap();
            map.Fill(Corner, land, library);
            int all = read;
            read = 0;

            Point next = Corner + new Point(16, -16);
            map.Fill(next, land, library);
            read.Should().BeLessThan(all / 4);

            var fresh = new LandMap();
            fresh.Fill(next, land, library);
            map.Tiles.Should().Equal(fresh.Tiles);
        }
    }
}
