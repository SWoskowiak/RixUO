// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Data;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // Bless and Curse from stat changes, for servers that send no buff packets.
    public class StatBuffDetectorTests
    {
        private readonly StatBuffDetector _d = new StatBuffDetector();
        private double _now = 100;

        private void Effect() => _d.OnEffect(_now);

        private void Stats(int str, int dex, int intel)
        {
            _d.OnStatsChanged(str, dex, intel, _now);
        }

        private void Wait(double seconds = 0.5)
        {
            _now += seconds;
            _d.Update(_now);
        }

        [Fact]
        public void BlessCastAndWearingOff()
        {
            Effect();
            Stats(11, 11, 11);
            _d.Blessed.Should().BeFalse("it decides after the window");
            Wait();
            _d.Blessed.Should().BeTrue();
            _d.Has((int)BuffIconType.Bless).Should().BeTrue();

            Wait(120);
            Stats(-11, -11, -11);
            Wait();
            _d.Blessed.Should().BeFalse();
            _d.Cursed.Should().BeFalse();
        }

        [Fact]
        public void AmountsMayDifferPerStat()
        {
            // AOS-style bless gives a percentage of each stat.
            Effect();
            Stats(9, 12, 7);
            Wait();
            _d.Blessed.Should().BeTrue();
        }

        [Fact]
        public void TheEffectMayArriveJustAfterTheStats()
        {
            Stats(-8, -8, -8);
            _now += 0.1;
            Effect();
            Wait();
            _d.Cursed.Should().BeTrue();
        }

        [Fact]
        public void CurseCastAndWearingOff()
        {
            Effect();
            Stats(-8, -8, -8);
            Wait();
            _d.Cursed.Should().BeTrue();
            _d.Has((int)BuffIconType.Curse).Should().BeTrue();

            // Coming back up without an effect is the curse ending, not a bless.
            Wait(60);
            Stats(8, 8, 8);
            Wait();
            _d.Cursed.Should().BeFalse();
            _d.Blessed.Should().BeFalse();
        }

        [Fact]
        public void CurseReplacesBlessAndBlessReplacesCurse()
        {
            Effect();
            Stats(11, 11, 11);
            Wait();

            Wait(5);
            Effect();
            Stats(-19, -19, -19);
            Wait();
            _d.Blessed.Should().BeFalse();
            _d.Cursed.Should().BeTrue();

            Wait(5);
            Effect();
            Stats(19, 19, 19);
            Wait();
            _d.Blessed.Should().BeTrue();
            _d.Cursed.Should().BeFalse();
        }

        [Fact]
        public void CurseCancelsBlessAndOnlyASecondCurseCurses()
        {
            Effect();
            Stats(11, 11, 11);
            Wait();
            _d.Blessed.Should().BeTrue();

            // Curse on a blessed character: the stats fall back to normal, neither buff is up.
            Wait(5);
            Effect();
            Stats(-11, -11, -11);
            Wait();
            _d.Blessed.Should().BeFalse();
            _d.Cursed.Should().BeFalse();
            (_d.Str, _d.Dex, _d.Int).Should().Be((0, 0, 0));

            Wait(5);
            Effect();
            Stats(-11, -11, -11);
            Wait();
            _d.Cursed.Should().BeTrue();

            // It wears off without an effect.
            Wait(60);
            Stats(11, 11, 11);
            Wait();
            _d.Cursed.Should().BeFalse();
            _d.Blessed.Should().BeFalse();
        }

        [Fact]
        public void BlessCancelsCurse()
        {
            Effect();
            Stats(-8, -8, -8);
            Wait();

            Wait(5);
            Effect();
            Stats(8, 8, 8);
            Wait();
            _d.Cursed.Should().BeFalse();
            _d.Blessed.Should().BeFalse();
        }

        [Fact]
        public void AWeakerCurseLeavesSomeBless()
        {
            Effect();
            Stats(11, 11, 11);
            Wait();
            Wait(5);
            Effect();
            Stats(-8, -8, -8);
            Wait();
            _d.Blessed.Should().BeTrue();

            // The combined bonus wears off at once.
            Wait(60);
            Stats(-3, -3, -3);
            Wait();
            _d.Blessed.Should().BeFalse();
        }

        [Fact]
        public void AnOldEffectDoesNotCount()
        {
            Effect();
            Wait(10);
            Stats(-8, -8, -8);
            Wait();
            _d.Cursed.Should().BeFalse();
        }

        [Fact]
        public void ChangesWithoutAnEffectAreNotSpells()
        {
            Stats(10, 0, 0);    // strength potion
            Wait();
            Stats(1, 1, -1);    // mixed
            Wait();
            Stats(0, 0, 0);
            Wait();
            (_d.Str, _d.Dex, _d.Int).Should().Be((0, 0, 0));
            _d.Has((int)BuffIconType.Strength).Should().BeFalse();
        }

        [Theory]
        [InlineData(1, 0, 0, (int)BuffIconType.Strength)]
        [InlineData(-1, 0, 0, (int)BuffIconType.Weaken)]
        [InlineData(0, 1, 0, (int)BuffIconType.Agility)]
        [InlineData(0, -1, 0, (int)BuffIconType.Clumsy)]
        [InlineData(0, 0, 1, (int)BuffIconType.Cunning)]
        [InlineData(0, 0, -1, (int)BuffIconType.FeebleMind)]
        public void SingleStatSpellsComeAndGo(int s, int d, int i, int buff)
        {
            Effect();
            Stats(s * 11, d * 11, i * 11);
            Wait();
            _d.Has(buff).Should().BeTrue();
            _d.Blessed.Should().BeFalse();

            // Wears off: the stat moves back without an effect.
            Wait(60);
            Stats(-s * 11, -d * 11, -i * 11);
            Wait();
            _d.Has(buff).Should().BeFalse();
        }

        [Fact]
        public void WeakenCancelsStrength()
        {
            Effect();
            Stats(11, 0, 0);
            Wait();
            Wait(5);
            Effect();
            Stats(-11, 0, 0);
            Wait();
            _d.Has((int)BuffIconType.Strength).Should().BeFalse();
            _d.Has((int)BuffIconType.Weaken).Should().BeFalse();
        }

        [Fact]
        public void BlessHidesItsSingleStatsAndAPotionDoesNotEndIt()
        {
            Effect();
            Stats(11, 11, 11);
            Wait();
            _d.Has((int)BuffIconType.Strength).Should().BeFalse("Bless shows instead");

            // A strength potion comes and goes while blessed.
            Wait(5);
            Stats(10, 0, 0);
            Wait();
            Wait(30);
            Stats(-10, 0, 0);
            Wait();
            _d.Blessed.Should().BeTrue();
        }

        [Fact]
        public void BlessOnTopOfStrengthIsBless()
        {
            // The server keeps the larger strength bonus, so only dexterity and intelligence rise.
            Effect();
            Stats(11, 0, 0);
            Wait();
            Wait(5);
            Effect();
            Stats(0, 11, 11);
            Wait();
            _d.Blessed.Should().BeTrue();
        }

        [Fact]
        public void ChangesInOneWindowAddUp()
        {
            Effect();
            Stats(11, 0, 0);
            _now += 0.05;
            Stats(0, 11, 0);
            _now += 0.05;
            Stats(0, 0, 11);
            Wait();
            _d.Blessed.Should().BeTrue();
        }

        [Fact]
        public void BlessWithoutASeenEffectStillCounts()
        {
            Stats(11, 11, 11);
            Wait();
            _d.Blessed.Should().BeTrue();

            _d.Reset();
            _d.Blessed.Should().BeFalse();
        }

        [Fact]
        public void DetectedBlessShowsTheAuraUntilTheServerSendsRealBuffs()
        {
            var library = new ParticleTestLibrary();
            library.Add("buff_bless", @"{ ""duration"": -1, ""emitters"": [{ ""name"": ""m"", ""rate"": 30, ""life"": [1] }] }");
            library.SetBindings(@"{ ""bindings"": [{ ""name"": ""bless"", ""buff"": ""Bless"", ""attach"": ""buff_bless"" }] }");
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            var buffs = new ParticleBuffs(system);
            var none = new Dictionary<BuffIconType, BuffIcon>();

            buffs.Detected.OnEffect(1);
            buffs.Detected.OnStatsChanged(11, 11, 11, 1);
            buffs.Detected.Update(2);
            buffs.Update(none, Vector2.Zero, 0);
            buffs.IsShowing((int)BuffIconType.Bless).Should().BeTrue();

            // A server that sends buffs is trusted instead: its (missing) Bless wins.
            var other = new Dictionary<BuffIconType, BuffIcon> { [BuffIconType.Protection] = new BuffIcon(BuffIconType.Protection, 0, 0, "") };
            buffs.Update(other, Vector2.Zero, 0);
            buffs.ServerSendsBuffs.Should().BeTrue();
            buffs.IsShowing((int)BuffIconType.Bless).Should().BeFalse();

            buffs.ResetDetection();
            buffs.ServerSendsBuffs.Should().BeFalse();
        }
    }
}
