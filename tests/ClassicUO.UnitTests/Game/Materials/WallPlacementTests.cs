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

        [Fact]
        public void AWindowOpensAtTheUsualHeightAndAsFarAsItsArtIsClear()
        {
            // One column of wall 80 pixels (20 z) tall, clear over the given heights in pixels.
            static (int, int) Opening(int from, int to)
            {
                bool[] art = new bool[80];

                for (int up = 0; up < 80; up++)
                {
                    art[79 - up] = up < from || up >= to;
                }

                return WallPlacement.Opening(art, 1, 80, 20);
            }

            Opening(0, 0).Should().Be((WallPlacement.SILL, WallPlacement.HEAD), "stained glass is painted");
            Opening(40, 48).Should().Be((WallPlacement.SILL, WallPlacement.HEAD), "a thick wall's ledge hides the rest");
            Opening(8, 72).Should().Be((2, 18), "a tall one");
        }

        [Fact]
        public void BothSidesMakeACorner()
        {
            WallPlacement.Classify(Wall(south: true, east: true), W, H, TILE_HEIGHT).Should().Be(WallEdge.Corner);
        }

        [Fact]
        public void APostInTheMiddleIsOnNoEdge()
        {
            var mask = new bool[W * H];

            for (int y = 10; y < H; y++)
            {
                for (int x = 16; x < 28; x++)
                {
                    mask[y * W + x] = true;
                }
            }

            WallPlacement.Classify(mask, W, H, TILE_HEIGHT).Should().Be(WallEdge.None);
        }

        [Fact]
        public void ArtTooNarrowOrWideForATileIsOnNoEdge()
        {
            WallPlacement.Classify(new bool[20 * H], 20, H, TILE_HEIGHT).Should().Be(WallEdge.None);
            WallPlacement.Classify(new bool[100 * H], 100, H, TILE_HEIGHT).Should().Be(WallEdge.None);
        }

        // A south wall whose art leaves the columns openFrom..openTo empty below z openTop: an arch.
        private static bool[] Arch(int openFrom, int openTo, int openTop)
        {
            bool[] mask = Wall(south: true, east: false);

            for (int c = openFrom; c <= openTo; c++)
            {
                int baseRow = (int)MathF.Round(WallPlacement.BaseRow(c, H, east: false));

                for (int r = 0; r < openTop * 4; r++)
                {
                    mask[(baseRow - r) * W + c] = false;
                }
            }

            return mask;
        }

        [Fact]
        public void ArtLyingOnItsTileDoesNotRiseAndAFlowerDoes()
        {
            var tile = new bool[44 * 44];
            var flower = new bool[44 * 47];

            for (int y = 0; y < 44; y++)
            {
                for (int x = 0; x < 44; x++)
                {
                    tile[y * 44 + x] = MathF.Abs(x - 21.5f) + MathF.Abs(y - 21.5f) <= 22f;
                }
            }

            // Leaves across the tile, heads in its upper corners.
            for (int y = 3; y < 47; y++)
            {
                for (int x = 0; x < 44; x++)
                {
                    flower[y * 44 + x] = tile[(y - 3) * 44 + x] || y < 14 && (x < 8 || x > 36);
                }
            }

            WallPlacement.Rising(tile, 44, 44).Should().Be(0f);
            WallPlacement.Rising(flower, 44, 47).Should().BeGreaterThan(0.05f);
            WallPlacement.Rising(ReadOnlySpan<bool>.Empty, 0, 0).Should().Be(0f);
        }

        [Fact]
        public void AWallsArtFillsItsOwnEdgeOnly()
        {
            WallPlacement.ArtEdge(Wall(south: true, east: false), W, H, TILE_HEIGHT).Should().Be(WallEdge.South);
            WallPlacement.ArtEdge(Wall(south: false, east: true), W, H, TILE_HEIGHT).Should().Be(WallEdge.East);
            WallPlacement.ArtEdge(Wall(south: true, east: true), W, H, TILE_HEIGHT).Should().Be(WallEdge.Corner);
            WallPlacement.ArtEdge(new bool[W * H], W, H, TILE_HEIGHT).Should().Be(WallEdge.None);
        }

        [Fact]
        public void AnArchIsNoWallButStandsOnItsEdgeByItsLintel()
        {
            // Open across the whole edge below z 12.
            bool[] arch = Arch(1, 20, 12);

            WallPlacement.Classify(arch, W, H, TILE_HEIGHT).Should().Be(WallEdge.None);
            WallPlacement.ArtEdge(arch, W, H, TILE_HEIGHT).Should().Be(WallEdge.South);
        }
    }
}
