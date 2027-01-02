// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Numerics;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // Light spread through the tiles: the sky into rooms, lamps round corners.
    public class LightVolumeTests
    {
        private const int X = 100, Y = 100;

        private sealed class Pieces : ITilePieceSource
        {
            public readonly Dictionary<(int, int), List<TilePiece>> Tiles = new Dictionary<(int, int), List<TilePiece>>();

            public int Version { get; set; }

            public List<TilePiece> At(int x, int y)
            {
                if (!Tiles.TryGetValue((x, y), out List<TilePiece> list))
                {
                    Tiles[(x, y)] = list = new List<TilePiece>();
                }

                return list;
            }

            public void Collect(int x, int y, List<TilePiece> into)
            {
                if (Tiles.TryGetValue((x, y), out List<TilePiece> list))
                {
                    into.AddRange(list);
                }
            }
        }

        private static TilePiece Wall(WallEdge edge, float light = 0f) =>
            new TilePiece { Z = 0, Height = 20, Material = TileMaterial.Stone, Block = LightBlock.Edge, Edge = edge, Light = light };

        private static TilePiece Floor(sbyte z) =>
            new TilePiece { Z = z, Material = TileMaterial.Wood, IsSurface = true, IsFloor = true };

        /// <summary>A room 7 tiles a side around (100, 100), floor at 0 and roofed at 20, its south wall open at x = 100 when <paramref name="door"/>.</summary>
        private static Pieces Room(bool door)
        {
            var p = new Pieces();

            for (int y = Y - 3; y <= Y + 3; y++)
            {
                for (int x = X - 3; x <= X + 3; x++)
                {
                    p.At(x, y).Add(Floor(0));
                    p.At(x, y).Add(Floor(20));
                }
            }

            for (int i = -3; i <= 3; i++)
            {
                p.At(X + i, Y - 4).Add(Wall(WallEdge.South));
                p.At(X - 4, Y + i).Add(Wall(WallEdge.East));
                p.At(X + 3, Y + i).Add(Wall(WallEdge.East));

                if (!door || i != 0)
                {
                    p.At(X + i, Y + 3).Add(Wall(WallEdge.South));
                }
            }

            return p;
        }

        private static LightVolume.Job Settle(Pieces pieces, params LightVolume.Source[] lights)
        {
            uint now = 1000;
            var volume = new LightVolume(new TileGrid(pieces, () => now), () => now);
            var sources = new List<LightVolume.Source>(lights);
            LightVolume.Job last = null;

            for (int i = 0; i < 12; i++)
            {
                if (volume.Update(X, Y, 0, sources, 0.82f, out LightVolume.Job result))
                {
                    last = result;
                }

                volume.Wait();
                now += 200;
            }

            return last;
        }

        private static Vector4 At(LightVolume.Job job, int x, int y, int z)
        {
            int k = (z - job.Base) / LightVolume.LEVEL_HEIGHT;

            return job.Eased[(k * LightVolume.SIZE + (y - job.OriginY)) * LightVolume.SIZE + (x - job.OriginX)];
        }

        [Fact]
        public void TheSkyLightsAllOutdoorsAndNoneOfAShutRoom()
        {
            LightVolume.Job job = Settle(Room(door: false));

            At(job, X + 10, Y, 3).W.Should().Be(1f);
            At(job, X, Y, 23).W.Should().Be(1f, "on its roof");
            At(job, X, Y, 3).W.Should().BeLessThan(0.01f);
            At(job, X + 3, Y + 3, 13).W.Should().BeLessThan(0.01f);
        }

        [Fact]
        public void NoSkyComesIntoACellarOrUnderARoofOverManyBlocks()
        {
            var p = new Pieces();

            for (int y = Y - 6; y <= Y + 6; y++)
            {
                for (int x = X - 6; x <= X + 6; x++)
                {
                    // The cellar's only ceiling is the land; beside it a stack of blocks has a roof.
                    p.At(x, y).Add(new TilePiece { IsLand = true, LandLow = TilePiece.LAND_LOW, IsSurface = true });
                    p.At(x, y).Add(Floor(-20));

                    for (sbyte z = 0; x > X && z < 12; z++)
                    {
                        p.At(x, y).Add(new TilePiece { Z = z, Height = 1, IsSurface = true });
                    }

                    if (x > X)
                    {
                        p.At(x, y).Add(new TilePiece { Z = 20, IsRoof = true });
                    }
                }
            }

            LightVolume.Job job = Settle(p);
            At(job, X - 3, Y, -17).W.Should().BeLessThan(0.5f, "under the land");
            At(job, X - 3, Y, 3).W.Should().Be(1f, "on it");
            At(job, X + 4, Y, 3).W.Should().BeLessThan(0.7f, "under the roof");
        }

        [Fact]
        public void ALampFillsItsRoomAndStaysInIt()
        {
            LightVolume.Job job = Settle(Room(door: false), new LightVolume.Source(X, Y, 4f, new Vector3(1f, 0.5f, 0f)));

            Vector4 corner = At(job, X + 3, Y + 3, 3);
            corner.X.Should().BeGreaterThan(0.2f);
            corner.Y.Should().BeApproximately(corner.X * 0.5f, 0.02f, "it keeps its colour");
            corner.Z.Should().Be(0f);
            At(job, X, Y + 5, 3).X.Should().BeLessThan(0.01f, "outside the wall");
            At(job, X, Y, 23).X.Should().BeLessThan(0.01f, "over the ceiling");
        }

        [Fact]
        public void ARoomStaysDarkWhileOneWalksAndTheCellsAreLaidByAnotherFloor()
        {
            uint now = 1000;
            Pieces pieces = Room(door: false);
            var volume = new LightVolume(new TileGrid(pieces, () => now), () => now);
            LightVolume.Job last = null;

            for (int i = 0; i < 40; i++)
            {
                // Askew over the edge of what is kept, where rows begin again.
                if (volume.Update(X - 20 + Math.Min(i, 25), Y - 20 + Math.Min(i, 25), i < 15 ? 0 : 7, new List<LightVolume.Source>(), 0.82f, out LightVolume.Job result))
                {
                    last = result;
                }

                volume.Wait();
                now += 50;
            }

            last.Base.Should().Be(7 - LightVolume.LEVELS_BELOW * LightVolume.LEVEL_HEIGHT);
            last.OriginX.Should().Be(X + 5 - LightVolume.SIZE / 2);
            At(last, X, Y, 8).W.Should().BeLessThan(0.05f, "in the room");
            At(last, X + 10, Y, 8).W.Should().Be(1f, "outside");
        }

        [Fact]
        public void TheCellsStayPutOnStairsAndLineUpWithFloors()
        {
            LightVolume.LevelFor(-20, true, false, 0).Should().Be(-20);
            LightVolume.LevelFor(7, true, false, 0).Should().Be(7);
            LightVolume.LevelFor(0, false, true, 7).Should().Be(0);

            foreach (int step in new[] { -4, -9, -14 })
            {
                LightVolume.LevelFor(step, false, false, 0).Should().BeNull();
            }

            LightVolume.LevelFor(-4, false, false, -20).Should().Be(0);
        }

        [Fact]
        public void NoLightGoesUnderAWallsFoot()
        {
            LightVolume.Link(0, 30, 50, 24).Should().Be(0);
            LightVolume.Link(0, 30, 50, 14).Should().Be(TileGrid.OPEN);
            LightVolume.Link(0, 30, 50, 45).Should().BeGreaterThan(0);
        }
    }
}
