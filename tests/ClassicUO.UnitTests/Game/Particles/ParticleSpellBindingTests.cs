// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // What the spell effects need from the engine: bindings told apart by sound, sound-only and
    // item bindings, area-sized effects, and flagged buffs (Poison, Paralyze) on any character.
    public class ParticleSpellBindingTests
    {
        private static List<BindingDefinition> Compile(string json, List<string> errors)
        {
            return ParticleCompiler.CompileBindings(json, errors);
        }

        [Fact]
        public void BindingsSharingAGraphicAreToldApartBySound()
        {
            var errors = new List<string>();
            List<BindingDefinition> list = Compile(@"{ ""bindings"": [
                { ""name"": ""sparkle"", ""graphic"": ""0x376A"", ""type"": ""fixed"", ""attach"": ""generic"" },
                { ""name"": ""heal"", ""graphic"": ""0x376A"", ""type"": ""fixed"", ""sound"": ""0x1F2"", ""attach"": ""heal"" },
                { ""name"": ""greater heal"", ""graphic"": ""0x376A"", ""sound"": ""0x202"", ""attach"": ""gheal"" }
            ] }", errors);
            errors.Should().BeEmpty();

            BindingMatcher.Find(list, 0, 0x376A, BindingEffectType.Fixed, id => id == 0x1F2).Name.Should().Be("heal");
            BindingMatcher.Find(list, 0, 0x376A, BindingEffectType.Fixed, id => id == 0x202).Name.Should().Be("greater heal");
            BindingMatcher.Find(list, 0, 0x376A, BindingEffectType.Fixed, id => id == 0x999).Name.Should().Be("sparkle");
            BindingMatcher.Find(list, 0, 0x376A, BindingEffectType.Fixed, null).Name.Should().Be("sparkle");
            BindingMatcher.HasSoundBinding(list, 0, 0x376A, BindingEffectType.Fixed).Should().BeTrue();
            BindingMatcher.HasSoundBinding(list, 0, 0x36D4, BindingEffectType.Moving).Should().BeFalse();
        }

        [Fact]
        public void ShippedBindingsAreUnambiguous()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());
            List<BindingDefinition> all = result.Bindings;

            all.Select(b => b.Name).Should().OnlyHaveUniqueItems();

            all.Where(b => !b.IsBuff && !b.IsItem && !b.IsSoundOnly)
               .Select(b => (b.Particle, b.Graphic, b.Type, b.Sound))
               .Should()
               .OnlyHaveUniqueItems("two effect bindings that match the same effect and sound would hide one");

            all.Where(b => b.IsSoundOnly).Select(b => (b.Sound, b.Caster)).Should().OnlyHaveUniqueItems();
            all.Where(b => b.IsItem && !b.Chimney && !b.Held).SelectMany(b => b.Items).Should().OnlyHaveUniqueItems("an item has one effect of its own");
            all.Where(b => b.IsItem && b.Held).SelectMany(b => b.Items).Should().OnlyHaveUniqueItems("and one while held");
            all.Where(b => b.IsItem && b.Chimney).SelectMany(b => b.Items).Should().OnlyHaveUniqueItems("and at most one on its chimney");
            all.Where(b => b.IsItem && b.Chimney && b.Attach == "chimney_smoke_roof").SelectMany(b => b.Items)
               .Should().BeEquivalentTo(new[] { 0x08D2, 0x08D5, 0x08D8, 0x08DD }, "these are the roof chimneys whose art has the opening");
            all.Where(b => b.IsItem && b.Chimney && b.Attach != "chimney_smoke_roof").SelectMany(b => b.Items)
               .Should().BeSubsetOf(all.Where(b => b.IsItem && !b.Chimney && !b.Held).SelectMany(b => b.Items), "chimney smoke goes with a fire");
            all.Where(b => b.IsBuff).Select(b => b.Buff).Should().OnlyHaveUniqueItems();

            BindingDefinition quake = all.Single(b => b.Name == "earthquake");
            quake.Caster.Should().Be(BindingCaster.Self);
            quake.Area.Tiles(100).Should().Be(7, "1 + 100 / 15 tiles each way at 100 Magery");
        }
    }
}
