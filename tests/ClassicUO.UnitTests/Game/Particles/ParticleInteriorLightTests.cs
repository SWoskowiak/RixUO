// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // Indoors an effect's light also casts a second, wider and dimmer pool that fills the room:
    // by default twice its radius at the config's share of its intensity, or as its "interior" says.
    public class ParticleInteriorLightTests
    {
        private const float DT = 1f / 60f;

        private static ParticleSystem Create(string light, bool indoors, ParticleConfig config = null)
        {
            var library = new ParticleTestLibrary { Config = config ?? new ParticleConfig { MaxParticles = 1024, MaxLights = 16 } };
            library.Add("lamp", $@"{{ ""duration"": -1, ""light"": {light}, ""emitters"": [] }}");
            library.Errors.Should().BeEmpty();

            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 }) { Indoors = (x, y, z) => indoors };
            system.Play("lamp", new Vector3(10, 10, 0));
            system.Update(DT);

            return system;
        }

        private static LightPoint[] Lights(ParticleSystem system)
        {
            system.BuildLights(1f);

            return system.LightPoints.ToArray();
        }

        [Fact]
        public void OutdoorsALightCastsOnePool()
        {
            Lights(Create(@"{ ""radius"": 3, ""intensity"": 1 }", indoors: false)).Should().ContainSingle();
        }

        [Fact]
        public void IndoorsItAlsoFillsTheRoomAtTwiceItsRadius()
        {
            LightPoint[] lights = Lights(Create(@"{ ""radius"": 3, ""intensity"": 1 }", indoors: true));

            lights.Should().HaveCount(2);
            lights[1].RadiusPixels.Should().BeApproximately(lights[0].RadiusPixels * 2f, 0.01f);
            lights[1].Intensity.Should().BeApproximately(lights[0].Intensity * 0.35f, 0.01f);
        }

        [Fact]
        public void ALightCanSetItsOwnInteriorPool()
        {
            LightPoint[] lights = Lights(Create(@"{ ""radius"": 3, ""intensity"": 1, ""interior"": { ""radius"": 8, ""intensity"": 0.5 } }", indoors: true));

            lights.Should().HaveCount(2);
            lights[1].RadiusPixels.Should().BeApproximately(lights[0].RadiusPixels * 8f / 3f, 0.01f);
            lights[1].Intensity.Should().BeApproximately(lights[0].Intensity * 0.5f, 0.01f);
        }

        [Fact]
        public void AFlameHighUpIsIndoorsByTheFloorUnderIt()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 1024, MaxLights = 16 } };
            library.Add("lamp", @"{ ""duration"": -1, ""light"": { ""radius"": 3 }, ""emitters"": [] }");

            // A ceiling 20 above the floor: only from low down is there room under it.
            var system = new ParticleSystem(library, new FlatParticleTerrain { Z = 0 }) { Indoors = (x, y, z) => z <= 10f };
            system.Play("lamp", new Vector3(10, 10, 16));
            system.Update(DT);

            LightPoint[] lights = Lights(system);
            lights.Should().HaveCount(2);
            lights[1].IsInterior.Should().BeTrue();
        }

        [Fact]
        public void AnInteriorRadiusOfZeroCastsNone()
        {
            Lights(Create(@"{ ""radius"": 3, ""interior"": { ""radius"": 0 } }", indoors: true)).Should().ContainSingle();
        }

        [Fact]
        public void TheConfigSetsTheDefaultPool()
        {
            var config = new ParticleConfig { MaxParticles = 1024, MaxLights = 16, InteriorScale = 3f, InteriorIntensity = 0.2f };
            LightPoint[] lights = Lights(Create(@"{ ""radius"": 2, ""intensity"": 1 }", indoors: true, config));

            lights[1].RadiusPixels.Should().BeApproximately(lights[0].RadiusPixels * 3f, 0.01f);
            lights[1].Intensity.Should().BeApproximately(lights[0].Intensity * 0.2f, 0.01f);

            config.InteriorScale = 0f;
            Lights(Create(@"{ ""radius"": 2 }", indoors: true, config)).Should().ContainSingle("scale 0 turns it off");
        }
    }
}
