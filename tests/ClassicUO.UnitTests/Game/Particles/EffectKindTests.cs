// SPDX-License-Identifier: BSD-2-Clause

using System.IO;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // The Video options' switches: which effects each turns off, and that the game's own shows in their place.
    public class EffectKindTests
    {
        private const string LIT = @"{ ""duration"": -1, ""light"": { ""radius"": 3, ""color"": ""#ffffff"", ""intensity"": 1 }, ""emitters"": [{ ""name"": ""a"", ""rate"": 60, ""life"": [1, 1] }] }";

        private static ParticleSystem Create(out ParticleItems items)
        {
            var library = new ParticleTestLibrary();
            library.Add("flame", LIT);
            library.Add("spell_bolt", LIT);
            library.Add("arrow_streak", LIT);
            library.SetBindings(@"{ ""bindings"": [
                { ""name"": ""torch"", ""items"": [""0x0A12""], ""attach"": ""flame"" },
                { ""name"": ""bolt"", ""graphic"": ""0x36D4"", ""type"": ""moving"", ""attach"": ""spell_bolt"", ""hideSprite"": true },
                { ""name"": ""arrow"", ""graphic"": ""0x0F42"", ""type"": ""moving"", ""attach"": ""arrow_streak"" }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            items = new ParticleItems(system);

            return system;
        }

        [Fact]
        public void EveryShippedEffectIsOfTheKindItsNameSays()
        {
            string dir = ParticleTestLibrary.ShippedDataDirectory();
            var errors = new System.Collections.Generic.List<string>();
            var bindings = ParticleCompiler.CompileBindings(File.ReadAllText(Path.Combine(dir, "bindings.json")), errors);

            foreach (string id in Directory.EnumerateFiles(Path.Combine(dir, "effects"), "*.json").Select(Path.GetFileNameWithoutExtension))
            {
                EffectKind kind = EffectKinds.Of(id);
                BindingDefinition[] uses = bindings.Where(b => b.Attach == id || b.Impact == id).ToArray();

                if (id == "arrow_trail")
                {
                    kind.Should().Be(EffectKind.Combat);
                }
                else if (id.StartsWith("weather_"))
                {
                    kind.Should().Be(EffectKind.Weather);
                }
                else if (uses.Any(b => !b.IsItem) || uses.Any(b => b.Name.EndsWith(" field")))
                {
                    kind.Should().Be(EffectKind.Spell, id);
                }
                else
                {
                    kind.Should().Be(EffectKind.Static, id);
                }
            }
        }

        [Fact]
        public void TheOptionsTurnOffTheirKinds()
        {
            var profile = new Profile();
            EffectKinds.Off(profile).Should().Be(EffectKind.None);

            profile.ParticleSpells = false;
            EffectKinds.Off(profile).Should().Be(EffectKind.Spell);
            profile.ParticleStatics = profile.ParticleCombat = false;
            EffectKinds.Off(profile).Should().Be(EffectKind.Static | EffectKind.Spell | EffectKind.Combat);

            EffectKinds.Off(new Profile { ParticleEffects = false }).Should().Be(EffectKind.Static | EffectKind.Spell | EffectKind.Combat, "weather has its own option");
        }

        [Fact]
        public void ASpellTurnedOffShowsTheGamesOwnSprite()
        {
            ParticleSystem system = Create(out _);
            system.FindBinding(0, 0x36D4, BindingEffectType.Moving).HideSprite.Should().BeTrue();
            system.MayHideSprite(0, 0x36D4, BindingEffectType.Moving).Should().BeTrue();

            system.Off = EffectKind.Spell;
            system.FindBinding(0, 0x36D4, BindingEffectType.Moving).Should().BeNull();
            system.MayHideSprite(0, 0x36D4, BindingEffectType.Moving).Should().BeFalse();
            system.FindBinding(0, 0x0F42, BindingEffectType.Moving).Should().NotBeNull("arrows have their own switch");

            system.Off = EffectKind.Combat;
            system.FindBinding(0, 0x0F42, BindingEffectType.Moving).Should().BeNull();
            system.FindBinding(0, 0x36D4, BindingEffectType.Moving).Should().NotBeNull();
        }

        [Fact]
        public void ATorchTurnedOffKeepsItsOwnLightAndComesBack()
        {
            ParticleSystem system = Create(out ParticleItems items);
            var torch = new[] { new ParticleItems.ItemInfo(7, 0x0A12, new Vector3(10, 10, 0)) };
            items.Scan(torch);
            system.Update(0.1f);
            items.Count.Should().Be(1);
            items.ReplacesLight(0x0A12, 7).Should().BeTrue();

            system.Off = EffectKind.Static;
            items.ReplacesLight(0x0A12, 7).Should().BeFalse("at once, not only from the next scan");
            items.Scan(torch);
            items.Count.Should().Be(0);

            system.Off = EffectKind.None;
            items.Scan(torch);
            items.Count.Should().Be(1);
        }

        [Fact]
        public void WithClassicLightingEffectsShowButGiveNoLight()
        {
            ParticleSystem system = Create(out ParticleItems items);
            system.GivesLight = false;
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0A12, new Vector3(10, 10, 0)) });

            for (int i = 0; i < 30; i++)
            {
                system.Update(1f / 60f);
            }

            system.ParticleCount.Should().BeGreaterThan(0);
            system.BuildLights(1f).Length.Should().Be(0);
            items.ReplacesLight(0x0A12, 7).Should().BeFalse();

            system.GivesLight = true;
            system.BuildLights(1f).Length.Should().Be(1);
        }
    }
}
