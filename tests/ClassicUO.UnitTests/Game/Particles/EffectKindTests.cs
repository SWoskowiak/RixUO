// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // The Video options' switches: which effects each turns off, and that the game's own shows in their place.
    public class EffectKindTests
    {
        [Fact]
        public void WhatIsTurnedOffIsGoneAtOnce()
        {
            const string FALLING = @"{ ""duration"": -1, ""emitters"": [{ ""name"": ""a"", ""rate"": 300, ""life"": [9] }] }";
            var library = new ParticleTestLibrary();
            library.Add(ParticleWeather.SNOW_HEAVY, FALLING);
            library.Add("flame_torch", FALLING);
            var system = new ParticleSystem(library, new FlatParticleTerrain());
            ParticleHandle snow = system.Attach(ParticleWeather.SNOW_HEAVY, Vector3.Zero);
            ParticleHandle torch = system.Attach("flame_torch", Vector3.Zero);

            for (int i = 0; i < 30; i++)
            {
                system.Update(1f / 60f);
            }

            int all = system.ParticleCount;
            system.Drop(EffectKind.Weather);
            snow.IsValid.Should().BeFalse();
            torch.IsValid.Should().BeTrue();
            system.ParticleCount.Should().BeInRange(1, all - 1);

            system.Off = EffectKind.Static;
            system.ParticleCount.Should().Be(0);
            system.EffectCount.Should().Be(0);
        }

        [Fact]
        public void WhatIsStruckGivesOffWhatItIsMadeOf()
        {
            var errors = new List<string>();
            string dir = Path.Combine(AppContext.BaseDirectory, "Data", "Particles");
            HitTable hits = ParticleCompiler.CompileHits(File.ReadAllText(Path.Combine(dir, "hits.json")), errors);

            errors.Should().BeEmpty();
            hits.ByBody.Values.Append(hits.Default).Should().OnlyContain(h => File.Exists(Path.Combine(dir, "effects", h.Effect + ".json")));
            hits.ByBody.Should().NotContainKey(17, "orcs bleed as most do");
            hits.Default.Effect.Should().Be("combat_blood");
            (hits.ByBody[112].Effect, hits.ByBody[112].Own).Should().Be(("combat_stone", true), "a valorite elemental");
            hits.ByBody[13].Effect.Should().Be("combat_wind");

            Blows.Of(AnimationGroups.High, 4).Should().Be(Blows.Move.Blow);
            Blows.Of(AnimationGroups.High, 10).Should().Be(Blows.Move.Flinch);
            Blows.Of(AnimationGroups.People, 18).Should().Be(Blows.Move.Other, "a bow");
        }

        [Fact]
        public void OnlyABlowThatHitsDrawsBloodAndOnce()
        {
            var library = new ParticleTestLibrary { Hits = new HitTable { Default = new HitDefinition { Effect = "combat_blood" } } };
            library.Add("combat_blood", @"{ ""duration"": 1, ""emitters"": [{ ""burst"": [5], ""life"": [5] }] }");
            var particles = new ParticleSystem(library, new FlatParticleTerrain());
            var world = new World();
            var blows = new Blows(world, particles);
            Mobile orc = world.GetOrCreateMobile(1), knight = world.GetOrCreateMobile(2), far = world.GetOrCreateMobile(3);
            (orc.X, orc.Y, knight.X, knight.Y, far.X, far.Y) = (100, 100, 101, 100, 110, 100);
            uint now = Time.Ticks;

            void After(uint ms)
            {
                Time.Ticks += ms;
                blows.Update();
            }

            try
            {
                // Hurt with nobody swinging, or only someone out of reach: a spell.
                blows.Struck(orc);
                blows.Moved(far, Blows.Move.Blow);
                blows.Struck(orc);
                After(1000);
                particles.EffectCount.Should().Be(0);

                // A blow that misses.
                blows.Moved(knight, Blows.Move.Blow);
                After(1000);
                particles.EffectCount.Should().Be(0);

                // One that hits, told of in three ways, and seen when the weapon gets there.
                blows.Moved(knight, Blows.Move.Blow);
                blows.Moved(orc, Blows.Move.Flinch);
                blows.Struck(orc);
                blows.Struck(orc);
                After(100);
                particles.EffectCount.Should().Be(0);
                After(200);
                particles.EffectCount.Should().Be(1);

                // An arrow that hits, seen as it arrives.
                After(1000);
                var arrow = (GameEffect)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MovingEffect));
                blows.Flies(arrow, 0x0F42, far, orc);
                blows.Struck(orc);
                After(400);
                particles.EffectCount.Should().Be(1);
                typeof(GameObject).GetProperty("IsDestroyed").SetValue(arrow, true);
                After(16);
                particles.EffectCount.Should().Be(2);
            }
            finally
            {
                Time.Ticks = now;
            }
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

                if (id == "arrow_trail" || id.StartsWith("combat_"))
                {
                    kind.Should().Be(EffectKind.Combat);
                }
                else if (id.StartsWith("weather_"))
                {
                    kind.Should().Be(EffectKind.Weather);
                }
                else if (id.StartsWith("leaf_"))
                {
                    kind.Should().Be(EffectKind.Leaves);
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
    }
}
