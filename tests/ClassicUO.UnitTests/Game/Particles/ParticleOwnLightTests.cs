// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // An item effect with a light draws that light in place of the client's own light for the
    // object (a lit torch or candle), so only one of the two is ever drawn.
    public class ParticleOwnLightTests
    {
        private const float DT = 1f / 60f;

        private const string FLAME = @"{ ""duration"": -1,
            ""light"": { ""radius"": 2.5, ""intensity"": 0.9, ""flicker"": 0.05, ""flickerSpeed"": 2.5 },
            ""emitters"": [{ ""name"": ""glow"", ""rate"": 5, ""life"": [1] }] }";

        private const string SMOKE = @"{ ""duration"": -1,
            ""emitters"": [{ ""name"": ""smoke"", ""rate"": 5, ""life"": [1] }] }";

        private static (ParticleSystem system, ParticleItems items) Create()
        {
            var library = new ParticleTestLibrary();
            library.Add("flame", FLAME);
            library.Add("smoke", SMOKE);
            library.SetBindings(@"{ ""bindings"": [
                { ""name"": ""candle"", ""items"": [""0x0A0F""], ""attach"": ""flame"" },
                { ""name"": ""forge end"", ""items"": [""0x199A""], ""attach"": ""smoke"" }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            return (system, new ParticleItems(system));
        }

        private static void Run(ParticleSystem system, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                system.Update(DT);
            }
        }

        [Fact]
        public void AnEffectWithALightReplacesTheObjectsOwnLight()
        {
            var (system, items) = Create();
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0A0F, new Vector3(10, 10, 0)) });
            Run(system, 60);

            system.BuildLights(1f).Length.Should().Be(1, "the effect's light is drawn");
            items.ReplacesLight(0x0A0F, 7).Should().BeTrue("so the client's light for the candle is not");
            items.ReplacesLight(0x0A0E, 8).Should().BeFalse("objects without an effect keep their own light");
        }

        [Fact]
        public void AnEffectWithoutALightLeavesTheObjectsLightAlone()
        {
            var (system, items) = Create();
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x199A, new Vector3(10, 10, 0)) });
            Run(system, 60);

            system.BuildLights(1f).Length.Should().Be(0);
            items.ReplacesLight(0x199A, 7).Should().BeFalse();
        }

        [Fact]
        public void TheObjectsLightComesBackWhenItsEffectStops()
        {
            var (system, items) = Create();
            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0A0F, new Vector3(10, 10, 0)) });
            Run(system, 10);
            items.ReplacesLight(0x0A0F, 7).Should().BeTrue();

            items.Scan(Array.Empty<ParticleItems.ItemInfo>());

            items.ReplacesLight(0x0A0E, 7).Should().BeFalse("the candle was put out: the unlit graphic has no effect");
        }

        [Fact]
        public void ARelitCandleNeverFlashesItsOldLight()
        {
            var (system, items) = Create();
            items.Scan(Array.Empty<ParticleItems.ItemInfo>());
            items.Due(0.06f).Should().BeFalse("a scan just ran");

            // Relit between scans: its effect has not started yet, but its binding has a light.
            items.ReplacesLight(0x0A0F, 7).Should().BeTrue("the client's light must not show before the effect's fades in");
            items.Due(0.001f).Should().BeTrue("the next update scans at once to start the effect");

            items.Scan(new[] { new ParticleItems.ItemInfo(7, 0x0A0F, new Vector3(10, 10, 0)) });
            Run(system, 30);
            system.BuildLights(1f).Length.Should().Be(1);
            items.ReplacesLight(0x0A0F, 7).Should().BeTrue();
        }
    }
}
