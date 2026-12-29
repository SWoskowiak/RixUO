// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // The particle editor's 👁 toggles: hidden emitters and lights are not drawn but keep simulating.
    public class ParticleHiddenTests
    {
        private const float DT = 1f / 60f;

        private const string FX = @"{ ""duration"": -1,
            ""light"": { ""radius"": 2 },
            ""emitters"": [
                { ""name"": ""glow"", ""blend"": ""additive"", ""rate"": 60, ""life"": [10] },
                { ""name"": ""Smoke"", ""blend"": ""alpha"", ""rate"": 60, ""life"": [10] },
                { ""name"": ""sparks"", ""blend"": ""additive"", ""rate"": 60, ""life"": [10], ""light"": { ""chance"": 1 } }
            ] }";

        private static (ParticleSystem system, ParticleTestLibrary library) Run()
        {
            var library = new ParticleTestLibrary();
            library.Add("fx", FX);
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 });
            system.Play("fx", new Vector3(10, 10, 0));

            for (int i = 0; i < 30; i++)
            {
                system.Update(DT);
            }

            return (system, library);
        }

        private static (int additive, int alpha) Drawn(ParticleSystem system)
        {
            system.BuildInstances(out ReadOnlySpan<ParticleInstance> add, out ReadOnlySpan<ParticleInstance> alpha);

            return (add.Length, alpha.Length);
        }

        private static int Lights(ParticleSystem system) => system.BuildLights(1f).Length;

        [Fact]
        public void HiddenEmittersAreNotDrawnAndComeBackInFlight()
        {
            var (system, _) = Run();
            (int add, int alpha) all = Drawn(system);
            all.alpha.Should().BeGreaterThan(0);
            int particles = system.ParticleCount;

            // Case and spacing do not matter; unknown keys are ignored.
            system.SetHidden(new[] { "FX/smoke", " fx/sparks ", "fx/nope", "other/glow", "noslash" }, null);
            (int add, int alpha) shown = Drawn(system);
            shown.alpha.Should().Be(0);
            shown.add.Should().BeGreaterThan(0).And.BeLessThan(all.add);
            system.IsHidden("fx", "Smoke").Should().BeTrue();
            system.IsHidden("fx", "glow").Should().BeFalse();

            // Still simulated.
            system.ParticleCount.Should().Be(particles);

            system.SetHidden(null, null);
            Drawn(system).alpha.Should().BeGreaterThanOrEqualTo(all.alpha);
        }

        [Fact]
        public void HidingSparksAlsoHidesTheirLights()
        {
            var (system, _) = Run();
            int lights = Lights(system);
            lights.Should().BeGreaterThan(1); // the effect light plus one per spark

            system.SetHidden(new[] { "fx/sparks" }, null);
            Lights(system).Should().Be(1);

            system.SetHidden(new[] { "fx/sparks" }, new[] { "FX" });
            Lights(system).Should().Be(0);
            system.HiddenLightCount.Should().Be(1);
        }

        [Fact]
        public void HiddenEmittersStayHiddenAcrossAReload()
        {
            var (system, library) = Run();
            system.SetHidden(new[] { "fx/smoke" }, null);
            Drawn(system).alpha.Should().Be(0);

            // Saved again with a new emitter before it: slots are kept by name, the mask is rebuilt.
            library.Add("fx", FX.Replace(@"""emitters"": [", @"""emitters"": [ { ""name"": ""dust"", ""blend"": ""alpha"", ""rate"": 60, ""life"": [10] },"));
            system.Update(DT);
            system.Update(DT);

            system.BuildInstances(out _, out ReadOnlySpan<ParticleInstance> alpha);
            alpha.Length.Should().BeInRange(1, 4); // only the new dust, not the hidden smoke
        }
    }
}
