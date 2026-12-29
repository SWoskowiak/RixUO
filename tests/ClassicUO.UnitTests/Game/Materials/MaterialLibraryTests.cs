// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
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
        public void WindowsLatticesAndOddlyNamedWallsGetTheirOwnLight()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[2] = ("window", TileFlag.Wall | TileFlag.Window, 20);
            data.Statics[3] = ("latticed wall", TileFlag.Wall, 20);
            data.Statics[4] = ("jungle wall", TileFlag.Wall, 20);
            data.SouthWalls.UnionWith(new ushort[] { 2, 3, 4 });

            library.Static(2).Light.Should().BeApproximately(0.85f, 0.001f, "glass");
            library.Static(3).Light.Should().BeApproximately(0.6f, 0.001f, "an open-wall rule");
            library.Static(4).Material.Should().Be(TileMaterial.Grass, "'jungle' is a grass word");
            library.Static(4).Light.Should().Be(0f, "but a wall still stops light");
        }

        [Fact]
        public void OnlyWallPiecesCarryTheEdgeTheirArtFills()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("stone wall", TileFlag.Wall | TileFlag.Impassable, 20);
            data.Statics[7] = ("bookcase", TileFlag.Impassable, 20);
            data.SouthWalls.UnionWith(new ushort[] { 1, 7 });

            library.Static(1).ArtEdge.Should().Be(WallEdge.South);
            library.Static(7).ArtEdge.Should().Be(WallEdge.None, "not wall-like");
        }

        [Fact]
        public void TallTreesShadeTheirTileAndLowPlantsDoNot()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[5] = ("cedar tree", 0, 30);
            data.Statics[6] = ("flowers", 0, 2);

            library.Static(5).Block.Should().Be(LightBlock.Centre);
            library.Static(5).Light.Should().BeApproximately(0.5f, 0.001f);
            library.Static(6).Block.Should().Be(LightBlock.None);
        }

        [Fact]
        public void PlantsWhoseArtRisesOverTheirTileStand()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[20] = ("red poppies", TileFlag.Background, 0);
            data.Statics[21] = ("red poppies", TileFlag.Background, 0);
            data.Statics[22] = ("grass", TileFlag.Surface, 0);
            data.SouthWalls.UnionWith(new ushort[] { 20, 22 }); // art well over the tile

            library.Static(20).Stands.Should().BeTrue();
            library.Static(21).Stands.Should().BeFalse("its art is empty");
            library.Static(22).Stands.Should().BeFalse("ground to walk on");
        }

        [Fact]
        public void FurnitureNeverBlocks()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[7] = ("bookcase", TileFlag.Impassable, 20);

            library.Static(7).Material.Should().Be(TileMaterial.Wood);
            library.Static(7).Block.Should().Be(LightBlock.None);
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
