// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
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
        public void PavedLandIsStoneButToldApartForTheRenderer()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Land[1] = ("tile", 0);
            data.Land[2] = ("cobblestones", 0);

            library.Land(1).Should().Be(TileMaterial.Stone);
            library.LandSurface(1).Should().Be(WorldAnchor.PAVING);
            library.LandSurface(2).Should().Be((byte)TileMaterial.Stone);
            ((int)WorldAnchor.PAVING).Should().BeGreaterThanOrEqualTo(MaterialNames.COUNT, "no material has its number");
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
            library.Static(2).Snow.Should().Be(SnowHold.Deep);
            library.Static(3).Snow.Should().Be(SnowHold.Leaves, "leaves and trunk in one piece");
            library.Static(4).Snow.Should().Be(SnowHold.Deep, "leaves need not be green");
            library.Static(5).Snow.Should().Be(SnowHold.None);
            library.Static(6).Snow.Should().Be(SnowHold.Deep, "not a tree");
            library.Static(7).Snow.Should().Be(SnowHold.Leaves);
            library.Static(8).Snow.Should().Be(SnowHold.Deep, "made of wood, no tree");
        }

        [Fact]
        public void NoSnowLiesOnFireplacesAndChimneysLitOrNot()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("fireplace", TileFlag.Wall | TileFlag.LightSource, 24);
            data.Statics[2] = ("oven", TileFlag.Wall, 35);
            data.Statics[3] = ("chimney", TileFlag.Wall, 16);
            data.Statics[4] = ("stone wall", TileFlag.Wall, 20);

            library.Static(1).Snow.Should().Be(SnowHold.None);
            library.Static(1).Warmth.Should().BeGreaterThan(0f);
            library.Static(2).Snow.Should().Be(SnowHold.None);
            library.Static(2).Warmth.Should().Be(0f, "out");
            library.Static(3).Snow.Should().Be(SnowHold.None);
            library.Static(4).Snow.Should().Be(SnowHold.Deep);
        }

        [Fact]
        public void ThingsGoByTheNamesTheSettingsGiveThem()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[0x0FB1] = ("forge", 0, 3);
            data.Statics[0x197B] = ("bellows", 0, 3);
            data.Statics[0x197E] = ("forge", 0, 3);
            library.Apply(MaterialRulesTests.ShippedSettings());

            library.NameOf(0x0FB1).Should().Be("small forge");
            library.NameOf(0x197B).Should().Be("forge and bellows");
            library.NameOf(0x197E).Should().BeNull("it keeps its own");

            library.Static(0x197B).Material.Should().Be(TileMaterial.Wood);
            library.Static(0x197B).Warmth.Should().BeGreaterThan(0f);

            // By the words of the new name, and not of the old.
            library.Apply(new MaterialSettings
            {
                Warm = new List<WarmRule> { new WarmRule { Tiles = 2f, Words = new List<string> { "small forge" } } },
                Statics = new Dictionary<string, MaterialOverride> { ["0x0FB1"] = new MaterialOverride { Name = "small forge" } }
            });

            library.Static(0x0FB1).Warmth.Should().Be(2f);
            library.Static(0x197E).Warmth.Should().Be(0f);
        }

        [Theory]
        [InlineData("forge", "small forge")]
        [InlineData("Forge ", "small forge")]
        [InlineData("Old Tom's forge", "Old Tom's forge")]
        [InlineData("", "")]
        [InlineData(null, null)]
        public void OnlyTheUsualNameIsReplaced(string said, string shown)
        {
            ItemNames.Rename("small forge", said, "forge", null).Should().Be(shown);
        }

        [Fact]
        public void FoundationBlocksDrawnAsWallsAreSeenAsWalls()
        {
            (MaterialLibrary library, Data data) = Library();
            data.Statics[1] = ("wall", TileFlag.Surface | TileFlag.Bridge, 3);
            data.Statics[2] = ("stone stairs", TileFlag.Surface | TileFlag.Bridge, 3);
            data.SouthWalls.UnionWith(new ushort[] { 1, 2 });

            library.Static(1).ArtEdge.Should().Be(WallEdge.South);
            library.Static(1).Edge.Should().Be(WallEdge.None);
            library.Static(1).Block.Should().Be(LightBlock.None, "it stops no light");
            library.Static(2).ArtEdge.Should().Be(WallEdge.None, "its top is ground");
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
