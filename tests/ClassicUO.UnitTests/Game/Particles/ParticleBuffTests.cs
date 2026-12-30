// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Data;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleBuffTests
    {
        private const float DT = 1f / 60f;

        private const string AURA = @"{ ""duration"": -1, ""emitters"": [{
            ""name"": ""motes"", ""rate"": 30, ""life"": [1],
            ""velocity"": { ""up"": [5] }
        }] }";

        private static (ParticleBuffs buffs, ParticleSystem system, ParticleTestLibrary library) Create(string bindings = null)
        {
            var library = new ParticleTestLibrary();
            library.Add("buff_bless", AURA);
            library.Add("buff_strength", AURA);
            library.SetBindings(bindings ?? @"{ ""bindings"": [
                { ""name"": ""bless"", ""buff"": ""Bless"", ""attach"": ""buff_bless"", ""height"": 4 },
                { ""name"": ""strength"", ""buff"": ""strength"", ""attach"": ""buff_strength"" }
            ] }");
            library.Errors.Should().BeEmpty();

            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            return (new ParticleBuffs(system), system, library);
        }

        private static Dictionary<BuffIconType, BuffIcon> Buffs(params BuffIconType[] types)
        {
            var d = new Dictionary<BuffIconType, BuffIcon>();

            foreach (BuffIconType t in types)
            {
                d[t] = new BuffIcon(t, 0x754C, 0, "");
            }

            return d;
        }

        private static void Step(ParticleBuffs buffs, ParticleSystem system, IReadOnlyDictionary<BuffIconType, BuffIcon> active, int frames = 1)
        {
            for (int i = 0; i < frames; i++)
            {
                buffs.Update(active, new Vector2(0, 100), 0);
                system.Update(DT);
            }
        }

        [Fact]
        public void BuffBindingsCompileByNameOrNumber()
        {
            var errors = new List<string>();
            List<BindingDefinition> list = ParticleCompiler.CompileBindings(@"{ ""bindings"": [
                { ""name"": ""a"", ""buff"": ""Bless"", ""attach"": ""x"" },
                { ""name"": ""b"", ""buff"": ""bLeSs"", ""attach"": ""x"" },
                { ""name"": ""c"", ""buff"": """ + (int)BuffIconType.Bless + @""", ""attach"": ""x"" },
                { ""name"": ""d"", ""buff"": ""0x" + ((int)BuffIconType.Bless).ToString("X") + @""", ""attach"": ""x"" }
            ] }", errors);

            errors.Should().BeEmpty();
            list.Should().HaveCount(4).And.OnlyContain(b => b.IsBuff && b.Buff == (int)BuffIconType.Bless);
            list.Should().OnlyContain(b => b.Particle < 0 && b.Graphic < 0); // never matched as a server effect
        }

        [Fact]
        public void BuffBindingProblemsAreReported()
        {
            var errors = new List<string>();
            List<BindingDefinition> list = ParticleCompiler.CompileBindings(@"{ ""bindings"": [
                { ""name"": ""typo"", ""buff"": ""Blesss"", ""attach"": ""x"" },
                { ""name"": ""list"", ""buff"": ""Bless,Curse"", ""attach"": ""x"" },
                { ""name"": ""noattach"", ""buff"": ""Bless"", ""impact"": ""x"" },
                { ""name"": ""extras"", ""buff"": ""Curse"", ""attach"": ""x"", ""impact"": ""y"", ""graphic"": ""0x36D4"" }
            ] }", errors);

            errors.Should().Contain(e => e.Contains("(typo)") && e.Contains("unknown buff 'Blesss'"));
            errors.Should().Contain(e => e.Contains("(list)") && e.Contains("unknown buff"));
            errors.Should().Contain(e => e.Contains("(noattach)") && e.Contains("needs an 'attach' effect"));
            errors.Should().Contain(e => e.Contains("(extras)") && e.Contains("'particle' and 'graphic' are ignored"));
            errors.Should().Contain(e => e.Contains("(extras)") && e.Contains("'impact' is ignored"));

            BindingDefinition extras = list.Should().ContainSingle().Subject;
            extras.Name.Should().Be("extras");
            extras.Buff.Should().Be((int)BuffIconType.Curse);
            extras.Graphic.Should().Be(-1);
            extras.Impact.Should().BeNull();
        }

        [Fact]
        public void EffectShowsOnlyWhileTheBuffIsUp()
        {
            var (buffs, system, _) = Create();

            Step(buffs, system, Buffs());
            buffs.Count.Should().Be(0);
            system.EffectCount.Should().Be(0);

            Step(buffs, system, Buffs(BuffIconType.Bless), 30);
            buffs.IsShowing((int)BuffIconType.Bless).Should().BeTrue();
            buffs.IsShowing((int)BuffIconType.Strength).Should().BeFalse();
            system.EffectCount.Should().Be(1);
            system.ParticleCount.Should().BeGreaterThan(0);

            Step(buffs, system, Buffs(BuffIconType.Bless, BuffIconType.Strength));
            buffs.Count.Should().Be(2);
            system.EffectCount.Should().Be(2);

            // Bless ends: its effect stops emitting, its motes finish their lives, then it is gone.
            Step(buffs, system, Buffs(BuffIconType.Strength), 120);
            buffs.IsShowing((int)BuffIconType.Bless).Should().BeFalse();
            buffs.Count.Should().Be(1);
            system.EffectCount.Should().Be(1);

            // No player.
            Step(buffs, system, null, 120);
            buffs.Count.Should().Be(0);
            system.EffectCount.Should().Be(0);
        }

        [Fact]
        public void EffectComesBackAfterTheParticlesAreCleared()
        {
            var (buffs, system, _) = Create();
            Dictionary<BuffIconType, BuffIcon> up = Buffs(BuffIconType.Bless);

            Step(buffs, system, up, 5);
            system.Clear();
            system.EffectCount.Should().Be(0);

            Step(buffs, system, up);
            system.EffectCount.Should().Be(1);
            buffs.Count.Should().Be(1);
        }

        [Fact]
        public void NothingShowsWhileParticlesAreOff()
        {
            var (buffs, system, library) = Create();
            library.Config.Enabled = false;

            Step(buffs, system, Buffs(BuffIconType.Bless), 10);

            buffs.Count.Should().Be(0);
            system.EffectCount.Should().Be(0);
        }

        [Fact]
        public void MissingEffectShowsNothing()
        {
            var (buffs, system, _) = Create(@"{ ""bindings"": [{ ""name"": ""bless"", ""buff"": ""Bless"", ""attach"": ""no_such_effect"" }] }");

            Step(buffs, system, Buffs(BuffIconType.Bless), 5);

            buffs.Count.Should().Be(0);
            system.EffectCount.Should().Be(0);
        }

        [Fact]
        public void PreviewShowsTheEffectWithoutTheBuff()
        {
            var (buffs, system, _) = Create();
            int bless = (int)BuffIconType.Bless;

            buffs.TogglePreview(bless).Should().BeTrue();
            Step(buffs, system, Buffs());
            buffs.IsShowing(bless).Should().BeTrue();
            buffs.PreviewCount.Should().Be(1);

            buffs.TogglePreview(bless).Should().BeFalse();
            Step(buffs, system, Buffs());
            buffs.IsShowing(bless).Should().BeFalse();

            buffs.TogglePreview(bless);
            buffs.ClearPreviews();
            Step(buffs, system, Buffs());
            buffs.Count.Should().Be(0);
        }

        [Fact]
        public void AnchorRaisesTheEffectAboveTheFeetOnTheSameTile()
        {
            var b = new BindingDefinition { Buff = 1, Height = 10 };
            var feet = new Vector2((7 - 3) * 22f, (7 + 3) * 22f - 5 * 4f);

            Vector3 at = ParticleBuffs.Anchor(b, feet, 5);

            at.X.Should().BeApproximately(7f, 1e-4f);
            at.Y.Should().BeApproximately(3f, 1e-4f);
            at.Z.Should().Be(15f);

            // The offset nudges in screen pixels: 22 px right is half a tile along x and against y.
            b.Offset = new Vector2(22, 0);
            at = ParticleBuffs.Anchor(b, feet, 5);
            at.X.Should().BeApproximately(7.5f, 1e-4f);
            at.Y.Should().BeApproximately(2.5f, 1e-4f);
        }

        [Fact]
        public void ShippedBlessBindingShowsTheBlessEffect()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            BindingDefinition bless = result.Bindings.Find(b => b.Name == "bless aura");
            bless.Should().NotBeNull();
            bless.Buff.Should().Be((int)BuffIconType.Bless);
            bless.Attach.Should().Be("spell_buff_bless");
            result.Effects.Should().Contain(e => e.Id == "spell_buff_bless");
        }
    }
}
