// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleCompilerTests
    {
        [Fact]
        public void ShippedEffectsCompileWithoutWarnings()
        {
            string dir = ParticleTestLibrary.ShippedDataDirectory();
            var errors = new List<string>();
            var ids = new List<string>();

            foreach (string file in Directory.EnumerateFiles(Path.Combine(dir, "effects"), "*.json"))
            {
                EffectDefinition def = ParticleCompiler.CompileEffect(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file), errors);
                def.Should().NotBeNull();
                ids.Add(def.Id);
            }

            List<BindingDefinition> bindings = ParticleCompiler.CompileBindings(File.ReadAllText(Path.Combine(dir, "bindings.json")), errors);
            ParticleConfig config = ParticleCompiler.CompileConfig(File.ReadAllText(Path.Combine(dir, "config.json")), errors);

            errors.Should().BeEmpty();
            ids.Should().Contain(new[] { "spell_fireball_trail", "spell_fireball_impact" });
            config.Enabled.Should().BeTrue();

            foreach (BindingDefinition b in bindings)
            {
                if (b.Attach != null)
                {
                    ids.Should().Contain(b.Attach);
                }

                if (b.Impact != null)
                {
                    ids.Should().Contain(b.Impact);
                }
            }
        }

        [Fact]
        public void ShippedFireballBindingMatchesByParticleAndByGraphic()
        {
            var errors = new List<string>();
            string json = File.ReadAllText(Path.Combine(ParticleTestLibrary.ShippedDataDirectory(), "bindings.json"));
            BindingDefinition fireball = ParticleCompiler.CompileBindings(json, errors).Single(b => b.Name == "fireball");

            fireball.Particle.Should().Be(9502);
            fireball.Graphic.Should().Be(0x36D4);
            fireball.Type.Should().Be(BindingEffectType.Moving);
        }

        [Fact]
        public void ReportsProblemsWithoutThrowing()
        {
            var errors = new List<string>();
            const string json = @"{
                ""emitters"": [{
                    ""blend"": ""sparkly"",
                    ""life"": [0],
                    ""color"": [{ ""t"": 0, ""c"": ""orange"" }]
                }]
            }";

            EffectDefinition def = ParticleCompiler.CompileEffect("bad", json, errors);

            def.Should().NotBeNull();
            def.Emitters[0].Blend.Should().Be(ParticleBlend.Additive);
            def.Emitters[0].Life.Min.Should().BeGreaterThan(0f);
            errors.Should().Contain(e => e.Contains("blend"));
            errors.Should().Contain(e => e.Contains("life"));
            errors.Should().Contain(e => e.Contains("orange"));
            errors.Should().Contain(e => e.Contains("emits nothing"));
        }

        [Fact]
        public void MalformedJsonIsAnErrorNotAnException()
        {
            var errors = new List<string>();

            ParticleCompiler.CompileEffect("broken", "{ \"emitters\": [ ", errors).Should().BeNull();
            errors.Should().ContainSingle().Which.Should().StartWith("broken:");
        }

        [Fact]
        public void AcceptsCommentsAndTrailingCommas()
        {
            var errors = new List<string>();
            const string json = @"{
                // a comment
                ""duration"": 0.5,
                ""emitters"": [{ ""burst"": [3], ""life"": [1], }],
            }";

            ParticleCompiler.CompileEffect("ok", json, errors).Duration.Should().Be(0.5f);
            errors.Should().BeEmpty();
        }

        [Fact]
        public void BindingsNeedSomethingToMatchAndSomethingToPlay()
        {
            var errors = new List<string>();
            const string json = @"{ ""bindings"": [
                { ""name"": ""no match"", ""attach"": ""x"" },
                { ""name"": ""no effect"", ""graphic"": ""0x10"" },
                { ""name"": ""bad graphic"", ""graphic"": ""zz"", ""attach"": ""x"" },
                { ""name"": ""good"", ""graphic"": ""4000"", ""impact"": ""x"" }
            ] }";

            List<BindingDefinition> result = ParticleCompiler.CompileBindings(json, errors);

            result.Should().ContainSingle().Which.Graphic.Should().Be(4000);
            errors.Should().HaveCount(3);
        }

        [Theory]
        [InlineData("#ff8000", 255, 128, 0, 255)]
        [InlineData("ff800040", 255, 128, 0, 64)]
        [InlineData(" #00000000 ", 0, 0, 0, 0)]
        public void ParsesColours(string text, int r, int g, int b, int a)
        {
            ParticleCompiler.ParseColor(text, "test", new List<string>()).Should().Be(new Color(r, g, b, a));
        }

        [Fact]
        public void CurveInterpolatesBetweenKeys()
        {
            CurveLut lut = CurveLut.FromKeys(new[] { new Vector2(0, 0), new Vector2(0.5f, 1), new Vector2(1, 0) });

            lut.Sample(0f).Should().Be(0f);
            lut.Sample(0.5f).Should().BeApproximately(1f, 0.05f);
            lut.Sample(0.25f).Should().BeApproximately(0.5f, 0.05f);
            lut.Sample(1f).Should().Be(0f);
            lut.Sample(-3f).Should().Be(0f);
            lut.Sample(7f).Should().Be(0f);
        }

        [Fact]
        public void GradientStepsPosteriseColours()
        {
            var keys = new[] { (0f, new Vector4(0, 0, 0, 1)), (1f, new Vector4(1, 1, 1, 1)) };

            GradientLut smooth = GradientLut.FromKeys(keys, 0);
            GradientLut stepped = GradientLut.FromKeys(keys, 4);

            smooth.Values.Select(c => c.R).Distinct().Count().Should().BeGreaterThan(30);
            stepped.Values.Select(c => c.R).Distinct().Should().BeEquivalentTo(new byte[] { 0, 85, 170, 255 });
        }
    }
}
