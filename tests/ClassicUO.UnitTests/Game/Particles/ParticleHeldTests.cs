// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // Held item bindings: an effect on an item a character holds (a lit lantern), moved with the
    // character every frame, apart from the ground bindings on the same graphics.
    public class ParticleHeldTests
    {
        private const float DT = 1f / 60f;

        private const string LAMP = @"{ ""duration"": -1, ""light"": { ""radius"": 2.7, ""intensity"": 0.9 }, ""emitters"": [] }";

        private const string HELD = @"{ ""duration"": -1, ""light"": { ""radius"": 2.7, ""intensity"": 0.9, ""flicker"": 0.08, ""flickerSpeed"": 3 }, ""emitters"": [] }";

        private static (ParticleSystem system, ParticleItems items) Create()
        {
            var library = new ParticleTestLibrary();
            library.Add("lamp", LAMP);
            library.Add("held", HELD);
            library.SetBindings(@"{ ""bindings"": [
                { ""name"": ""lantern"", ""items"": [""0x0A15""], ""attach"": ""lamp"" },
                { ""name"": ""held lantern"", ""items"": [""0x0A15""], ""attach"": ""held"", ""height"": 9, ""held"": true }] }");
            library.Errors.Should().BeEmpty();
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });

            return (system, new ParticleItems(system));
        }

        private static ParticleItems.HeldInfo Held(float x, float y) =>
            new ParticleItems.HeldInfo(7, 0x0A15, new Vector2((x - y) * 22f, (x + y) * 22f), 0f);

        [Fact]
        public void HeldBindingsAreKeptApartFromGroundOnes()
        {
            var (_, items) = Create();

            items.HasHeldBindings.Should().BeTrue();
            items.For(0x0A15).Attach.Should().Be("lamp", "a lantern on the ground keeps its own effect");
            items.HeldFor(0x0A15).Attach.Should().Be("held");
        }

        [Fact]
        public void AHeldLightFollowsTheCharacterSmoothlyAndReplacesTheClassicLight()
        {
            var (system, items) = Create();
            items.ReplacesHeldLight(0x0A15, 7).Should().BeTrue("the effect starts the frame it is first seen");

            // Walking half a tile in small steps: the light moves with every step, not per tile.
            float lastX = float.NaN;

            for (int i = 0; i <= 10; i++)
            {
                items.UpdateHeld(new[] { Held(10f + i * 0.05f, 10f) });
                system.Update(DT);
                system.BuildLights(1f);

                system.LightPoints.Length.Should().Be(1);
                LightPoint p = system.LightPoints[0];
                p.X.Should().BeApproximately(10f + i * 0.05f, 1e-3f);
                p.Z.Should().BeApproximately(9f, 1e-3f, "raised by the binding's height");

                if (!float.IsNaN(lastX))
                {
                    p.X.Should().BeGreaterThan(lastX);
                }

                lastX = p.X;
            }

            items.ReplacesHeldLight(0x0A15, 7).Should().BeTrue();
            items.HasLightNear(10, 10, 0, 4).Should().BeTrue("windows glow from a carried lantern");
        }

        [Fact]
        public void PuttingTheLanternAwayStopsItsEffect()
        {
            var (system, items) = Create();
            items.UpdateHeld(new[] { Held(10f, 10f) });
            system.Update(DT);

            items.UpdateHeld(Array.Empty<ParticleItems.HeldInfo>());

            items.HasLightNear(10, 10, 0, 4).Should().BeFalse();
        }

        [Fact]
        public void AHeldBindingCannotBeAChimney()
        {
            var errors = new System.Collections.Generic.List<string>();
            var list = ParticleCompiler.CompileBindings(@"{ ""bindings"": [
                { ""name"": ""h"", ""items"": [""0x0A15""], ""attach"": ""held"", ""held"": true, ""chimney"": true }] }", errors);

            list.Should().ContainSingle().Which.Chimney.Should().BeFalse();
            errors.Should().Contain(e => e.Contains("held item has no chimney"));
        }
    }
}
