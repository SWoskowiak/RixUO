// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Where planks lie right beside the ground the snow thins out between them.
    public class JointMapTests
    {
        private const ushort GRASS = 3, WATER = 0x00A8, PLANK = 0x07CD, WALL = 0x0100;
        private static readonly Point Corner = RoadMap.CornerFor(1000, 1000);

        // Planks from x 1000 on, at this z; land at 0 to the west of them, and a wall on it at x 997.
        private static Color[] Beside(sbyte planks, ushort land, out bool any)
        {
            bool Land(int x, int y, out ushort graphic, out sbyte z)
            {
                (graphic, z) = (land, 0);

                return true;
            }

            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(MaterialRulesTests.ShippedSettings());
            var roads = new RoadMap();
            var lands = new LandMap();

            roads.Fill(Corner, Land, (blockX, blockY, into) =>
            {
                for (int i = 0; i < 64; i++)
                {
                    int x = blockX * 8 + i % 8;

                    if (x is >= 1000 and < 1010 || x == 997)
                    {
                        into.Add(new RoadMap.Piece((byte)(i % 8), (byte)(i / 8), x == 997 ? (sbyte)0 : planks, x == 997 ? WALL : PLANK, x != 997, x == 997));
                    }
                }
            }, library.Rules);

            lands.Fill(Corner, Land, library);
            var map = new JointMap();
            any = map.Fill(roads, lands);

            return map.Tiles;
        }

        private static Color At(Color[] tiles, int x) => tiles[(1000 - Corner.Y) * RoadMap.SIZE + x - Corner.X];

        private static float From(Color tile) => (tile.R / 255f * 2f - 1f) * JointMap.FAR;

        [Fact]
        public void ItIsKnownHowFarFromTheJointAndTheHouseAPlaceIs()
        {
            Color[] tiles = Beside(-3, GRASS, out bool any);

            any.Should().BeTrue();
            From(At(tiles, 1000)).Should().BeApproximately(0.5f, 0.02f);
            From(At(tiles, 1001)).Should().BeApproximately(1.5f, 0.02f);
            From(At(tiles, 999)).Should().BeApproximately(-0.5f, 0.02f);
            From(At(tiles, 998)).Should().BeApproximately(-1.5f, 0.02f);
            (At(tiles, 998).B / 255f * JointMap.FAR).Should().BeApproximately(0.5f, 0.02f, "the wall is on the next tile");
            (At(tiles, 999).A, At(tiles, 1000).A, At(tiles, 1005).A).Should().Be(((byte)255, (byte)255, (byte)0));
        }

        [Theory]
        [InlineData(20, GRASS)] // high over the land
        [InlineData(0, WATER)]
        public void ThereIsNoneWhereTheyDoNotMeet(int planks, int land)
        {
            Color[] tiles = Beside((sbyte)planks, (ushort)land, out bool any);

            any.Should().BeFalse();
            At(tiles, 1000).A.Should().Be(0);
        }
    }
}
