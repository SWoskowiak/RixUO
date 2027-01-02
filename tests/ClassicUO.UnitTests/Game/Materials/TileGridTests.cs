// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // The grid answers how much light gets from one point to another past walls (on tiles' front
    // edges) and trees (across their tiles), and what one stands on.
    public class TileGridTests
    {
        private sealed class Pieces : ITilePieceSource
        {
            public readonly Dictionary<(int, int), List<TilePiece>> Tiles = new Dictionary<(int, int), List<TilePiece>>();

            public int Version { get; set; }

            public void Add(int x, int y, TilePiece p)
            {
                if (!Tiles.TryGetValue((x, y), out List<TilePiece> list))
                {
                    Tiles[(x, y)] = list = new List<TilePiece>();
                }

                list.Add(p);
            }

            public void Collect(int x, int y, List<TilePiece> into)
            {
                if (Tiles.TryGetValue((x, y), out List<TilePiece> list))
                {
                    into.AddRange(list);
                }
            }
        }

        private static TilePiece Wall(WallEdge edge, float light = 0f, sbyte z = 0, byte height = 20) =>
            new TilePiece { Z = z, Height = height, Material = TileMaterial.Stone, Block = LightBlock.Edge, Edge = edge, Light = light };

        private static (TileGrid, Pieces) Grid()
        {
            var pieces = new Pieces();
            uint now = 1000;

            return (new TileGrid(pieces, () => now), pieces);
        }

        [Fact]
        public void AFireWarmsNothingOnAFloorRightOverIt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            var floor = new TilePiece { Z = 20, IsSurface = true, IsFloor = true, Light = 1f };
            const float high = 14f; // the shader warms what is less than this higher or lower

            // A torch at z 13 under a walkway at z 20.
            pieces.Add(10, 10, floor);
            Microsoft.Xna.Framework.Vector4 torch = SnowFires.WarmFrom(grid, 10, 10, 13, 0.6f);

            (20f - torch.Z).Should().BeGreaterThanOrEqualTo(high);
            (torch.Z - 0f).Should().BeInRange(0f, high, "the ground under it is still warm");

            // Outside: what lies behind its wall, a floor or a roof, is warmed as before, and so is a roof over it.
            pieces.Add(19, 20, Wall(WallEdge.East));
            pieces.Add(19, 20, floor);
            pieces.Add(20, 20, new TilePiece { Z = 20, Height = 3, IsRoof = true, Light = 1f });
            SnowFires.WarmFrom(grid, 20, 20, 13, 0.6f).Should().Be(new Microsoft.Xna.Framework.Vector4(20, 20, 13, 0.6f));

            // One that melts only over it: that roof, from its lowest edge on, and nothing under the walkway.
            pieces.Add(21, 20, new TilePiece { Z = 26, Height = 3, IsRoof = true, Light = 1f });
            SnowFires.WarmFrom(grid, 20, 20, 13, 0.6f, above: true).Should().Be(new Microsoft.Xna.Framework.Vector4(20, 20, 20, -0.6f));
            SnowFires.WarmFrom(grid, 10, 10, 13, 0.6f, above: true).W.Should().Be(0f);

            // On a floor, and under one a storey over it.
            pieces.Add(50, 50, floor);
            SnowFires.WarmFrom(grid, 50, 50, 20, 3f).Z.Should().Be(20f);
            SnowFires.WarmFrom(grid, 50, 50, 0, 3f).Z.Should().Be(0f);
        }

        [Fact]
        public void NothingInTheWayLetsAllLightThrough()
        {
            (TileGrid grid, _) = Grid();

            grid.Transmission(10, 10, 8, 14, 7, 0).Should().Be(1f);
        }

        [Fact]
        public void AWallOnASouthEdgeStopsLightCrossingIt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.South));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(0f, "from the south, across the wall, to the north");
            grid.Transmission(10, 10, 8, 10, 9, 0).Should().Be(1f, "the wall is on the south edge, not the north");
            grid.Transmission(10, 11, 8, 12, 11, 0).Should().Be(1f, "along the wall's front");
        }

        [Fact]
        public void AWindowLetsThroughWhatItsLightSays()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.South, light: 0.85f));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().BeApproximately(0.85f, 0.01f);
        }

        private static TilePiece Floor(sbyte z) => new TilePiece { Z = z, Material = TileMaterial.Stone, IsSurface = true, IsFloor = true };

        [Fact]
        public void LightInsideDoesNotSlipUnderAWallsFoot()
        {
            // A ground-floor wall on its floor at z 6; inside a lamp at z 13, outside a step at z -2.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Wall(WallEdge.South, z: 6, height: 20));

            grid.Transmission(10, 9, 13, 10, 12, -2).Should().Be(0f, "the foundation under the wall");
        }

        [Fact]
        public void ALightUpstairsDoesNotReachTheStoreyBelow()
        {
            // An upper floor at z 26 over tiles 10..12 (x), a patio floor at z 6 under all of 10..16.
            (TileGrid grid, Pieces pieces) = Grid();

            for (int x = 10; x <= 16; x++)
            {
                pieces.Add(x, 10, Floor(6));

                if (x <= 12)
                {
                    pieces.Add(x, 10, Floor(26));
                }
            }

            grid.Transmission(11, 10, 32, 11, 10, 6).Should().Be(0f, "straight down, a storey below");
            grid.Transmission(12, 10, 32, 16, 10, 6).Should().Be(0f, "past the floor's edge too: by height alone");
            grid.Transmission(11, 10, 32, 14, 10, 32).Should().Be(1f, "along its own storey");
            grid.Transmission(11, 10, 13, 13, 10, 6).Should().Be(1f, "the storey below lights itself");
            grid.HouseFloorUnder(11, 10, 32).Should().Be(26f);
            grid.HouseFloorUnder(11, 10, 13).Should().Be(6f);
        }

        private static TilePiece Door(WallEdge edge) => new TilePiece { Z = 0, Height = 20, Material = TileMaterial.Wood, Block = LightBlock.Edge, Edge = edge, Light = 0f, IsDoor = true };

        [Fact]
        public void AShutDoorInTheWallStopsLight()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(4, 5, Wall(WallEdge.South));
            pieces.Add(5, 5, Door(WallEdge.South));
            pieces.Add(6, 5, Wall(WallEdge.South));

            grid.Transmission(5, 7, 8, 5, 4, 0).Should().Be(0f);
        }
    }
}
