// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.IO;
using ClassicUO.Game.Particles;
using FluentAssertions;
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
        public void MalformedJsonIsAnErrorNotAnException()
        {
            var errors = new List<string>();

            ParticleCompiler.CompileEffect("broken", "{ \"emitters\": [ ", errors).Should().BeNull();
            errors.Should().ContainSingle().Which.Should().StartWith("broken:");
        }
    }
}
