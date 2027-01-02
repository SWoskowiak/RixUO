// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Deep snow rounds off the peaks of mountains, but moves nothing people walk on or that stands there.
    public class SnowRoundingTests
    {
        private const ushort GRASS = 3, ROCK = 0x22C, EDGE = 0x0231, MOUTH = 0x01D4;
        private const int CORNERS = SnowRounding.CORNERS;

        private static float[] Fill(int blockX, int blockY, Func<int, int, ushort> graphic, Func<int, int, int> height, Func<int, int, bool> stands = null, float smooth = 1f, bool stretches = true)
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            settings.Mountains.Smooth = smooth;
            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(settings);
            var into = new float[CORNERS * CORNERS];
            Array.Fill(into, 5f);

            bool any = new SnowRounding().Fill(blockX, blockY, (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (graphic(x, y), (sbyte)height(x, y));

                return true;
            }, Statics, library, _ => stretches, into);

            any.Should().Be(Array.Exists(into, v => v != 0f));

            return into;

            void Statics(int bx, int by, List<RoadMap.Piece> pieces)
            {
                for (int i = 0; stands != null && i < 64; i++)
                {
                    if (stands(bx * 8 + (i & 7), by * 8 + (i >> 3)))
                    {
                        pieces.Add(new RoadMap.Piece((byte)(i & 7), (byte)(i >> 3), 0, 0x3000, false));
                    }
                }
            }
        }

        private static ushort AllRock(int x, int y) => ROCK;

        private static int Jagged(int x, int y) => 40 + (int)(Mixed(x, y) % 21);

        // The same each time, unlike System.HashCode.
        private static uint Mixed(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ h >> 13) * 1274126177;

            return h ^ h >> 16;
        }

        [Fact]
        public void PeaksSinkAndHollowsRise()
        {
            float[] rounds = Fill(10, 10, AllRock, Jagged);

            // How much one corner differs from the next.
            float before = 0f, after = 0f;

            for (int y = 0; y < CORNERS; y++)
            {
                for (int x = 0; x < CORNERS - 1; x++)
                {
                    int at = y * CORNERS + x, z = Jagged(80 + x, 80 + y), next = Jagged(81 + x, 80 + y);
                    before += Math.Abs(next - z);
                    after += Math.Abs(next + SnowRounding.Rises(rounds[at + 1]) - z - SnowRounding.Rises(rounds[at]));
                }
            }

            after.Should().BeLessThan(before * 0.4f);
        }

        [Fact]
        public void BlocksMeetWithoutAGap()
        {
            float[] west = Fill(10, 10, AllRock, Jagged), east = Fill(11, 10, AllRock, Jagged), south = Fill(10, 11, AllRock, Jagged);

            for (int i = 0; i < CORNERS; i++)
            {
                west[i * CORNERS + CORNERS - 1].Should().Be(east[i * CORNERS]);
                west[(CORNERS - 1) * CORNERS + i].Should().Be(south[i]);
            }
        }

        [Fact]
        public void NothingChangesOnLandThatIsNoMountain()
        {
            Fill(10, 10, (_, _) => GRASS, Jagged).Should().OnlyContain(v => v == 0f);
        }
    }
}
