// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Only a little snow lies at the foot of mountains, for the rock to be seen and mined, and where
    // they are very steep.
    public class MountainSnowTests
    {
        private const ushort GRASS = 3, ROCK = 0x22C, CAVE = 0x245, EDGE = 0x00DC, MOUTH = 0x01D4, HOLE = 0x01DB;

        private sealed class Data : ITileArtData
        {
            public bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height)
            {
                (name, flags, height) = (null, 0, 0);

                return false;
            }

            public bool TryGetLand(ushort graphic, out string name, out TileFlag flags)
            {
                name = graphic switch { GRASS => "grass", ROCK or MOUTH => "rock", CAVE => "cave", _ => "dirt" };
                flags = 0;

                return true;
            }

            public ushort RadarColour(int index) => 0;

            public float Greenness(ushort graphic) => 0f;

            public bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height)
            {
                (opaque, width, height) = (null, 0, 0);

                return false;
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

        // Rock from x 10 on, grass before it.
        private static ushort Slope(int x, int y) => x >= 10 ? ROCK : GRASS;

        [Theory]
        [InlineData(8, SnowHold.Deep)]
        [InlineData(9, SnowHold.Deep)]
        [InlineData(10, SnowHold.Little)]
        [InlineData(11, SnowHold.Little)]
        [InlineData(12, SnowHold.Deep)]
        [InlineData(20, SnowHold.Deep)]
        public void ALittleLiesOnTheTwoTilesNextToOtherLand(int x, SnowHold expected)
        {
            At(x, 5, Slope).Should().Be(expected);
        }

        [Theory]
        [InlineData(0x0095, 9, SnowHold.Face)] // a dirt bank
        [InlineData(0x02E6, 9, SnowHold.Face)] // in a forest
        [InlineData(0x0780, 9, SnowHold.Face)] // in a jungle
        [InlineData(0x09AE, 9, SnowHold.Face)] // between the two
        [InlineData(0x0095, 3, SnowHold.Face)] // where it runs out
        [InlineData(0x0095, 0, SnowHold.Deep)] // laid flat
        [InlineData(GRASS, 9, SnowHold.Deep)] // a grassy hill
        [InlineData(0x0071, 9, SnowHold.Deep)] // plain dirt
        public void NoSnowLiesOnTheFaceOfABank(ushort graphic, int rise, SnowHold expected)
        {
            At(10, 5, (_, _) => graphic, (x, _) => x * rise).Should().Be(expected);
        }

        [Fact]
        public void HowSteepABankIsBareCanBeSet()
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            settings.Hills.Steep = 90f;
            var library = new MaterialLibrary(directory: "unused", data: new Data());
            library.Apply(settings);

            MountainSnow.At(10, 5, (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (0x0095, (sbyte)(x * 9));

                return true;
            }, library).Should().Be(SnowHold.Deep);
        }

        [Fact]
        public void TheFootGoesRoundCorners()
        {
            static ushort Corner(int x, int y) => x < 10 && y < 10 ? GRASS : ROCK;

            At(11, 11, Corner).Should().Be(SnowHold.Little);
            At(12, 12, Corner).Should().Be(SnowHold.Deep);
        }

        [Fact]
        public void RockByACaveIsItsFootToo()
        {
            At(11, 5, (x, y) => x == 9 ? CAVE : ROCK).Should().Be(SnowHold.Little);
        }

        [Theory]
        [InlineData(MOUTH)]
        [InlineData(HOLE)]
        public void NoneLiesOnTheMouthsOfCavesAndLittleOnTheRockAround(ushort mouth)
        {
            ushort Cave(int x, int y) => x == 9 ? mouth : ROCK;

            At(9, 5, Cave, (x, _) => x * 5).Should().Be(SnowHold.None);
            At(10, 5, Cave).Should().Be(SnowHold.Little);
            At(7, 5, Cave).Should().Be(SnowHold.Little);
            At(6, 5, Cave).Should().Be(SnowHold.Deep);
        }

        [Fact]
        public void LandDrawnHalfRockIsTheFootOnlyBesideRock()
        {
            static ushort WithEdge(int x, int y) => x == 9 || x == 4 ? EDGE : Slope(x, y);

            At(9, 5, WithEdge).Should().Be(SnowHold.Little);
            At(4, 5, WithEdge).Should().Be(SnowHold.Deep);
        }

        [Theory]
        [InlineData(0, SnowHold.Deep)]
        [InlineData(12, SnowHold.Deep)]   // 57 degrees
        [InlineData(20, SnowHold.Little)] // 69 degrees
        public void ALittleLiesWhereItIsVerySteep(int rise, SnowHold expected)
        {
            At(20, 5, (_, _) => ROCK, (x, _) => x > 20 ? rise : 0).Should().Be(expected);
            At(20, 5, (_, _) => ROCK, (_, y) => y > 5 ? -rise : 0).Should().Be(expected);
        }

        [Fact]
        public void OnlyMountainsAreTooSteepForSnow()
        {
            At(5, 5, (_, _) => GRASS, (x, _) => x > 5 ? 60 : 0).Should().Be(SnowHold.Deep);
        }

        [Fact]
        public void TheSettingsChangeBoth()
        {
            At(10, 5, Slope, change: m => m.FootTiles = 0).Should().Be(SnowHold.Deep);
            At(12, 5, Slope, change: m => m.FootTiles = 3).Should().Be(SnowHold.Little);
            At(20, 5, (_, _) => ROCK, (x, _) => x > 20 ? 12 : 0, m => m.Steep = 50f).Should().Be(SnowHold.Little);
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
