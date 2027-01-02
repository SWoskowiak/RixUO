// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.IO;
using System.Text.Json;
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
    }
}
