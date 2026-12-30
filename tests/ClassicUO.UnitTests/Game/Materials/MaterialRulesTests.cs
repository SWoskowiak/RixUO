// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.UnitTests.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // Materials come from tiledata names: words for what a thing is made of first, then words for
    // what kind of thing it is, then flags, then the graphic's average colour.
    public class MaterialRulesTests
    {
        internal static MaterialSettings ShippedSettings()
        {
            string dir = Path.Combine(Path.GetDirectoryName(ParticleTestLibrary.ShippedDataDirectory()), "Materials");
            string json = File.ReadAllText(Path.Combine(dir, MaterialLibrary.FILE_NAME));

            return JsonSerializer.Deserialize(json, MaterialsJsonContext.Default.MaterialSettings);
        }

        private static MaterialRules Shipped(List<string> warnings = null) => new MaterialRules(ShippedSettings(), w => warnings?.Add(w));

        [Fact]
        public void TheShippedFileNamesOnlyKnownMaterials()
        {
            var warnings = new List<string>();
            Shipped(warnings);

            warnings.Should().BeEmpty();
        }

        [Theory]
        [InlineData("red tiles", true)]
        [InlineData("floor tile", true)]
        [InlineData("marble floor", true)]
        [InlineData("flagstones", true)]
        [InlineData("sandstone paver", true)]
        [InlineData("cobblestones", false)]
        [InlineData("cave floor", false)]
        [InlineData("wooden floor tile", false)]
        [InlineData("grass", false)]
        public void SmoothPavingIsToldFromOtherGround(string name, bool paving)
        {
            MaterialRules rules = Shipped();
            rules.IsPaving(name, rules.ByName(name, out _)).Should().Be(paving);
        }

        [Theory]
        [InlineData("wooden gate", "wood")]
        [InlineData("iron fence", "metal")]
        [InlineData("stone wall", "stone")]
        [InlineData("sand stone", "stone")]
        [InlineData("sandstone floor", "stone")]
        [InlineData("sand", "sand")]
        [InlineData("swamp", "mud")]
        [InlineData("lava", "lava")]
        [InlineData("acid", "lava")]
        [InlineData("forest", "grass")]
        [InlineData("thatch roof", "thatch")]
        [InlineData("wooden shingles", "wood")]
        [InlineData("slate roof", "stone")]
        [InlineData("water", "water")]
        [InlineData("snow", "snow")]
        [InlineData("broken crystals", "glass")]
        public void MaterialWordsWin(string name, string expectedName)
        {
            MaterialNames.TryParse(expectedName, out TileMaterial expected).Should().BeTrue();
            Shipped().ByName(name, out MaterialSource source).Should().Be(expected);
            source.Should().Be(MaterialSource.MaterialWord);
        }

        [Theory]
        [InlineData("cedar tree", "foliage")]
        [InlineData("barrels", "wood")]
        [InlineData("carpet", "cloth")]
        [InlineData("tent wall", "cloth")]
        [InlineData("window", "glass")]
        [InlineData("anvil", "metal")]
        [InlineData("fireplace", "stone")]
        [InlineData("dirt road", "dirt")]
        [InlineData("spiderweb", "none")]
        public void ObjectWordsComeNext(string name, string expectedName)
        {
            MaterialNames.TryParse(expectedName, out TileMaterial expected).Should().BeTrue();
            MaterialRules rules = Shipped();
            TileMaterial m = rules.ByName(name, out MaterialSource source);

            if (name != "dirt road")
            {
                source.Should().Be(MaterialSource.ObjectWord);
            }

            m.Should().Be(expected);
        }

        [Fact]
        public void AStarMatchesAnyEndingAndPhrasesMatchWholeWords()
        {
            var rules = new MaterialRules(new MaterialSettings
            {
                ObjectWords = new List<WordRule>
                {
                    new WordRule { Material = "wood", Words = new List<string> { "barrel*", "lamp post" } }
                }
            });

            rules.ByName("barrels", out _).Should().Be(TileMaterial.Wood);
            rules.ByName("lamp post", out _).Should().Be(TileMaterial.Wood);
            rules.ByName("lamp", out _).Should().Be(TileMaterial.None, "half a phrase is not the phrase");
            rules.ByName("embarrel", out _).Should().Be(TileMaterial.None, "only word starts match");
        }

        [Fact]
        public void FlagsThenRadarColourFillInForUnknownNames()
        {
            MaterialRules rules = Shipped();

            rules.ClassifyStatic("odd thing", TileFlag.Foliage, 0, out MaterialSource s1).Should().Be(TileMaterial.Foliage);
            s1.Should().Be(MaterialSource.Flag);

            rules.ClassifyStatic("odd thing", TileFlag.Wet, 0, out _).Should().Be(TileMaterial.Water);

            ushort green = (ushort)((6 << 10) | (20 << 5) | 6);
            rules.ClassifyLand("noname", 0, green, out MaterialSource s2).Should().Be(TileMaterial.Grass);
            s2.Should().Be(MaterialSource.RadarColour);
            rules.ClassifyStatic("noname", 0, green, out _).Should().Be(TileMaterial.Foliage, "green statics are plants");

            rules.ClassifyLand("noname", 0, 0, out MaterialSource s3).Should().Be(TileMaterial.None, "black is the void");
            s3.Should().Be(MaterialSource.None);
        }

        [Fact]
        public void LatticesAndFencesLetSomeLightThrough()
        {
            MaterialRules rules = Shipped();

            rules.TryOpenWall("latticed wall", out float lattice).Should().BeTrue();
            lattice.Should().BeApproximately(0.6f, 0.001f);
            rules.TryOpenWall("wooden fence", out float fence).Should().BeTrue();
            fence.Should().BeGreaterThan(lattice);
            rules.TryOpenWall("stone wall", out _).Should().BeFalse();
        }

        [Fact]
        public void TheFileSetsHowMuchLightEachMaterialLetsThrough()
        {
            MaterialRules rules = Shipped();

            rules.Light(TileMaterial.Stone).Should().Be(0f);
            rules.Light(TileMaterial.Glass).Should().BeApproximately(0.85f, 0.001f);
            rules.Light(TileMaterial.Foliage).Should().BeApproximately(0.5f, 0.001f);
        }
    }
}
