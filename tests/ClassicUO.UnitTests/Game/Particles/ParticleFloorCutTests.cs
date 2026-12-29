// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // Indoors the client cuts away upper floors and roofs: nothing at or above that height is
    // drawn. Particles and effect lights follow the same cut, except weather.
    public class ParticleFloorCutTests
    {
        private const float DT = 1f / 60f;

        private static (ParticleSystem system, ParticleTestLibrary library) Create()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 8192, MaxLights = 64 } };

            return (new ParticleSystem(library, new FlatParticleTerrain { Z = 0 }), library);
        }

        private static void Run(ParticleSystem system, float seconds)
        {
            for (float t = 0; t < seconds; t += DT)
            {
                system.Update(DT);
            }
        }

        private static int Drawn(ParticleSystem system)
        {
            system.BuildInstances(out ReadOnlySpan<ParticleInstance> add, out ReadOnlySpan<ParticleInstance> alpha);

            return add.Length + alpha.Length;
        }

        [Fact]
        public void EffectsOnAHiddenUpperFloorDrawAndLightNothing()
        {
            var (system, library) = Create();
            library.Add("forge", @"{ ""duration"": -1, ""light"": { ""radius"": 2 }, ""emitters"": [
                { ""name"": ""smoke"", ""blend"": ""alpha"", ""rate"": 30, ""life"": [10], ""spawn"": { ""z"": [5, 6] } },
                { ""name"": ""embers"", ""rate"": 30, ""life"": [10], ""spawn"": { ""z"": [5, 6] }, ""light"": { ""chance"": 1 } }
            ] }");
            system.Attach("forge", new Vector3(10, 10, 20));
            Run(system, 0.5f);

            int drawn = Drawn(system);
            int lights = system.BuildLights(1f).Length;
            drawn.Should().BeGreaterThan(0);
            lights.Should().BeGreaterThan(1);

            system.SetCutZ(20); // the player went downstairs: the floor at z 20 is cut away
            Drawn(system).Should().Be(0);
            system.BuildLights(1f).Length.Should().Be(0);

            system.SetCutZ(float.MaxValue); // back upstairs: everything shows again, nothing was lost
            Drawn(system).Should().BeGreaterThanOrEqualTo(drawn);
            system.BuildLights(1f).Length.Should().BeGreaterThanOrEqualTo(lights);
        }

        [Fact]
        public void SmokeFromDownstairsStopsAtTheCeiling()
        {
            var (system, library) = Create();
            library.Add("smoke", @"{ ""duration"": -1, ""emitters"": [
                { ""name"": ""smoke"", ""blend"": ""alpha"", ""rate"": 60, ""life"": [10], ""velocity"": { ""up"": [20, 20] } }
            ] }");
            system.Attach("smoke", new Vector3(10, 10, 0));
            Run(system, 2f); // rising 20 z a second: the oldest are near z 40

            ParticlePool p = system.Pool;
            int below = Enumerable.Range(0, p.Count).Count(i => p.Z[i] < 20f);
            below.Should().BeInRange(1, p.Count - 1);

            system.SetCutZ(20);
            Drawn(system).Should().Be(below);
        }

        [Fact]
        public void WeatherIgnoresTheCut()
        {
            var (system, library) = Create();
            library.Add("rain", @"{ ""duration"": -1, ""emitters"": [
                { ""name"": ""drops"", ""rate"": 300, ""life"": [5], ""spawn"": { ""shape"": ""view"", ""z"": [40, 60] } }
            ] }");
            system.SetView(new Rectangle(0, 0, 1280, 720));
            system.Attach("rain", new Vector3(500, 500, 0));
            Run(system, 0.3f);

            int drawn = Drawn(system);
            drawn.Should().BeGreaterThan(0);

            system.SetCutZ(20); // indoors: rain outside still falls from high above
            Drawn(system).Should().Be(drawn);
        }
    }
}
