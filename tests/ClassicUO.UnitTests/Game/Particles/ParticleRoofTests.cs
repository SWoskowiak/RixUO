// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleRoofTests
    {
        private const float DT = 1f / 60f;

        /// <summary>Flat floor at 0 with a roof at <see cref="RoofZ"/> over every tile; the scene may hide the roof.</summary>
        private sealed class RoofTerrain : IParticleTerrain
        {
            public const float RoofZ = 30f;
            public bool RoofHidden;

            public float GetGroundZ(int x, int y, float maxZ) => GetGroundZ(x, y, maxZ, out _);

            public float GetGroundZ(int x, int y, float maxZ, out bool hidden)
            {
                if (maxZ >= RoofZ)
                {
                    hidden = RoofHidden;

                    return RoofZ;
                }

                hidden = false;

                return 0f;
            }

            public bool IsBlocked(int x, int y, float z) => false;
        }

        private static (ParticleSystem system, ParticleTestLibrary library, RoofTerrain terrain) Create()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 65536, MaxLights = 64 } };
            var terrain = new RoofTerrain();
            var system = new ParticleSystem(library, terrain);
            system.SetView(new Rectangle(0, 0, 1280, 720));

            return (system, library, terrain);
        }

        private const string RAIN = @"{ ""duration"": -1, ""emitters"": [{
            ""name"": ""drops"", ""rate"": 600, ""life"": [5],
            ""spawn"": { ""shape"": ""view"", ""z"": [40, 60] },
            ""velocity"": { ""up"": [-200] },
            ""collision"": { ""onGround"": ""die"", ""walls"": false },
            ""onHit"": { ""emitter"": ""ripple"" }
        }, { ""name"": ""ripple"", ""burst"": [1], ""life"": [1] }] }";

        [Fact]
        public void RainLandsOnAVisibleRoof()
        {
            var (system, library, _) = Create();
            EffectDefinition def = library.Add("rain", RAIN);

            system.Attach("rain", new Vector3(500, 500, 0));

            for (int frame = 0; frame < 30; frame++)
            {
                system.Update(DT);
            }

            bool rippleOnRoof = false;

            for (int i = 0; i < system.Pool.Count; i++)
            {
                if (system.Pool.Slot[i] == def.Emitters[1].Slot)
                {
                    system.Pool.Z[i].Should().Be(RoofTerrain.RoofZ);
                    rippleOnRoof = true;
                }
            }

            rippleOnRoof.Should().BeTrue();
        }

        [Fact]
        public void NothingFallsThroughOrHangsOverAHiddenRoof()
        {
            var (system, library, terrain) = Create();
            library.Add("rain", RAIN);
            terrain.RoofHidden = true; // the player is indoors

            system.Attach("rain", new Vector3(500, 500, 0));

            for (int frame = 0; frame < 30; frame++)
            {
                system.Update(DT);
                system.ParticleCount.Should().Be(0, "drops above a hidden roof are removed before they are drawn, and never splash");
            }
        }

        [Fact]
        public void ParticlesRestingOnARoofGoWhenTheRoofIsHidden()
        {
            var (system, library, terrain) = Create();
            library.Add("snow", @"{ ""emitters"": [{
                ""burst"": [50], ""life"": [30],
                ""velocity"": { ""up"": [-40] },
                ""collision"": { ""onGround"": ""stick"", ""walls"": false }
            }] }");

            system.Play("snow", new Vector3(500, 500, 40));

            for (int frame = 0; frame < 60; frame++)
            {
                system.Update(DT);
            }

            system.ParticleCount.Should().Be(50);
            (system.Pool.Flags[0] & ParticlePool.FLAG_RESTING).Should().NotBe(0, "the flakes settled on the roof");

            terrain.RoofHidden = true; // the player walks inside
            system.Update(DT);

            system.ParticleCount.Should().Be(0);
        }
    }
}
