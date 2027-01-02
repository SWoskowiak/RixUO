// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Snow is walked thin on roads, but not on their outermost tiles, nor on paths less than three tiles wide.
    public class RoadMapTests
    {
        private const ushort GRASS = 3, DIRT = 0x0071, COBBLES = 0x03E9, BANK = 0x0095, PLANK = 0x07CD, ROOF = 0x05C4;
        private static readonly Point Corner = RoadMap.CornerFor(1000, 1000);

        // Statics by their tiles in the world.
        private static RoadMap.StaticsOf Statics(IEnumerable<(int x, int y, sbyte z, ushort graphic)> all)
        {
            var blocks = all.ToLookup(s => (s.x >> 3, s.y >> 3), s => new RoadMap.Piece((byte)(s.x & 7), (byte)(s.y & 7), s.z, s.graphic, true));

            return (x, y, into) => into.AddRange(blocks[(x, y)]);
        }

        private static IEnumerable<(int, int, sbyte, ushort)> Deck(int x, int y, int wide, int tall, sbyte z, ushort graphic = PLANK) =>
            from dx in Enumerable.Range(0, wide) from dy in Enumerable.Range(0, tall) select (x + dx, y + dy, z, graphic);

        private static Color At(int x, int y, Func<int, int, ushort> graphic, sbyte height = 0, Action<RoadRule> change = null, IEnumerable<(int, int, sbyte, ushort)> statics = null)
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            change?.Invoke(settings.Roads);
            var map = new RoadMap();

            map.Fill(Corner, (int tx, int ty, out ushort g, out sbyte z) =>
            {
                (g, z) = (graphic(tx, ty), height);

                return true;
            }, Statics(statics ?? []), new MaterialRules(settings));

            return map.Tiles[(y - Corner.Y) * RoadMap.SIZE + x - Corner.X];
        }

        [Theory]
        [InlineData(2, 0, 0)]
        [InlineData(2, 1, 0)]
        [InlineData(3, 0, 0)]
        [InlineData(3, 1, 128)] // the middle one, a tile in
        public void HowFarInFromTheEdgeOfARoadATileIs(int wide, int tile, int expected)
        {
            At(1000 + tile, 1000, (x, _) => x >= 1000 && x < 1000 + wide ? DIRT : GRASS).R.Should().Be((byte)expected);
        }

        [Fact]
        public void ARoadGoesOnOverABridge()
        {
            ushort Street(int x, int y) => x < 1000 ? COBBLES : GRASS;

            At(999, 1005, Street).R.Should().Be(0, "it ends there");
            At(999, 1005, Street, statics: Deck(1000, 1000, 10, 10, 4)).R.Should().Be(255);
            At(999, 1005, Street, statics: Deck(1000, 1000, 10, 10, 20)).R.Should().Be(0, "that is high over it");
        }

        [Fact]
        public void MovingOnItReadsOnlyWhatIsNewAndEndsUpTheSame()
        {
            int read = 0;
            var rules = new MaterialRules(MaterialRulesTests.ShippedSettings());

            bool Land(int x, int y, out ushort g, out sbyte z)
            {
                read++;
                g = (x * 7 + y * 3) % 40 < 25 ? DIRT : y % 50 < 20 ? COBBLES : GRASS;
                z = (sbyte)(x % 20 - y % 9);

                return true;
            }

            MountainSnow.LandAt land = Land;
            RoadMap.StaticsOf statics = Statics(Deck(950, 890, 40, 7, 2).Concat(Deck(1085, 1000, 30, 9, 5)).Concat(Deck(1090, 1003, 9, 2, 30, ROOF)));
            var moved = new RoadMap();
            moved.Fill(Corner, land, statics, rules);
            int all = read;

            foreach (Point to in new[] { new Point(Corner.X + 16, Corner.Y), new Point(Corner.X, Corner.Y - 16), new Point(Corner.X + 5000, Corner.Y + 32) })
            {
                read = 0;
                moved.Fill(to, land, statics, rules);
                read.Should().BeLessThan(to.X > Corner.X + 1000 ? all + 1 : all / 4);

                var fresh = new RoadMap();
                fresh.Fill(to, land, statics, rules);
                moved.Tiles.Should().Equal(fresh.Tiles);

                for (int i = 0; i < moved.Tiles.Length; i++)
                {
                    (int x, int y) = (i % RoadMap.SIZE, i / RoadMap.SIZE);
                    (moved.IsHouse(x, y), moved.IsBuiltOn(x, y)).Should().Be((fresh.IsHouse(x, y), fresh.IsBuiltOn(x, y)));
                }
            }
        }
    }
}
