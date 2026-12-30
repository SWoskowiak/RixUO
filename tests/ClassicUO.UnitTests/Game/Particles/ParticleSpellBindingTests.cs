// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.Data;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // What the spell effects need from the engine: bindings told apart by sound, sound-only and
    // item bindings, area-sized effects, and flagged buffs (Poison, Paralyze) on any character.
    public class ParticleSpellBindingTests
    {
        private const float DT = 1f / 60f;
        private const string FX = @"{ ""duration"": -1, ""emitters"": [{ ""name"": ""m"", ""rate"": 30, ""life"": [1] }] }";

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
        public void SoundLogMatchesBySoundPlaceAndTime()
        {
            var log = new ParticleSoundLog();
            log.Add(0x1F2, 100, 200, 1000);

            log.Heard(0x1F2, 101, 198, 2, 1100).Should().BeTrue();
            log.Heard(0x1F2, 104, 200, 2, 1100).Should().BeFalse("too far");
            log.Heard(0x1F3, 100, 200, 2, 1100).Should().BeFalse("other sound");
            log.Heard(0x1F2, 100, 200, 2, 1000 + ParticleSoundLog.WINDOW_MS + 1).Should().BeFalse("too long ago");

            log.Clear();
            log.Heard(0x1F2, 100, 200, 2, 1100).Should().BeFalse();
        }

        [Fact]
        public void SoundOnlyAndItemBindingsCompile()
        {
            var errors = new List<string>();
            List<BindingDefinition> list = Compile(@"{ ""bindings"": [
                { ""name"": ""quake"", ""sound"": ""0x220"", ""caster"": ""self"", ""area"": { ""base"": 1, ""perMagery"": 15 }, ""impact"": ""q"" },
                { ""name"": ""recall"", ""sound"": ""0x1FC"", ""impact"": ""r"" },
                { ""name"": ""fire field"", ""items"": [""0x398C"", ""0x3996""], ""attach"": ""f"", ""height"": 2 }
            ] }", errors);
            errors.Should().BeEmpty();

            BindingDefinition quake = list[0];
            quake.IsSoundOnly.Should().BeTrue();
            quake.Caster.Should().Be(BindingCaster.Self);
            quake.Area.Tiles(100f).Should().Be(7f);
            quake.Area.Tiles(120f).Should().Be(9f);
            quake.Area.Tiles(0f).Should().Be(1f);

            list[1].IsSoundOnly.Should().BeTrue();
            list[1].Caster.Should().Be(BindingCaster.Any);

            BindingDefinition field = list[2];
            field.IsItem.Should().BeTrue();
            field.IsSoundOnly.Should().BeFalse();
            field.Items.Should().Equal(0x398C, 0x3996);

            // None of these match a server effect by graphic.
            BindingMatcher.Find(list, 0, 0, BindingEffectType.Fixed, id => true).Should().BeNull();
        }

        [Fact]
        public void SoundAndItemBindingProblemsAreReported()
        {
            var errors = new List<string>();
            List<BindingDefinition> list = Compile(@"{ ""bindings"": [
                { ""name"": ""noimpact"", ""sound"": ""0x220"", ""attach"": ""q"" },
                { ""name"": ""badsound"", ""sound"": ""loud"", ""impact"": ""q"" },
                { ""name"": ""areaany"", ""sound"": ""0x220"", ""area"": { ""base"": 1, ""perMagery"": 15 }, ""impact"": ""q"" },
                { ""name"": ""badcaster"", ""sound"": ""0x220"", ""caster"": ""me"", ""impact"": ""q"" },
                { ""name"": ""noattach"", ""items"": [""0x398C""], ""impact"": ""f"" },
                { ""name"": ""baditem"", ""items"": [""wall""], ""attach"": ""f"" },
                { ""name"": ""stray"", ""graphic"": ""0x36D4"", ""caster"": ""self"", ""attach"": ""f"" }
            ] }", errors);

            errors.Should().Contain(e => e.Contains("(noimpact)") && e.Contains("needs one"));
            errors.Should().Contain(e => e.Contains("(badsound)") && e.Contains("not a number like 0x1F2"));
            errors.Should().Contain(e => e.Contains("(areaany)") && e.Contains("needs caster 'self'"));
            errors.Should().Contain(e => e.Contains("(badcaster)") && e.Contains("unknown 'me'"));
            errors.Should().Contain(e => e.Contains("(noattach)") && e.Contains("needs an 'attach' effect"));
            errors.Should().Contain(e => e.Contains("(baditem)") && e.Contains("'wall' is not a graphic"));
            errors.Should().Contain(e => e.Contains("(stray)") && e.Contains("'caster' only applies"));

            list.Select(b => b.Name).Should().BeEquivalentTo("areaany", "badcaster", "stray");
            list.Single(b => b.Name == "areaany").Area.Should().BeNull();
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(7f)]
        public void AreaEmittersCoverTheSquareAndEdgeEmittersItsBorder(float tiles)
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 65536, MaxLights = 16 } };
            library.Add("fill", @"{ ""duration"": -1, ""emitters"": [{ ""name"": ""d"", ""spawn"": { ""shape"": ""area"" }, ""rate"": 10, ""life"": [10] }] }");
            library.Add("edge", @"{ ""duration"": -1, ""emitters"": [{ ""name"": ""e"", ""spawn"": { ""shape"": ""edge"" }, ""rate"": 10, ""life"": [10] }] }");
            library.Errors.Should().BeEmpty();

            foreach (string id in new[] { "fill", "edge" })
            {
                var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
                ParticleHandle h = system.Play(id, new Vector3(100, 100, 0));
                system.SetArea(h, tiles);

                for (int i = 0; i < 60; i++)
                {
                    system.Update(DT);
                }

                ParticlePool p = system.Pool;
                float side = 2 * tiles + 1;
                float expected = 10 * (id == "fill" ? side * side : side * 4);
                p.Count.Should().BeInRange((int)(expected * 0.8f), (int)(expected * 1.2f) + 2, $"{id} emits per tile");

                float h2 = tiles + 0.5f;

                for (int i = 0; i < p.Count; i++)
                {
                    float dx = Math.Abs(p.X[i] - 100), dy = Math.Abs(p.Y[i] - 100);
                    Math.Max(dx, dy).Should().BeLessThanOrEqualTo(h2 + 0.01f);

                    if (id == "edge")
                    {
                        Math.Max(dx, dy).Should().BeApproximately(h2, 0.01f, "edge particles sit on the border");
                    }
                }
            }
        }

        /// <summary>A slope along x, a wall on one tile, a cliff on another and a roof over a third.</summary>
        private sealed class SlopeTerrain : IParticleTerrain
        {
            public float GetGroundZ(int x, int y, float maxZ)
            {
                float land = (x, y) == (101, 101) ? 60 : (x - 100) * 5;

                return (x, y) == (100, 101) && maxZ >= 20 ? 20 : land <= maxZ ? land : ParticleTerrainConstants.NO_GROUND;
            }

            public bool IsBlocked(int x, int y, float z) => (x, y) == (99, 100);
        }

        [Fact]
        public void TilesEmittersPutOneOnTheGroundOfEveryFreeTile()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("spikes", @"{ ""duration"": 1, ""emitters"": [{ ""name"": ""s"", ""blend"": ""alpha"", ""spawn"": { ""shape"": ""tiles"" }, ""burst"": [1], ""life"": [10] }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new SlopeTerrain());
            ParticleHandle h = system.Play("spikes", new Vector3(100, 100, 0));
            system.SetArea(h, 2);
            system.Update(DT);

            ParticlePool p = system.Pool;
            var at = Enumerable.Range(0, p.Count).ToDictionary(i => (p.X[i], p.Y[i]), i => p.Z[i]);
            at.Should().HaveCount(24, "one on each of 5 x 5 tiles, less the one with the wall");
            at.Should().NotContainKey((99f, 100f));
            at[(100f, 100f)].Should().Be(0);
            at[(102f, 98f)].Should().Be(10, "they follow the slope up");
            at[(98f, 102f)].Should().Be(-10, "and down");
            at[(100f, 101f)].Should().Be(0, "a roof is not climbed");
            at[(101f, 101f)].Should().Be(60, "a cliff top is the only ground there");

            // Drawn far to near, since particles do not hide each other by depth.
            system.BuildInstances(out _, out ReadOnlySpan<ParticleInstance> alpha);
            var depths = alpha.ToArray().Select(i => MathF.Floor(i.PosRot.Z - 1f)).ToArray();
            depths.Should().HaveCount(24).And.BeInAscendingOrder();
        }

        [Fact]
        public void RisingSpritesKeepTheirBottomEdge()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 64, MaxLights = 16 } };
            library.Add("rise", @"{ ""duration"": 1, ""emitters"": [{ ""name"": ""s"", ""texture"": ""soft16"", ""blend"": ""alpha"", ""burst"": [1], ""life"": [1], ""riseOverLife"": [[0, 0], [0.2, 1], [0.8, 1], [1, 0]] }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            system.Play("rise", new Vector3(100, 100, 0));
            var rows = new List<float>();
            float full = library.Slots.First(s => s != null).Regions[0].Height;
            float bottom = 200 * 22f + full / 2;

            for (int i = 0; i < 70; i++)
            {
                system.Update(1f / 60f);
                system.BuildInstances(out _, out ReadOnlySpan<ParticleInstance> alpha);

                if (alpha.Length == 0)
                {
                    rows.Add(0);

                    continue;
                }

                float height = alpha[0].UV.ToVector4().W;
                (alpha[0].PosRot.Y + height / 2).Should().Be(bottom);
                rows.Add(height);
            }

            rows.Take(12).Should().BeInAscendingOrder("it comes up");
            rows.Skip(13).Take(34).Should().OnlyContain(r => r == full, "it stands");
            rows.Skip(48).Should().BeInDescendingOrder("it sinks back");
            rows.Skip(60).Should().OnlyContain(r => r == 0, "and is gone within its life");
        }

        [Fact]
        public void ItemEffectsFollowTheItemsOnTheGround()
        {
            var library = new ParticleTestLibrary();
            library.Add("fire_field", FX);
            library.SetBindings(@"{ ""bindings"": [{ ""name"": ""fire field"", ""items"": [""0x398C"", ""0x3996""], ""attach"": ""fire_field"", ""height"": 3 }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            var items = new ParticleItems(system);

            items.For(0x398C).Should().NotBeNull();
            items.For(0x0EED).Should().BeNull();

            items.Due(0f).Should().BeTrue("the first scan is due at once");
            items.Scan(new[]
            {
                new ParticleItems.ItemInfo(1, 0x398C, new Vector3(10, 10, 0)),
                new ParticleItems.ItemInfo(2, 0x3996, new Vector3(11, 10, 0)),
                new ParticleItems.ItemInfo(3, 0x0EED, new Vector3(12, 10, 0))
            });
            items.Count.Should().Be(2);
            system.EffectCount.Should().Be(2);
            items.Due(0.1f).Should().BeFalse();

            // The field expires item by item.
            items.Scan(new[] { new ParticleItems.ItemInfo(2, 0x3996, new Vector3(11, 10, 0)) });
            items.Count.Should().Be(1);

            items.Scan(Array.Empty<ParticleItems.ItemInfo>());
            items.Count.Should().Be(0);

            ParticleItems.Anchor(new BindingDefinition { Height = 3 }, new Vector3(10, 10, 5)).Should().Be(new Vector3(10, 10, 8));
        }

        [Fact]
        public void PoisonAndParalyzeShowOnAnyoneFromTheirFlags()
        {
            var library = new ParticleTestLibrary();
            library.Add("poisoned", FX);
            library.Add("paralyzed", FX);
            library.Add("blessed", FX);
            library.SetBindings(@"{ ""bindings"": [
                { ""name"": ""poison"", ""buff"": ""Poison"", ""attach"": ""poisoned"" },
                { ""name"": ""paralyze"", ""buff"": ""Paralyze"", ""attach"": ""paralyzed"" },
                { ""name"": ""bless"", ""buff"": ""Bless"", ""attach"": ""blessed"" }
            ] }");
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            var buffs = new ParticleBuffs(system);
            var none = new Dictionary<BuffIconType, BuffIcon>();
            buffs.TogglePreview((int)BuffIconType.Bless); // previews are yours alone

            buffs.Begin();
            buffs.Show(1, Vector2.Zero, 0, true, none, poisoned: true, paralyzed: false);
            buffs.Show(2, Vector2.Zero, 0, false, null, poisoned: true, paralyzed: true);
            buffs.Show(3, Vector2.Zero, 0, false, null, poisoned: false, paralyzed: false);
            buffs.End();

            buffs.IsShowing(1, (int)BuffIconType.Poison).Should().BeTrue();
            buffs.IsShowing(1, (int)BuffIconType.Bless).Should().BeTrue();
            buffs.IsShowing(2, (int)BuffIconType.Poison).Should().BeTrue();
            buffs.IsShowing(2, (int)BuffIconType.Paralyze).Should().BeTrue();
            buffs.IsShowing(2, (int)BuffIconType.Bless).Should().BeFalse();
            buffs.Count.Should().Be(4);

            // Cured, and the other character walked away.
            buffs.Begin();
            buffs.Show(1, Vector2.Zero, 0, true, none, poisoned: false, paralyzed: false);
            buffs.End();
            buffs.IsShowing(1, (int)BuffIconType.Poison).Should().BeFalse();
            buffs.IsShowing(2, (int)BuffIconType.Poison).Should().BeFalse();
            buffs.Count.Should().Be(1);
        }

        [Fact]
        public void StatSpellsShowFromTheDetector()
        {
            var library = new ParticleTestLibrary();
            library.Add("strong", FX);
            library.SetBindings(@"{ ""bindings"": [{ ""name"": ""strength"", ""buff"": ""Strength"", ""attach"": ""strong"" }] }");
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            var buffs = new ParticleBuffs(system);

            buffs.Detected.OnEffect(1);
            buffs.Detected.OnStatsChanged(11, 0, 0, 1);
            buffs.Detected.Update(2);
            buffs.Update(new Dictionary<BuffIconType, BuffIcon>(), Vector2.Zero, 0);

            buffs.IsShowing((int)BuffIconType.Strength).Should().BeTrue();
        }

        [Fact]
        public void OrbitTurnsParticlesAboutTheirSpawnCentre()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 64, MaxLights = 16 } };
            library.Add("ring", @"{ ""emitters"": [{ ""name"": ""r"", ""burst"": [8], ""life"": [10], ""spawn"": { ""radius"": [1, 1] }, ""velocity"": { ""orbit"": [90, 90] } }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            system.Play("ring", new Vector3(50, 50, 0));
            system.Update(DT);

            ParticlePool p = system.Pool;
            p.Count.Should().Be(8);
            float[] before = Enumerable.Range(0, p.Count).Select(i => MathF.Atan2(p.Y[i] - 50, p.X[i] - 50)).ToArray();

            for (int i = 0; i < 60; i++)
            {
                system.Update(DT);
            }

            for (int i = 0; i < p.Count; i++)
            {
                float dx = p.X[i] - 50, dy = p.Y[i] - 50;
                MathF.Sqrt(dx * dx + dy * dy).Should().BeApproximately(1f, 0.01f, "orbiting keeps the distance");
                float turned = MathF.Atan2(dy, dx) - before[i];
                turned = MathF.IEEERemainder(turned, MathF.PI * 2f);
                turned.Should().BeApproximately(MathF.PI / 2f, 0.05f, "90 degrees a second for one second");
            }
        }

        [Fact]
        public void ReleasedEffectsRunOutTheirOwnDuration()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("timed", @"{ ""duration"": 1, ""emitters"": [{ ""name"": ""m"", ""rate"": 60, ""life"": [10] }] }");
            library.Add("endless", FX);
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            ParticleHandle timed = system.Attach("timed", new Vector3(10, 10, 0));
            ParticleHandle endless = system.Attach("endless", new Vector3(20, 20, 0));

            for (int i = 0; i < 12; i++)
            {
                system.Update(DT);
            }

            system.Release(timed);
            system.Release(endless);
            endless.Instance.Stopped.Should().BeTrue("an effect with no duration of its own stops when released");
            timed.Instance.Stopped.Should().BeFalse();

            for (int i = 0; i < 120; i++)
            {
                system.Update(DT);
            }

            int fromTimed = Enumerable.Range(0, system.Pool.Count).Count(i => system.Pool.X[i] < 15);
            fromTimed.Should().BeInRange(54, 66, "it kept spawning until its 1 second was up, then stopped");
        }

        [Theory]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, 0x1F2, "heal")]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, 0x202, "greater heal")]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, 0x204, "paralyze")]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, 0x1FA, "magic lock")]
        [InlineData(0x3779, (int)BindingEffectType.Fixed, 0x1FA, "mark")]
        [InlineData(0x374A, (int)BindingEffectType.Fixed, 0x1E1, "curse")]
        [InlineData(0x375A, (int)BindingEffectType.Fixed, 0x1ED, "protection")]
        [InlineData(0x375A, (int)BindingEffectType.Fixed, 0x1E9, "magic reflection")]
        [InlineData(0x36D4, (int)BindingEffectType.Moving, 0x160, "meteor swarm")]
        [InlineData(0x36D4, (int)BindingEffectType.Moving, -1, "fireball")]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, -1, null)]
        [InlineData(0x376A, (int)BindingEffectType.Fixed, 0x3C4, null)]
        public void ShippedSpellBindingsAreToldApartBySound(int graphic, int type, int sound, string expected)
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            BindingDefinition b = BindingMatcher.Find(result.Bindings, 0, (ushort)graphic, (BindingEffectType)type, id => id == sound);

            b?.Name.Should().Be(expected);

            if (expected != null)
            {
                b.Should().NotBeNull();
            }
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
            all.Where(b => b.IsItem && b.Chimney).SelectMany(b => b.Items)
               .Should().BeSubsetOf(all.Where(b => b.IsItem && !b.Chimney && !b.Held).SelectMany(b => b.Items), "chimney smoke goes with a fire");
            all.Where(b => b.IsBuff).Select(b => b.Buff).Should().OnlyHaveUniqueItems();

            BindingDefinition quake = all.Single(b => b.Name == "earthquake");
            quake.Caster.Should().Be(BindingCaster.Self);
            quake.Area.Tiles(100).Should().Be(7, "1 + 100 / 15 tiles each way at 100 Magery");
        }

        [Fact]
        public void BurstEveryRepeatsTheBurstAlongTheEffectsPath()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("pulse", @"{ ""emitters"": [{ ""name"": ""p"", ""burst"": [10], ""burstEvery"": 0.1, ""life"": [10] }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            ParticleHandle h = system.Attach("pulse", new Vector3(0, 0, 0));

            // 1 second moving 6 tiles along x: bursts at 0, 0.1, ... 1.0 seconds.
            for (int i = 1; i <= 60; i++)
            {
                system.Move(h, new Vector3(i * 0.1f, 0, 0));
                system.Update(DT);
            }

            ParticlePool p = system.Pool;
            p.Count.Should().BeInRange(100, 110, "ten particles every 0.1 s");
            Enumerable.Range(0, p.Count).Select(i => (int)MathF.Round(p.X[i] / 0.6f)).Distinct().Count()
                      .Should().BeGreaterThanOrEqualTo(9, "each burst spawns where the effect was at its moment");
        }

        [Fact]
        public void BurstEveryRangeWaitsARandomTimeBeforeEachRepeat()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("torch", @"{ ""emitters"": [{ ""name"": ""p"", ""burst"": [1], ""burstEvery"": [1, 3], ""life"": [100] }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            const int TORCHES = 20;

            for (int t = 0; t < TORCHES; t++)
            {
                system.Attach("torch", new Vector3(t * 10, 0, 0));
            }

            // 12 seconds: a burst at 0, then one every 1 to 3 seconds: 5 to 13 per torch.
            for (int i = 0; i < 720; i++)
            {
                system.Update(DT);
            }

            ParticlePool p = system.Pool;
            int[] perTorch = new int[TORCHES];

            for (int i = 0; i < p.Count; i++)
            {
                perTorch[(int)MathF.Round(p.X[i] / 10f)]++;
            }

            perTorch.Should().OnlyContain(n => n >= 5 && n <= 13, "a 1 to 3 second wait between bursts");
            perTorch.Distinct().Count().Should().BeGreaterThan(1, "each torch draws its own waits, so they drift apart");
        }

        [Fact]
        public void BehindSpawnsBackAlongTheMotion()
        {
            // Moving right on screen: behind is straight to the left. Standing still there is no behind.
            Vector3 back = ParticleSystem.BehindOffset(new Vector3(5, -5, 0), 12);
            ((back.X - back.Y) * 22f).Should().BeApproximately(-12f, 1e-3f);
            ((back.X + back.Y) * 22f).Should().BeApproximately(0f, 1e-3f);
            ParticleSystem.BehindOffset(Vector3.Zero, 12).Should().Be(Vector3.Zero);
        }

        [Theory]
        [InlineData(0x0F42)]
        [InlineData(0x1BFE)]
        public void AnArrowLeavesAnEvenWhiteStreakBehindItsFeathersThatSoonFades(int graphic)
        {
            string dir = ParticleTestLibrary.ShippedDataDirectory();
            var errors = new System.Collections.Generic.List<string>();
            var bindings = ParticleCompiler.CompileBindings(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "bindings.json")), errors);
            BindingDefinition b = BindingMatcher.Find(bindings, 0, (ushort)graphic, BindingEffectType.Moving, null);
            b.Attach.Should().Be("arrow_trail");
            b.HideSprite.Should().BeFalse();
            BindingMatcher.Find(bindings, 0, (ushort)graphic, BindingEffectType.Fixed, null).Should().BeNull("only one in flight");

            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("arrow_trail", System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "effects", "arrow_trail.json")));
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            ParticleHandle h = system.Attach("arrow_trail", new Vector3(10, 10, 8));

            // Six tiles in six frames of a 60th of a second, about as fast as arrows go.
            for (int i = 1; i <= 6; i++)
            {
                system.Move(h, new Vector3(10 + i, 10, 8));
                system.Update(1f / 60f);
            }

            ParticlePool p = system.Pool;
            float[] along = Enumerable.Range(0, p.Count).Select(i => p.X[i]).OrderBy(x => x).ToArray();
            along.Length.Should().BeGreaterThan(100);
            ((16f - along[^1]) * 31.1f).Should().BeApproximately(12f, 1.5f, "it starts at the feathers");

            // The oldest, all but faded, go out one by one; before that there is a particle a pixel.
            float[] fresh = along.Where(x => x > 16f - 4.5f).ToArray();
            fresh.Zip(fresh.Skip(1), (a, c) => (c - a) * 31.1f).Max().Should().BeLessThan(2f, "no gaps");
            fresh[0].Should().BeLessThan(16f - 4.4f);

            system.Stop(h);

            for (int i = 0; i < 9; i++)
            {
                system.Update(1f / 60f);
            }

            p.Count.Should().Be(0, "a moment later it is gone");
        }

        [Fact]
        public void AcrossSpawnsAtBothTipsSquareToTheMotionWithOppositeOrbits()
        {
            // Moving right on screen (+x, -y in the world): the tips are straight above and below.
            Vector3 v = new Vector3(5, -5, 0);
            Vector3 up = ParticleSystem.AcrossOffset(v, 13);
            float sx = (up.X - up.Y) * 22f, sy = (up.X + up.Y) * 22f;
            sx.Should().BeApproximately(0f, 1e-3f);
            MathF.Abs(sy).Should().BeApproximately(13f, 1e-3f);

            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 4096, MaxLights = 16 } };
            library.Add("tips", @"{ ""emitters"": [{ ""name"": ""t"", ""rate"": 600, ""life"": [10], ""spawn"": { ""across"": 13 }, ""velocity"": { ""orbit"": [90, 90] } }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            ParticleHandle h = system.Attach("tips", new Vector3(10, 10, 0));

            for (int i = 1; i <= 6; i++)
            {
                system.Move(h, new Vector3(10 + i * 0.05f, 10 - i * 0.05f, 0));
                system.Update(DT);
            }

            ParticlePool p = system.Pool;
            p.Count.Should().BeGreaterThan(20);
            int above = 0, below = 0;

            for (int i = 0; i < p.Count; i++)
            {
                float rel = (p.X[i] + p.Y[i] - 20f) * 22f; // screen y relative to the path
                MathF.Abs(rel).Should().BeApproximately(13f, 1.5f, "every particle starts at a tip");

                if (rel < 0f)
                {
                    above++;
                    p.Orbit[i].Should().BeLessThan(0f);
                }
                else
                {
                    below++;
                    p.Orbit[i].Should().BeGreaterThan(0f);
                }
            }

            above.Should().BeGreaterThan(0);
            below.Should().BeGreaterThan(0);
        }

        [Fact]
        public void SpritesHideWhileABindingThatHidesThemMayStillMatch()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());
            List<BindingDefinition> all = result.Bindings;

            all.Single(b => b.Name == "cure").HideSprite.Should().BeTrue("Cure replaces the game's sprite");
            BindingMatcher.AnyHidesSprite(all, 0, 0x373A, BindingEffectType.Fixed, _ => true).Should().BeTrue("0x373A may still turn out to be Cure");
            BindingMatcher.AnyHidesSprite(all, 0, 0x376A, BindingEffectType.Fixed, _ => true).Should().BeFalse("no 0x376A spell hides its sprite");
            BindingMatcher.Find(all, 0, 0x373A, BindingEffectType.Fixed, id => id == 0x1EA).HideSprite.Should().BeFalse("Bless shares the graphic and keeps its sprite");
        }

        [Fact]
        public void StaticsWithoutSerialsAreKeptApartByPlaceAndGraphic()
        {
            ulong a = ParticleItems.PlaceKey(1500, 1600, 5, 0xFB1);
            ParticleItems.PlaceKey(1500, 1600, 5, 0xFB1).Should().Be(a, "the same static scans to the same key");
            new[] { ParticleItems.PlaceKey(1501, 1600, 5, 0xFB1), ParticleItems.PlaceKey(1500, 1601, 5, 0xFB1), ParticleItems.PlaceKey(1500, 1600, -5, 0xFB1), ParticleItems.PlaceKey(1500, 1600, 5, 0xFB2), 0x40000001UL }
                .Should().NotContain(a, "other places, graphics and item serials differ");

            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());
            BindingDefinition forge = result.Bindings.Single(b => b.Name == "small forge");
            forge.Items.Should().Contain(0xFB1);
            result.Effects.Should().Contain(e => e.Id == "forge_small");
        }
    }
}
