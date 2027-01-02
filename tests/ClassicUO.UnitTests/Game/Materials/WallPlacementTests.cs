// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // UO walls stand on the front edges of their tile: the south edge is the lower left side of the
    // diamond at the bottom of the art, the east edge the lower right side.
    public class WallPlacementTests
    {
        private const int W = 44;
        private const int H = 107;
        private const int TILE_HEIGHT = 20;

        private static bool[] Wall(bool south, bool east)
        {
            var mask = new bool[W * H];

            for (int c = 0; c < W; c++)
            {
                bool onSouth = south && c <= 21;
                bool onEast = east && c >= 22;

                if (!onSouth && !onEast)
                {
                    continue;
                }

                int baseRow = (int)MathF.Round(WallPlacement.BaseRow(c, H, east: !onSouth));

                for (int r = 0; r < TILE_HEIGHT * 4 && baseRow - r >= 0; r++)
                {
                    mask[(baseRow - r) * W + c] = true;
                }
            }

            return mask;
        }

        [Fact]
        public void AWallAlongTheLowerLeftSideStandsOnTheSouthEdge()
        {
            WallPlacement.Classify(Wall(south: true, east: false), W, H, TILE_HEIGHT).Should().Be(WallEdge.South);
        }

        [Fact]
        public void AWallAlongTheLowerRightSideStandsOnTheEastEdge()
        {
            WallPlacement.Classify(Wall(south: false, east: true), W, H, TILE_HEIGHT).Should().Be(WallEdge.East);
        }
    }
}
