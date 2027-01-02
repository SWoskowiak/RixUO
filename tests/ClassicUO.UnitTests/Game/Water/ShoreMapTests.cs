// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Water;
using ClassicUO.UnitTests.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Water
{
    // Waves, foam and duckweed all go by the shore map.
    public class ShoreMapTests
    {
        private const ushort GRASS = 3, SAND = 0x0016, BANK = 0x001C, WATER = 0x00A8, SWAMP = 0x3DEA, SEA_STATIC = 0x1797, PLANK = 0x07CD, LOG = 0x324C;
        private const int TILES = 64, X = 1000, Y = 1000;
        private static readonly Point Corner = ShoreMap.CornerFor(X, Y, TILES);

        private static MaterialLibrary Library()
        {
            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(MaterialRulesTests.ShippedSettings());

            return library;
        }

        private static ShoreMap Make(Func<int, int, ushort> graphic, Func<int, int, int> height, Func<int, int, PaintedWater> painted = null, params (int x, int y, sbyte z, ushort graphic)[] statics)
        {
            var map = new ShoreMap(TILES);

            bool Land(int x, int y, out ushort g, out sbyte z)
            {
                (g, z) = (graphic(x, y), (sbyte)height(x, y));

                return true;
            }

            map.Read(Corner, Land, (bx, by, into) =>
            {
                foreach (var s in statics.Where(s => s.x >> 3 == bx && s.y >> 3 == by))
                {
                    into.Add(new RoadMap.Piece((byte)(s.x & 7), (byte)(s.y & 7), s.z, s.graphic, s.graphic == PLANK));
                }
            }, Library(), null, painted);
            map.Work();

            return map;
        }

        // The cell in the middle of a tile.
        private static Vector4 At(ShoreMap map, int x, int y) =>
            map.Cells[((y - Corner.Y) * ShoreMap.PER + 4) * TILES * ShoreMap.PER + (x - Corner.X) * ShoreMap.PER + 4].ToVector4();

        private static Vector4 KindAt(ShoreMap map, int x, int y) => map.Kinds[(y - Corner.Y) * TILES + x - Corner.X].ToVector4();

        // Water from x 1000 on.
        private static ushort East(int x, int y) => x >= X ? WATER : GRASS;

        private static int Flat(int x, int y) => x >= X ? -5 : -4;

        [Fact]
        public void ItTellsHowFarTheWaterlineIs()
        {
            ShoreMap map = Make(East, Flat);

            map.HasWater.Should().BeTrue();
            At(map, 1005, Y).X.Should().BeApproximately(5.5f, 0.2f);
            At(map, 995, Y).X.Should().BeApproximately(-4.5f, 0.2f);
            At(map, 1005, Y).Z.Should().Be(-5f);
            At(map, 995, Y).Z.Should().Be(-5f, "on land it is that of the water it is nearest to");
            At(map, 1010, Y).W.Should().BeGreaterThan(At(map, 1005, Y).W, "waves come in from out there");
            At(map, 995, Y).W.Should().Be(0f);
        }

        [Fact]
        public void HighShoresAreCliffs()
        {
            At(Make(Beach, Flat), 1001, Y).Y.Should().BeLessThan(0.01f);
            At(Make(Beach, (x, y) => x >= X ? -5 : 20), 1001, Y).Y.Should().BeGreaterThan(0.95f);

            static ushort Beach(int x, int y) => x >= X ? WATER : SAND;
        }

        private static Vector2 FlowAt(ShoreMap map, int x, int y) => map.Flows[(y - Corner.Y) * TILES + x - Corner.X].ToVector2();

        private static void Goes(ShoreMap map, int x, int y, float east, float south, float within = 0.06f)
        {
            Vector2 way = FlowAt(map, x, y);
            way.X.Should().BeApproximately(east, within);
            way.Y.Should().BeApproximately(south, within);
        }

        private static ushort AllWater(int x, int y) => WATER;

        [Theory]
        [InlineData(0, 0f, -1f)]
        [InlineData(1, 0.707f, -0.707f)]
        [InlineData(2, 1f, 0f)]
        [InlineData(3, 0.707f, 0.707f)]
        public void RiversFlowThePaintedWay(int way, float east, float south)
        {
            ShoreMap map = Make(AllWater, (x, y) => -5, (x, y) => (PaintedWater)((int)PaintedWater.RiverNorth + way));

            Goes(map, X, Y, east, south);
            KindAt(map, X, Y).X.Should().BeApproximately(WaterKinds.River.X, 0.01f);
        }

        // The smallest square there is, 8 by 8 tiles.
        [Fact]
        public void EvenASmallPaintedSquareIsWhatItWasPaintedAs()
        {
            static bool In(int x, int y) => x is >= 1000 and < 1008 && y is >= 1000 and < 1008;

            ShoreMap sea = Make(AllWater, (x, y) => -5, (x, y) => In(x, y) ? PaintedWater.Ocean : PaintedWater.Pond);
            KindAt(sea, 1004, 1004).X.Should().BeGreaterThan(0.75f * WaterKinds.Ocean.X);
            KindAt(sea, 1014, 1004).X.Should().BeApproximately(WaterKinds.Pond.X, 0.01f);

            // A river as narrow as that, with land on both sides.
            ShoreMap river = Make((x, y) => x is >= 1000 and < 1008 ? WATER : GRASS, (x, y) => x is >= 1000 and < 1008 ? -5 : 0,
                (x, y) => x is >= 1000 and < 1008 ? PaintedWater.RiverSouth : PaintedWater.None);
            Goes(river, 1004, Y, 0f, 1f);
            Goes(river, 1001, Y, 0f, 1f);
        }

        [Fact]
        public void RiversShowWhatStandsInThem()
        {
            float Wake(ShoreMap map, float x, float y) =>
                map.Cells[(int)((y - Corner.Y) * ShoreMap.PER) * TILES * ShoreMap.PER + (int)((x - Corner.X) * ShoreMap.PER)].ToVector4().W;

            ShoreMap River(params (int x, int y, sbyte z, ushort graphic)[] statics) => Make(AllWater, (x, y) => -5, (x, y) => PaintedWater.RiverEast, statics);

            // It is on tile 1004, and the river goes east.
            ShoreMap river = River((1004, Y, -5, MountainSnowTests.Data.POST), (1004, Y, 0, MountainSnowTests.Data.POST));
            Wake(river, 1003.8f, Y + 0.5f).Should().BeGreaterThan(0.5f, "it is pushed up before it");
            Wake(river, 1005.4f, Y + 0.5f).Should().BeLessThan(-0.3f, "it is slack behind it");
            Wake(river, 1006f, Y + 1.5f).Should().BeGreaterThan(0.2f, "and runs off to both sides");
            Wake(river, 1006f, Y - 0.5f).Should().BeGreaterThan(0.2f);
            Wake(river, 1001f, Y + 0.5f).Should().Be(0f);

            // On a deck over the water it is in nobody's way.
            Wake(River((1004, Y, -3, PLANK), (1004, Y, -3, MountainSnowTests.Data.POST)), 1003.8f, Y + 0.5f).Should().Be(0f);
        }

        [Fact]
        public void SwampsAreToldByTheirTiles()
        {
            ShoreMap map = Make((x, y) => x >= X ? SWAMP : GRASS, (x, y) => 0, (x, y) => PaintedWater.Ocean, (1004, Y, 0, LOG), (990, Y, 0, LOG));

            map.HasSwamp.Should().BeTrue();
            At(map, 1005, Y).Y.Should().Be(ShoreMap.SWAMP);
            At(map, 998, Y).Y.Should().Be(ShoreMap.SWAMP);
            map.IsWading(1005, Y, 0).Should().BeTrue();
            map.IsWading(1005, Y, 10).Should().BeFalse("that is on something over it");
            map.IsWading(995, Y, 0).Should().BeFalse();
            map.Things.Should().Equal((LOG, 1004, Y));

            Make(East, Flat).HasSwamp.Should().BeFalse();
            At(Make(East, Flat), 1005, Y).Y.Should().BeGreaterThanOrEqualTo(0f);
        }

        [Fact]
        public void TheWaterStaysTheSameWhenTheMapMovesOnWithThePlayer()
        {
            static ushort Bay(int x, int y) => (x - 1010) * (x - 1010) + (y - 1003) * (y - 1003) < 150 ? WATER : GRASS;
            static int Bed(int x, int y) => Bay(x, y) == WATER ? -5 : 0;
            ShoreMap here = Make(Bay, Bed);
            var next = new ShoreMap(TILES);
            Point corner = ShoreMap.CornerFor(X + 16, Y, TILES);
            next.Read(corner, (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (Bay(x, y), (sbyte)Bed(x, y));

                return true;
            }, (bx, by, into) => { }, Library(), null, null);
            next.Work();
            corner.Should().Be(new Point(Corner.X + 16, Corner.Y));

            for (int y = 990; y < 1016; y++)
            {
                for (int x = 998; x < 1022; x++)
                {
                    Vector4 now = At(here, x, y);
                    Vector4 then = next.Cells[((y - corner.Y) * ShoreMap.PER + 4) * TILES * ShoreMap.PER + (x - corner.X) * ShoreMap.PER + 4].ToVector4();
                    Vector4.Distance(now, then).Should().BeLessThan(0.03f, $"at {x},{y}");
                }
            }
        }
    }
}
