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

        private static TilePiece Tree(float light = 0.5f) =>
            new TilePiece { Z = 0, Height = 30, Material = TileMaterial.Foliage, Block = LightBlock.Centre, Light = light };

        private static (TileGrid, Pieces) Grid()
        {
            var pieces = new Pieces();
            uint now = 1000;

            return (new TileGrid(pieces, () => now), pieces);
        }

        private static TilePiece Lamp(sbyte z) => new TilePiece { Z = z, Height = 5, IsLamp = true, Light = 1f };

        // A parapet over a flat roof: a wall, and a block to stand on (so low that it counts as a floor) on it.
        private static void Parapet(Pieces pieces)
        {
            TilePiece wall = Wall(WallEdge.East, z: 26, height: 3);
            wall.Ledge = WallEdge.East;
            wall.LedgeHeight = 3;
            pieces.Add(10, 10, wall);
            pieces.Add(10, 10, new TilePiece { Z = 29, Height = 1, Material = TileMaterial.Stone, IsSurface = true, IsFloor = true, Ledge = WallEdge.East, LedgeHeight = 3, Light = 1f });
        }

        [Fact]
        public void ALampOnTopOfAWallShinesFromOverIt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            Parapet(pieces);
            pieces.Add(10, 10, Lamp(32));

            float x = 10f, y = 10f;
            grid.LightOrigin(10, 10, 37, ref x, ref y, onWall: false);

            x.Should().BeInRange(10.55f, 10.7f, "just in front of the wall's face, so the stones under it are lit");
            y.Should().Be(10f);
        }

        [Fact]
        public void OtherLampsStayInTheMiddleOfTheirTile()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            Parapet(pieces);
            pieces.Add(10, 10, Lamp(20));
            pieces.Add(20, 20, Lamp(0));

            // On the floor a wall's top ends at, over the room it closes.
            TilePiece wall = Wall(WallEdge.East, z: 6);
            wall.Ledge = WallEdge.East;
            wall.LedgeHeight = 20;
            pieces.Add(30, 30, wall);
            pieces.Add(30, 30, new TilePiece { Z = 26, IsSurface = true, IsFloor = true, Light = 1f });
            pieces.Add(30, 30, Lamp(26));

            foreach ((int tile, float z) in new[] { (10, 25f), (20, 5f), (30, 31f) })
            {
                float x = tile, y = tile;
                grid.LightOrigin(tile, tile, z, ref x, ref y);
                x.Should().Be(tile);
                y.Should().Be(tile);
            }
        }

        [Fact]
        public void AColumnOnOneEdgeStopsLightOnlyInLineWithAWall()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            TilePiece column = Wall(WallEdge.East);
            column.IsPost = true;
            pieces.Add(10, 10, column);

            grid.Transmission(10, 10, 10, 12, 10, 5).Should().Be(1f, "it stands alone");
            grid.WallBeside(10, 10, 0, 20).Should().BeFalse();

            pieces.Add(10, 11, Wall(WallEdge.East));
            pieces.Version++;

            grid.Transmission(10, 10, 10, 12, 10, 5).Should().Be(0f, "the wall goes on from it");
            grid.WallBeside(10, 10, 0, 20).Should().BeTrue();
            grid.WallBeside(10, 10, 20, 40).Should().BeFalse("the wall ends under it");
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

            // On a floor, and under one a storey over it.
            pieces.Add(50, 50, floor);
            SnowFires.WarmFrom(grid, 50, 50, 20, 3f).Z.Should().Be(20f);
            SnowFires.WarmFrom(grid, 50, 50, 0, 3f).Z.Should().Be(0f);
        }

        [Fact]
        public void ColumnsAreToldFromWallsByTheirArt()
        {
            const int w = 44, h = 100;

            bool[] Art(System.Func<int, int, bool> on)
            {
                var art = new bool[w * h];

                for (int i = 0; i < art.Length; i++)
                {
                    art[i] = on(i % w, i / w);
                }

                return art;
            }

            // A shaft 20 pixels wide ending in a point, a wall on the east edge, and a corner on both.
            WallPlacement.IsPost(Art((x, y) => System.Math.Abs(x - 22) <= System.Math.Min(10, h - 1 - y)), w, h).Should().BeTrue();
            WallPlacement.IsPost(Art((x, y) => x >= 13 && y <= h - 1 - System.Math.Abs(x - 22)), w, h).Should().BeFalse();
            WallPlacement.IsPost(Art((x, y) => y <= h - 1 - System.Math.Abs(x - 22)), w, h).Should().BeFalse();
        }

        [Fact]
        public void AFenceIsNoTallerForAWallOnTheTilesOtherEdge()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.South, height: 5));
            pieces.Add(10, 10, Wall(WallEdge.East));

            grid.Transmission(10, 9, 10, 10, 12, 8).Should().Be(1f, "it passes over the fence to the south");
            grid.Transmission(9, 10, 10, 12, 10, 8).Should().Be(0f, "the wall to the east stands");

            grid.SouthEdge(10, 10, out _, out int low, out int high);
            (low, high).Should().Be((0, 5));
            grid.EastEdge(10, 10, out _, out low, out high);
            (low, high).Should().Be((0, 20));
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
        public void AWallOnAnEastEdgeStopsLightCrossingIt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.East));

            grid.Transmission(12, 10, 8, 9, 10, 0).Should().Be(0f);
            grid.Transmission(12, 10, 8, 12, 13, 0).Should().Be(1f);
        }

        [Fact]
        public void LightAboveAWallPassesOverIt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.South, z: 0, height: 10));

            grid.Transmission(10, 12, 30, 10, 9, 30).Should().Be(1f);
        }

        [Fact]
        public void AWindowLetsThroughWhatItsLightSays()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.South, light: 0.85f));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().BeApproximately(0.85f, 0.01f);
        }

        private static TilePiece Window(sbyte z = 0, WallEdge edge = WallEdge.South) =>
            new TilePiece { Z = z, Height = 20, Material = TileMaterial.Glass, Block = LightBlock.Edge, Edge = edge, Light = 0.85f, Sill = 4, Head = 14 };

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALampAtChestHeightShinesDownThroughAWindowAndNotThroughTheWallUnderIt(bool south)
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Window(edge: south ? WallEdge.South : WallEdge.East));

            // The lamp back tiles behind the window's wall, the ground out tiles in front of it.
            float Ground(float back, float outside, float lamp) => south
                ? grid.Transmission(10, 10.5f - back, lamp, 10, 10.5f + outside, 0)
                : grid.Transmission(10.5f - back, 10, lamp, 10.5f + outside, 10, 0);

            Ground(1.5f, 4f, 12f).Should().BeApproximately(0.85f, 0.01f, "it comes over the sill");
            Ground(1.5f, 0.4f, 12f).Should().Be(0f, "right under the window lies the shadow of its sill");
            Ground(3.5f, 2f, 12f).Should().BeLessThan(Ground(1.5f, 2f, 12f), "from further back it lands further out");
            Ground(1.5f, 2f, 12f).Should().BeGreaterThan(Ground(1.5f, 2f, 8f), "and from higher up nearer the wall");
            Ground(1.5f, 4f, 1f).Should().Be(0f, "a lamp on the floor is under the sill");
        }

        [Fact]
        public void SomeoneOutsideIsLitThroughTheWindowFromTheChestUp()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Window());

            grid.Transmission(10, 9, 12, 10, 12, 10).Should().BeApproximately(0.85f, 0.01f);
            grid.Transmission(10, 9, 12, 10, 11, 0).Should().Be(0f);
        }

        [Fact]
        public void AWindowUnderAWallOrAnotherWindowLetsLightThroughItsOwnOpening()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Window());
            pieces.Add(10, 10, Wall(WallEdge.South, z: 20));
            pieces.Add(20, 10, Window());
            pieces.Add(20, 10, Window(20));

            grid.Transmission(10, 9, 12, 10, 12, 10).Should().BeApproximately(0.85f, 0.01f);
            grid.Transmission(10, 9, 32, 10, 12, 30).Should().Be(0f, "the storey above has a wall");
            grid.Transmission(20, 9, 12, 20, 12, 10).Should().BeApproximately(0.85f, 0.01f);
            grid.Transmission(20, 9, 32, 20, 12, 30).Should().BeApproximately(0.85f, 0.01f, "the storey above has a window too");
            grid.Transmission(20, 9, 20, 20, 12, 18).Should().Be(0f, "between them is wall");
        }

        [Fact]
        public void AWallStandingInAWindowStopsItsLight()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Window());
            pieces.Add(10, 10, Wall(WallEdge.South));

            grid.Transmission(10, 9, 12, 10, 12, 10).Should().Be(0f);
            grid.Window(10, 10, false, out _, out _, out _).Should().BeFalse();
        }

        [Fact]
        public void AWindowGlowsWhateverHeightLightReachesItAt()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Window());

            grid.TransmissionToWindow(10, 12, 26, 10, 10, 16).Should().BeApproximately(0.85f, 0.01f);
            grid.Transmission(10, 12, 26, 10, 10, 16).Should().Be(0f);
        }

        [Fact]
        public void TheShaderGetsEachWindowsOpening()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(1, 1, Window());
            pieces.Add(1, 1, Window(20));
            pieces.Add(2, 1, Window(6, WallEdge.East));
            pieces.Add(2, 1, Wall(WallEdge.East, z: 26));
            pieces.Add(0, 1, Wall(WallEdge.South));

            const int size = 4;
            byte[] lights = new byte[size * size * 4], openings = new byte[size * size * 4];
            grid.FillTextures(0, 0, size, lights, new byte[size * size * 4], new byte[size * size * 4], openings, 0, 0, 3, 3);

            openings[(size + 1) * 4 + 2].Should().Be(4 + 128);
            openings[(size + 1) * 4 + 3].Should().Be(10 + 32, "two storeys of them");
            openings[(size + 2) * 4].Should().Be(10 + 128);
            openings[(size + 2) * 4 + 1].Should().Be(10);
            lights[(size + 2) * 4].Should().Be(217, "its glass, though a wall stands over it");
            openings[size * 4 + 3].Should().Be(0, "a wall has none");
        }

        [Fact]
        public void ATreeShadesWhatIsBehindItButNotItself()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(12, 10, Tree());

            grid.Transmission(10, 10, 8, 14, 10, 8).Should().BeApproximately(0.5f, 0.01f, "passing through the tree's tile once");
            grid.Transmission(10, 10, 8, 12, 10, 8).Should().Be(1f, "the tree itself is lit");
        }

        [Fact]
        public void AWallMountedLightMovesToTheFrontOfItsWall()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.Corner));
            pieces.Add(10, 9, Wall(WallEdge.East));
            pieces.Add(9, 10, Wall(WallEdge.South));

            float fx = 10f, fy = 10f;
            grid.LightOrigin(10, 10, 12, ref fx, ref fy);
            (fx, fy).Should().Be((10f, 10f), "a lamp standing on the tile is not on the wall");

            pieces.Add(10, 10, new TilePiece { Z = 10, Height = 2, WallLight = true });
            grid.Invalidate();

            float x = 10f, y = 10f;
            grid.LightOrigin(10, 10, 12, ref x, ref y);
            x.Should().BeApproximately(10.75f, 0.001f);
            y.Should().BeApproximately(10.75f, 0.001f);

            grid.Transmission(x, y, 12, 10, 13, 0).Should().Be(1f, "it lights the room in front");
            grid.Transmission(x, y, 12, 10, 8, 0).Should().Be(0f, "not the one behind");

            float hx = 10f, hy = 10f;
            grid.LightOrigin(10, 10, 40, ref hx, ref hy);
            (hx, hy).Should().Be((10f, 10f), "above the wall nothing moves");
        }

        [Theory]
        [InlineData(-0.32f, 0.32f, 9.68f, 10.75f)] // a hearth facing south
        [InlineData(0.3f, -0.3f, 10.75f, 9.7f)]    // and one facing east
        public void AFireOnOneFaceOfAFireplaceStaysBeforeThatFace(float dx, float dy, float wantX, float wantY)
        {
            (TileGrid grid, Pieces pieces) = Grid();
            TilePiece fireplace = Wall(WallEdge.Corner);
            fireplace.WallLight = true;
            pieces.Add(10, 10, fireplace);

            float x = 10f + dx, y = 10f + dy;
            grid.LightOrigin(10, 10, 12, ref x, ref y);
            x.Should().BeApproximately(wantX, 0.001f);
            y.Should().BeApproximately(wantY, 0.001f);
        }

        [Fact]
        public void ACornerWhereTwoWallsMeetStopsLightAcrossBoth()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.Corner));
            pieces.Add(10, 9, Wall(WallEdge.East));
            pieces.Add(9, 10, Wall(WallEdge.South));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(0f, "across its south edge");
            grid.Transmission(12, 10, 8, 9, 10, 0).Should().Be(0f, "across its east edge");
        }

        [Fact]
        public void AFreeStandingPostLetsLightBy()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.Corner));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(1f, "no wall goes on from it");
            grid.Transmission(12, 10, 8, 9, 10, 0).Should().Be(1f);

            pieces.Add(10, 10, new TilePiece { Z = 10, Height = 2, WallLight = true });
            grid.Invalidate();

            float x = 10f, y = 10f;
            grid.LightOrigin(10, 10, 12, ref x, ref y);
            (x, y).Should().NotBe((10f, 10f), "a lamp can still hang on it");
        }

        [Fact]
        public void APostAtAWallsEndStopsLightOnlyAlongThatWall()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.Corner));
            pieces.Add(9, 10, Wall(WallEdge.South));

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(0f, "the south wall goes on through it");
            grid.Transmission(12, 10, 8, 9, 10, 0).Should().Be(1f, "no wall runs along its east edge");
        }

        private static TilePiece Floor(sbyte z) => new TilePiece { Z = z, Material = TileMaterial.Stone, IsSurface = true, IsFloor = true };

        [Fact]
        public void AFoundationsLipUnderAnOpenFloorStopsNoLightAboveIt()
        {
            // A patio's open side: the foundation's lip under its floor (z 6) and the rim of the
            // floor above (z 26), nothing between.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.East, z: 0, height: 3));
            pieces.Add(10, 10, Wall(WallEdge.East, z: 3, height: 3));
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Floor(26));
            pieces.Add(10, 10, Wall(WallEdge.East, z: 26, height: 3));

            grid.Transmission(12, 10, 13, 10, 10, 6).Should().Be(1f, "through the open side onto the floor");
            grid.Transmission(12, 10, 27, 9, 10, 27).Should().Be(0f, "the rim still stops light at its height");
        }

        [Fact]
        public void AWallStandingOnItsFloorStillStopsLight()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.East, z: 0, height: 6));
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Wall(WallEdge.East, z: 6, height: 20));
            pieces.Add(10, 10, Floor(26));

            grid.Transmission(12, 10, 13, 10, 10, 6).Should().Be(0f);
        }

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
        public void AWallOnAFoundationOfBlocksReachesDownToo()
        {
            // The sandstone house: two blocks flagged as surfaces, the floor on them, the wall, the storey above.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Floor(0));
            pieces.Add(10, 10, Floor(3));
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Wall(WallEdge.South, z: 6, height: 20));
            pieces.Add(10, 10, Floor(26));

            grid.Transmission(10, 8, 11, 10, 10.7f, 4.6f).Should().Be(0f, "the foundation under the wall");
        }

        [Fact]
        public void AWallOnTheGroundFloorOverLandStillReachesDown()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, new TilePiece { IsLand = true, Z = 0, Material = TileMaterial.Stone, IsSurface = true });
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Wall(WallEdge.South, z: 6, height: 20));

            grid.Transmission(10, 9, 13, 10, 12, -2).Should().Be(0f, "the foundation under the wall");
        }

        [Fact]
        public void AWallOverAnArchwayLetsLightUnderIt()
        {
            // A town building's archway: the land at z 0, a slate (flagged a surface) and a wall over the arch at z 20.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, new TilePiece { IsLand = true, Z = 0, Material = TileMaterial.Stone, IsSurface = true });
            pieces.Add(10, 10, Floor(20));
            pieces.Add(10, 10, Wall(WallEdge.South, z: 20, height: 10));

            grid.Transmission(10, 9, 8, 10, 12, 0).Should().Be(1f, "the light passes under the arch");
        }

        [Fact]
        public void AWallOnAnUpperFloorDoesNotReachTheGround()
        {
            // The rim of an upper floor over a patio's open side: light under it still gets by.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Floor(26));
            pieces.Add(10, 10, Wall(WallEdge.South, z: 26, height: 3));

            grid.Transmission(10, 9, 13, 10, 12, 6).Should().Be(1f);
        }

        [Fact]
        public void AWallUnderAnOpenTerraceStillStopsLight()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Floor(6));
            pieces.Add(10, 10, Wall(WallEdge.East, z: 6, height: 20));
            pieces.Add(10, 10, Floor(26));

            grid.Transmission(12, 10, 13, 10, 10, 6).Should().Be(0f, "the terrace floor over it is open, the wall is not a lip");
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

        [Fact]
        public void ALightOnARaisedStepStillLightsTheGroundInFront()
        {
            // Candles on a doorstep at z 8, the grass at z 0 in front: less than a storey down.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Floor(8));

            grid.Transmission(10, 10, 14, 12, 10, 0).Should().Be(1f);
            grid.Transmission(10, 10, 14, 13, 10, 3).Should().Be(1f);
        }

        [Fact]
        public void AStandACandleSitsOnIsNoStorey()
        {
            // A flower stand on the step (a flat surface, but furniture) with a candle on it at z 20.
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, new TilePiece { Z = 15, Height = 1, IsSurface = true });

            grid.HouseFloorUnder(10, 10, 20).Should().Be(float.MinValue);
            grid.Transmission(10, 10, 20, 11, 10, -2).Should().Be(1f, "the step's front below it");
        }

        [Fact]
        public void LandIsNoHouseFloor()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, new TilePiece { IsLand = true, IsSurface = true, Z = 40 });

            grid.HouseFloorUnder(10, 10, 45).Should().Be(float.MinValue);
            grid.Transmission(10, 10, 45, 13, 10, 0).Should().Be(1f, "a hilltop light lights the slope below");
        }

        [Fact]
        public void TheTopSurfaceUnderfootGivesTheMaterial()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(5, 5, new TilePiece { IsLand = true, Z = 0, Material = TileMaterial.Grass, IsSurface = true });
            pieces.Add(5, 5, new TilePiece { Z = 0, Height = 0, Material = TileMaterial.Stone, IsSurface = true });
            pieces.Add(5, 5, new TilePiece { Z = 0, Height = 1, Material = TileMaterial.Cloth, IsSurface = true });
            pieces.Add(5, 5, new TilePiece { Z = 20, Height = 0, Material = TileMaterial.Wood, IsSurface = true });

            grid.SurfaceMaterial(5, 5, 0).Should().Be(TileMaterial.Cloth, "the rug on the floor");
            grid.SurfaceMaterial(5, 5, 20).Should().Be(TileMaterial.Wood, "the floor above");
            grid.HasCover(5, 5, 0).Should().BeTrue();
            grid.HasCover(5, 5, 20).Should().BeFalse();
        }

        [Fact]
        public void TilesAreReadAgainOnceTheyExpire()
        {
            var pieces = new Pieces();
            uint now = 1000;
            var grid = new TileGrid(pieces, () => now);

            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(1f);
            pieces.Add(10, 10, Wall(WallEdge.South));
            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(1f, "still cached");

            now += 1000;
            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(0f, "a door closed");

            pieces.Tiles.Clear();
            pieces.Version++;
            grid.Transmission(10, 12, 8, 10, 9, 0).Should().Be(1f, "a new version drops everything");
        }

        [Fact]
        public void AFloorRestingOnTheWallsIsNotShadedByThem()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(5, 5, Wall(WallEdge.South, z: 0, height: 20));

            // A lamp outside at z 8, the floor upstairs behind the wall at z 20 (the wall's top).
            grid.Transmission(5, 7, 8, 5, 4, 20).Should().Be(1f, "the floor is level with the wall's top");
            grid.Transmission(5, 7, 8, 5, 4, 12).Should().Be(0f, "a barrel behind the wall is below it");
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

        [Fact]
        public void AnOpenDoorStandingOutOfTheWallLetsLightBy()
        {
            (TileGrid grid, Pieces pieces) = Grid();

            // The wall runs on east edges; the open door swung out onto a south edge in front of it.
            pieces.Add(5, 4, Wall(WallEdge.East));
            pieces.Add(5, 6, Wall(WallEdge.East));
            pieces.Add(6, 5, Door(WallEdge.South));

            grid.Transmission(6, 4, 8, 6, 7, 0).Should().Be(1f, "nothing beside it on its edge: it is open");
        }

        [Fact]
        public void ATorchHangsOnTheWallNotOnADoorSwungOntoItsTile()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(10, 10, Wall(WallEdge.East));
            pieces.Add(10, 10, Door(WallEdge.South));
            pieces.Add(10, 10, new TilePiece { Z = 10, Height = 2, WallLight = true });

            float x = 10f, y = 10f;
            grid.LightOrigin(10, 10, 12, ref x, ref y);
            (x, y).Should().Be((10.75f, 10f));
        }

        [Fact]
        public void ATouchedTileIsReadAgainAtOnce()
        {
            var pieces = new Pieces();
            uint now = 1000;
            var grid = new TileGrid(pieces, () => now);
            pieces.Add(3, 3, Wall(WallEdge.South));

            grid.Transmission(3, 3, 5, 3, 4, 5).Should().Be(0f, "the door is shut");

            pieces.Tiles[(3, 3)].Clear();
            pieces.Add(3, 3, Wall(WallEdge.East));
            grid.Transmission(3, 3, 5, 3, 4, 5).Should().Be(0f, "not read again yet");

            grid.Touch(3, 3);
            grid.Transmission(3, 3, 5, 3, 4, 5).Should().Be(1f, "opened, it swings onto the east edge");
            grid.Transmission(3, 3, 5, 4, 3, 5).Should().Be(0f);
        }

        [Fact]
        public void TexturesHoldEdgesCentresAndHeights()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(2, 1, Wall(WallEdge.South, light: 0.6f, z: 5, height: 20));
            pieces.Add(1, 2, Tree(0.5f));

            const int size = 4;
            var lights = new byte[size * size * 4];
            var heights = new byte[size * size * 4];
            var centres = new byte[size * size * 4];
            grid.FillTextures(0, 0, size, lights, heights, centres, new byte[size * size * 4], 0, 0, 2, 3);

            int wall = (1 * size + 2) * 4;
            lights[wall].Should().Be(TileGrid.OPEN, "east edge open");
            lights[wall + 1].Should().Be(153, "south edge lets 0.6 through");
            heights[wall + 2].Should().Be(5 + 128);
            heights[wall + 3].Should().Be(25 + 128);
            heights[wall].Should().BeGreaterThan(heights[wall + 1], "no wall on its east edge");

            int tree = (2 * size + 1) * 4;
            lights[tree + 2].Should().Be(128);
            centres[tree].Should().Be(128);
            centres[tree + 1].Should().Be(30 + 128);

            int outside = (0 * size + 3) * 4;
            lights[outside + 1].Should().Be(TileGrid.OPEN);
            heights[outside].Should().Be(255, "an empty range: min above max");
            heights[outside + 1].Should().Be(0);
        }

        [Fact]
        public void WhatIsCutAwayAboveStopsNoLight()
        {
            (TileGrid grid, Pieces pieces) = Grid();
            pieces.Add(1, 1, Wall(WallEdge.South, z: 6, height: 20));
            pieces.Add(1, 1, Wall(WallEdge.South, z: 26, height: 6));   // a parapet, hidden with the roof
            pieces.Add(2, 1, Wall(WallEdge.South, z: 26, height: 6));

            const int size = 4;
            byte[] lights = new byte[size * size * 4], heights = new byte[size * size * 4], centres = new byte[size * size * 4];
            grid.FillTextures(0, 0, size, lights, heights, centres, new byte[size * size * 4], 0, 0, 3, 3);
            heights[(1 * size + 1) * 4 + 3].Should().Be(32 + 128, "all of it, while the roof is drawn");

            grid.FillTextures(0, 0, size, lights, heights, centres, new byte[size * size * 4], 0, 0, 3, 3, 26);
            heights[(1 * size + 1) * 4 + 3].Should().Be(26 + 128, "as high as the wall under it");
            int alone = (1 * size + 2) * 4;
            heights[alone + 3].Should().BeLessThanOrEqualTo(heights[alone + 2], "nothing of it is left");
        }
    }
}
