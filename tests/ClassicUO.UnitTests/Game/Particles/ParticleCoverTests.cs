// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // An item under a floor or roof is hidden by it while that cover is drawn, and the client
    // drops its light too. Its effect does the same: from outside, a torch downstairs neither
    // shows its flame nor lights the floor above; indoors, with the cover cut away, it does.
    // A chimney's smoke is the exception: it rises above the roof, but only from a chimney
    // whose top shows.
    public class ParticleCoverTests
    {
        private const float DT = 1f / 60f;

        private const string FLAME = @"{ ""duration"": -1, ""light"": { ""radius"": 2 }, ""emitters"": [
            { ""name"": ""glow"", ""rate"": 30, ""life"": [10], ""spawn"": { ""z"": [0, 1] } },
            { ""name"": ""sparks"", ""rate"": 30, ""life"": [10], ""spawn"": { ""z"": [0, 1] }, ""light"": { ""chance"": 1 } }
        ] }";

        private const string SMOKE = @"{ ""duration"": -1, ""emitters"": [
            { ""name"": ""smoke"", ""blend"": ""alpha"", ""rate"": 30, ""life"": [10], ""spawn"": { ""z"": [0, 1] } }
        ] }";

        private static (ParticleSystem system, ParticleItems items) Create()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 8192, MaxLights = 64 } };
            library.Add("flame", FLAME);
            library.Add("smoke", SMOKE);
            library.SetBindings(@"{ ""bindings"": [
                { ""name"": ""fireplace"", ""items"": [""0x0475""], ""attach"": ""flame"", ""height"": 7 },
                { ""name"": ""chimney"", ""items"": [""0x0475""], ""attach"": ""smoke"", ""height"": 33, ""chimney"": true }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            return (system, new ParticleItems(system));
        }

        private static void Run(ParticleSystem system, float seconds)
        {
            for (float t = 0; t < seconds; t += DT)
            {
                system.Update(DT);
            }
        }

        private static (int additive, int alpha) Drawn(ParticleSystem system)
        {
            system.BuildInstances(out ReadOnlySpan<ParticleInstance> add, out ReadOnlySpan<ParticleInstance> alpha);

            return (add.Length, alpha.Length);
        }

        [Fact]
        public void ACoveredEffectShowsOnlyWhileItsCoverIsCutAway()
        {
            var (system, items) = Create();

            // A fireplace on the ground floor (z 0) with the upper floor at z 20 over it, and its chimney cut off.
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0), coverZ: 20, open: false) });
            Run(system, 0.5f);

            // Outside: the upper floor is drawn, so the fire under it is hidden; its light still
            // lights what is under that floor (seen past an open side), but not the floor.
            Drawn(system).additive.Should().Be(0);
            system.BuildLights(1f).Length.Should().BeGreaterThan(1);
            system.LightPoints.ToArray().Should().OnlyContain(p => p.Ceiling == 20f);

            // Inside downstairs: the client cuts at the upper floor, z 20.
            system.SetCutZ(20);
            Drawn(system).additive.Should().BeGreaterThan(0);
            system.BuildLights(1f).Length.Should().BeGreaterThan(1, "the effect's light and the sparks' lights");
            system.LightPoints.ToArray().Should().OnlyContain(p => p.Ceiling == float.MaxValue, "nothing drawn over it");

            // Upstairs: the cut is higher, the floor at z 20 is drawn again and covers the fire.
            system.SetCutZ(40);
            Drawn(system).additive.Should().Be(0);
            system.BuildLights(1f).Length.Should().BeGreaterThan(1);
            system.LightPoints.ToArray().Should().OnlyContain(p => p.Ceiling == 20f);
        }

        // A torch at z 12 whose flame burns at 19, the floor above at 26. Something hanging over the
        // player's head on one tile brings the cut down to just that far.
        [Theory]
        [InlineData(26, true)]
        [InlineData(19, true)]
        [InlineData(13, true)]
        [InlineData(12, false)] // the torch is cut away itself
        public void AFlameShowsWheneverItsTorchDoes(int cut, bool shows)
        {
            var (system, items) = Create();
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 12), coverZ: 26, open: false) });
            system.SetCutZ(cut);
            Run(system, 0.5f);

            (Drawn(system).additive > 0).Should().Be(shows);
            (system.BuildLights(1f).Length > 1).Should().Be(shows);
        }

        [Fact]
        public void AnUncoveredEffectShowsEverywhere()
        {
            var (system, items) = Create();
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0)) });
            Run(system, 0.5f);

            Drawn(system).additive.Should().BeGreaterThan(0);
            system.BuildLights(1f).Length.Should().BeGreaterThan(1);
        }

        [Fact]
        public void ChimneySmokeRisesOnlyFromAChimneyThatShows()
        {
            var (system, items) = Create();

            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0), coverZ: 20, open: false) });
            items.Count.Should().Be(1, "a floor above cuts the chimney off: no smoke");
            Run(system, 0.5f);
            Drawn(system).alpha.Should().Be(0);

            // A top-floor fireplace: the roof covers the fire but the chimney rises through it.
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0), coverZ: 30, open: true) });
            items.Count.Should().Be(2, "the fire and its chimney's smoke");
            Run(system, 0.5f);

            (int additive, int alpha) = Drawn(system);
            alpha.Should().BeGreaterThan(0, "the roof does not hide the smoke above it");
            additive.Should().Be(0, "but it hides the fire under it");
        }

        [Fact]
        public void AnEffectsLightCountsForWindowsNearItOnItsFloor()
        {
            var (system, items) = Create();

            // A fire under the floor above, out of sight from outside: its room still glows through the windows.
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0), coverZ: 20, open: false) });
            Run(system, 0.2f);

            items.HasLightNear(13, 8, 0, 4).Should().BeTrue("a window three tiles away on the same floor");
            items.HasLightNear(15, 10, 0, 4).Should().BeFalse("five tiles away is too far");
            items.HasLightNear(10, 12, 20, 4).Should().BeFalse("a window on the floor above");
        }

        [Fact]
        public void TheChimneyBindingLeavesTheLightReplacementAlone()
        {
            var (system, items) = Create();
            items.HasChimney(0x0475).Should().BeTrue();
            items.HasChimney(0x0476).Should().BeFalse();
            items.For(0x0475).Attach.Should().Be("flame", "the first binding is the item's own");

            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0475, new Vector3(10, 10, 0)) });
            Run(system, 0.2f);

            items.ReplacesLight(0x0475, 7).Should().BeTrue("the fire's effect has a light");
        }
    }
}
