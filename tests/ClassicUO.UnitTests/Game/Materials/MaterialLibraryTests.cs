// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // The library puts the rules, the tiledata and the art together for each graphic: its
    // material, and how it stops light.
    public class MaterialLibraryTests
    {
        private sealed class Data : ITileArtData
        {
            public readonly Dictionary<ushort, (string Name, TileFlag Flags, byte Height)> Statics = new Dictionary<ushort, (string, TileFlag, byte)>();
            public readonly Dictionary<ushort, (string Name, TileFlag Flags)> Land = new Dictionary<ushort, (string, TileFlag)>();
            public readonly HashSet<ushort> SouthWalls = new HashSet<ushort>();
            public readonly Dictionary<ushort, float> Green = new Dictionary<ushort, float>();

            public bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height)
            {
                bool ok = Statics.TryGetValue(graphic, out var s);
                (name, flags, height) = s;

                return ok;
            }

            public bool TryGetLand(ushort graphic, out string name, out TileFlag flags)
            {
                bool ok = Land.TryGetValue(graphic, out var l);
                (name, flags) = l;

                return ok;
            }

            public ushort RadarColour(int index) => 0;

            public float Greenness(ushort graphic) => Green.GetValueOrDefault(graphic);

            public bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height)
            {
                width = 44;
                height = 107;
                opaque = new bool[width * height];

                if (SouthWalls.Contains(graphic))
                {
                    for (int c = 0; c <= 21; c++)
                    {
                        int baseRow = (int)MathF.Round(WallPlacement.BaseRow(c, height, east: false));

                        for (int r = 0; r < 80; r++)
                        {
                            opaque[(baseRow - r) * width + c] = true;
                        }
                    }
                }

                return true;
            }
        }

        private static (MaterialLibrary, Data) Library(MaterialSettings settings = null)
        {
            var data = new Data();
            var library = new MaterialLibrary(directory: "unused", data: data);
            library.Apply(settings ?? MaterialRulesTests.ShippedSettings());

            return (library, data);
        }

        [Fact]
        public void AStoneWallOnItsSouthEdgeStopsLight()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("stone wall", TileFlag.Wall | TileFlag.Impassable, 20);
            data.SouthWalls.Add(1);

            StaticMaterial m = library.Static(1);
            m.Material.Should().Be(TileMaterial.Stone);
            m.Block.Should().Be(LightBlock.Edge);
            m.Edge.Should().Be(WallEdge.South);
            m.Light.Should().Be(0f);
        }

        [Fact]
        public void SnowLiesOnTheLeavesOfTreesNotOnTheirWood()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("oak tree", TileFlag.Impassable, 20);
            data.Statics[2] = ("oak leaves", TileFlag.Foliage, 2);
            data.Statics[3] = ("coconut palm", TileFlag.Impassable, 20);
            data.Statics[4] = ("maple tree", TileFlag.Foliage, 20); // red leaves, no trunk
            data.Statics[5] = ("fallen branch", 0, 0);
            data.Statics[6] = ("cotton", 0, 1);
            data.Statics[7] = ("tree", TileFlag.Foliage, 20); // leaves with a limb among them
            data.Statics[8] = ("wooden tree house", TileFlag.Surface, 3);
            data.Green[2] = 0.8f;
            data.Green[3] = 0.7f;
            data.Green[7] = 0.45f;

            library.Static(1).Snow.Should().Be(SnowHold.None, "a trunk, its leaves are another piece");
            library.Static(2).Snow.Should().Be(SnowHold.Leaves);
            library.Static(3).Snow.Should().Be(SnowHold.Leaves, "leaves and trunk in one piece");
            library.Static(4).Snow.Should().Be(SnowHold.Leaves, "leaves need not be green");
            library.Static(5).Snow.Should().Be(SnowHold.None);
            library.Static(6).Snow.Should().Be(SnowHold.Deep, "not a tree");
            library.Static(7).Snow.Should().Be(SnowHold.Leaves);
            library.Static(8).Snow.Should().Be(SnowHold.Deep, "made of wood, no tree");

            new[] { 2, 3, 4, 7 }.Where(i => library.Static((ushort)i).Trunk).Should().Equal(new[] { 3, 7 }, "those have wood among their green leaves; the red ones would count as wood");
        }

        [Fact]
        public void EvergreensAreSnowedUnderMoreThanOtherTrees()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("cedar tree", TileFlag.Impassable, 20);
            data.Statics[2] = ("cedar needles", TileFlag.Foliage, 2);
            data.Statics[3] = ("cypress leaves", TileFlag.Foliage, 2); // some are hardly green
            data.Statics[4] = ("Yew tree", TileFlag.Foliage, 20);
            data.Statics[5] = ("tuscany pine", TileFlag.Impassable, 20);
            data.Statics[6] = ("hedge", TileFlag.Foliage, 5);
            data.Green[2] = data.Green[4] = data.Green[5] = data.Green[6] = 0.8f;

            library.Static(1).Snow.Should().Be(SnowHold.None, "a trunk");
            library.Static(2).Snow.Should().Be(SnowHold.Evergreen);
            library.Static(3).Snow.Should().Be(SnowHold.Evergreen);
            library.Static(4).Snow.Should().Be(SnowHold.Evergreen);
            library.Static(5).Snow.Should().Be(SnowHold.Evergreen);
            library.Static(6).Snow.Should().Be(SnowHold.Deep, "no tree");
            Enumerable.Range(1, 6).Where(i => library.Static((ushort)i).Trunk).Should().Equal(new[] { 5 }, "the only one in one piece with its trunk");
        }

        [Fact]
        public void StairsAreWhatOneWalksUp()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("wooden stairs", TileFlag.Surface | TileFlag.Bridge, 5);
            data.Statics[2] = ("stone step", TileFlag.Surface | TileFlag.Bridge, 2);
            data.Statics[3] = ("wood", TileFlag.Surface, 5);
            data.Statics[4] = ("wooden stairs", TileFlag.Wall, 20);
            data.Statics[5] = ("wooden bridge", TileFlag.Surface | TileFlag.Bridge, 1);

            library.Static(1).Stair.Should().BeTrue();
            library.Static(2).Stair.Should().BeTrue();
            library.Static(3).Stair.Should().BeFalse();
            library.Static(4).Stair.Should().BeFalse();
            library.Static(5).Stair.Should().BeFalse();
        }

        [Fact]
        public void OverridesWinAndReloadingStartsOver()
        {
            MaterialSettings settings = MaterialRulesTests.ShippedSettings();
            settings.Statics["0x0001-0x0002"] = new MaterialOverride { Material = "wood", Light = 0.25f };
            settings.Statics["0x0005"] = new MaterialOverride { Block = "none" };
            settings.Land["0x0003"] = new MaterialOverride { Material = "mud" };

            (MaterialLibrary library, Data data) = Library(settings);
            data.Statics[1] = ("stone wall", TileFlag.Wall, 20);
            data.Statics[2] = ("stone wall", TileFlag.Wall, 20);
            data.Statics[5] = ("cedar tree", 0, 30);
            data.Land[3] = ("grass", 0);
            data.SouthWalls.UnionWith(new ushort[] { 1, 2 });

            library.Static(2).Material.Should().Be(TileMaterial.Wood);
            library.Static(2).Source.Should().Be(MaterialSource.Override);
            library.Static(2).Light.Should().BeApproximately(0.25f, 0.001f);
            library.Static(5).Block.Should().Be(LightBlock.None);
            library.Land(3).Should().Be(TileMaterial.Mud);

            int version = library.Version;
            library.Apply(MaterialRulesTests.ShippedSettings());

            library.Version.Should().NotBe(version);
            library.Static(2).Material.Should().Be(TileMaterial.Stone);
            library.Land(3).Should().Be(TileMaterial.Grass);
        }
    }
}
