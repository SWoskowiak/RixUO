// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Snow lies on mountains by rules of its own, and on none of the mouths of caves.
    public class MountainSnowTests
    {
        private const ushort GRASS = 3, ROCK = 0x22C, CAVE = 0x245, EDGE = 0x00DC, MOUTH = 0x01D4, HOLE = 0x01DB;

        internal sealed class Data : ITileArtData
        {
            public const ushort POST = 0x08F8;

            public bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height)
            {
                // One post, to stand in a river.
                (name, flags, height) = graphic == POST ? ("stone post", TileFlag.Impassable, (byte)5) : (null, 0, (byte)0);

                return graphic == POST;
            }

            public bool TryGetLand(ushort graphic, out string name, out TileFlag flags)
            {
                name = graphic switch { GRASS => "grass", ROCK or MOUTH => "rock", CAVE => "cave", 0x00A8 => "water", 0x0016 or 0x001C => "sand", _ => "dirt" };
                flags = 0;

                return true;
            }

            public ushort RadarColour(int index) => 0;

            public float Greenness(ushort graphic) => 0f;

            public bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height)
            {
                // As wide as its whole tile.
                (opaque, width, height) = graphic == POST ? (new bool[44 * 44], 44, 44) : (null, 0, 0);

                for (int i = 0; i < opaque?.Length; i++)
                {
                    opaque[i] = i / 44 - 22 <= Math.Min(i % 44, 43 - i % 44);
                }

                return graphic == POST;
            }
        }

        private static SnowHold At(int x, int y, Func<int, int, ushort> graphic, Func<int, int, int> z = null, Action<MountainRule> change = null)
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            change?.Invoke(settings.Mountains);
            var library = new MaterialLibrary(directory: "unused", data: new Data());
            library.Apply(settings);

            return MountainSnow.At(x, y, (int tx, int ty, out ushort g, out sbyte h) =>
            {
                g = graphic(tx, ty);
                h = (sbyte)(z?.Invoke(tx, ty) ?? 0);

                return true;
            }, library);
        }

        [Theory]
        [InlineData(MOUTH)]
        [InlineData(HOLE)]
        public void NoneLiesOnTheMouthsOfCaves(ushort mouth)
        {
            ushort Cave(int x, int y) => x == 9 ? mouth : ROCK;

            At(9, 5, Cave, (x, _) => x * 5).Should().Be(SnowHold.None);
            At(10, 5, Cave).Should().Be(SnowHold.Little);
        }

        [Fact]
        public void TheShippedFileSaysWhatTheCodeDoes()
        {
            MaterialRulesTests.ShippedSettings().Mountains.Should().BeEquivalentTo(new MountainRule(), o => o.WithStrictOrdering());
        }

        [Fact]
        public void GroundTellsTheShaderHowSnowLies()
        {
            float w = WorldAnchor.GroundW((byte)TileMaterial.Stone, SnowHold.Little);

            (w - WorldAnchor.GroundW((byte)TileMaterial.Stone)).Should().Be(WorldAnchor.W_SNOW * 3);
        }
    }
}
