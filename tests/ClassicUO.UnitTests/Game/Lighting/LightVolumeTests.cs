// SPDX-License-Identifier: BSD-2-Clause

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
        public void DaylightComesInAtADoorAndFadesFurtherIn()
        {
            LightVolume.Job job = Settle(Room(door: true));

            float door = At(job, X, Y + 3, 3).W, middle = At(job, X, Y, 3).W, back = At(job, X - 3, Y - 3, 3).W;

            door.Should().BeInRange(0.5f, 0.99f);
            middle.Should().BeInRange(0.2f, door - 0.1f);
            back.Should().BeInRange(0.05f, middle - 0.05f);
        }

        [Fact]
        public void LevelsRunIntoEachOtherUnlessAFloorIsBetween()
        {
            LightVolume.Job job = Settle(Room(door: false));

            bool Up(int x, int z) => job.Links[(((z - job.Base) / LightVolume.LEVEL_HEIGHT * LightVolume.SIZE + Y - job.OriginY) * LightVolume.SIZE + x - job.OriginX) * 4 + 2] == 255;

            Up(X, 0).Should().BeTrue("the room goes on up to its ceiling");
            Up(X, 10).Should().BeFalse("the ceiling is over it");
            Up(X, -10).Should().BeFalse("its floor is over that");
            Up(X + 10, 10).Should().BeTrue("outside nothing is in the way");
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

        [Theory]
        [InlineData(0, 20, 0, 0)]     // a wall over the whole cell stops all
        [InlineData(0, 20, 20, 255)]  // and nothing over its top
        [InlineData(0, 5, 0, 128)]    // a fence half as tall lets half over
        [InlineData(0, 18, 10, 0)]    // a drawing gap under the ceiling is no opening
        public void AWallStopsTheShareOfTheCellItCovers(int min, int max, int z, int expected)
        {
            ((int)LightVolume.Link(0, min, max, z)).Should().BeCloseTo(expected, 1);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(6, 0)]   // read 3 z up, still in the cell that starts at 0
        [InlineData(7, 1)]   // a house's raised ground floor: read at 10
        [InlineData(20, 2)]
        [InlineData(-30, 0)]
        public void AFloorIsTheBottomOfTheCellItsPixelsAreReadIn(int z, int cell)
        {
            LightVolume.CellOver(z, 0).Should().Be(cell);
        }

        [Fact]
        public void ADoorOpeningIsSeenAtOnce()
        {
            uint now = 1000;
            Pieces pieces = Room(door: false);
            var tiles = new TileGrid(pieces, () => now);
            var volume = new LightVolume(tiles, () => now);
            tiles.Touched = volume.Touch;
            var none = new List<LightVolume.Source>();
            LightVolume.Job job = null;

            void Run(int times)
            {
                for (int i = 0; i < times; i++, now += 101)
                {
                    if (volume.Update(X, Y, 0, none, 0.82f, out LightVolume.Job r))
                    {
                        job = r;
                    }

                    volume.Wait();
                }
            }

            Run(12);
            At(job, X, Y + 3, 3).W.Should().BeLessThan(0.01f);

            pieces.At(X, Y + 3).RemoveAll(p => p.Block == LightBlock.Edge);
            tiles.Touch(X, Y + 3);
            Run(3);
            At(job, X, Y + 3, 3).W.Should().BeGreaterThan(0.3f);
        }
    }
}
