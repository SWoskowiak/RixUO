// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleSystemTests
    {
        private const float DT = 1f / 60f;

        private static (ParticleSystem system, ParticleTestLibrary library, FlatParticleTerrain floor) Create()
        {
            var library = new ParticleTestLibrary();
            var floor = new FlatParticleTerrain { Z = 0 };

            return (new ParticleSystem(library, floor), library, floor);
        }

        private static void Run(ParticleSystem system, float seconds)
        {
            for (float t = 0; t < seconds; t += DT)
            {
                system.Update(DT);
            }
        }

        [Fact]
        public void BurstSpawnsOnceAndParticlesDieAtEndOfLife()
        {
            var (system, library, _) = Create();
            library.Add("puff", @"{ ""emitters"": [{ ""burst"": [50], ""life"": [0.5] }] }");

            system.Play("puff", new Vector3(10, 10, 0));
            system.Update(DT);
            system.ParticleCount.Should().Be(50);

            Run(system, 0.3f);
            system.ParticleCount.Should().Be(50, "no particle has reached its life yet and bursts do not repeat");

            Run(system, 0.3f);
            system.ParticleCount.Should().Be(0);
            system.EffectCount.Should().Be(0, "a finished effect returns to the pool");
        }

        // Ground at 0, with water on the tiles west of x 0 and a dock over some of it.
        private sealed class Shore : IParticleTerrain
        {
            public float GetGroundZ(int x, int y, float maxZ) => x < 0 && y >= 5 ? 10f : x < 0 ? -15f : 0f;
            public float GetWaterZ(int x, int y) => x < 0 ? -5f : ParticleTerrainConstants.NO_GROUND;
            public bool IsBlocked(int x, int y, float z) => false;
        }

        [Theory]
        [InlineData(10, 0, 5, "on land")]
        [InlineData(-10, 0, 0, "on water")]
        [InlineData(-10, 10, 5, "on a dock over it")]
        [InlineData(0, 0, 0, "where the waves wash over the shore", -0.3f)]
        public void SnowLiesOnAllButWater(int x, int y, int left, string where, float more = 0f)
        {
            var library = new ParticleTestLibrary();
            var system = new ParticleSystem(library, new Shore());
            library.Add("flakes", @"{ ""emitters"": [{ ""burst"": [5], ""life"": [60], ""velocity"": { ""up"": [-10] }, ""collision"": { ""onGround"": ""stick"", ""walls"": false } }] }");

            system.Play("flakes", new Vector3(x + more, y, 20));
            Run(system, 5f);
            system.ParticleCount.Should().Be(left, where);
        }

        [Fact]
        public void HandlesAreSafeAfterTheInstanceIsReused()
        {
            var (system, library, _) = Create();
            library.Add("blip", @"{ ""duration"": 0.05, ""emitters"": [{ ""burst"": [1], ""life"": [0.05] }] }");

            ParticleHandle first = system.Play("blip", Vector3.Zero);
            Run(system, 0.2f);
            ParticleHandle second = system.Play("blip", Vector3.Zero);

            first.IsValid.Should().BeFalse();
            second.IsValid.Should().BeTrue();

            system.Stop(first); // must not touch the reused instance
            second.Instance.Stopped.Should().BeFalse();
        }

        [Fact]
        public void WhoeverWalksByStirsTheLeavesThatLieThere()
        {
            var (system, library, _) = Create();
            library.Add("leaf", @"{ ""emitters"": [{
                ""burst"": [1], ""life"": [6000], ""gravity"": 14, ""drag"": 1.6, ""flutter"": 0.35,
                ""collision"": { ""onGround"": ""stick"", ""stirs"": 1 } }] }");
            system.Update(DT);
            system.Spawn("leaf", new Vector3(10f, 10.2f, 0f), Color.Orange, lying: true);
            system.Spawn("leaf", new Vector3(14f, 10f, 0f), Color.Orange, lying: true);
            ParticlePool pool = system.Pool;
            Run(system, 1f);
            (pool.X[0], pool.Y[0]).Should().Be((10f, 10.2f));

            // Past the first, going east.
            system.SetWalkers(new List<Walker> { new Walker(new Vector2(10f, 10f), 0f, new Vector2(2.5f, 0f)) });
            system.Update(DT);
            system.SetWalkers(new List<Walker>());
            (pool.Flags[0] & ParticlePool.FLAG_RESTING).Should().Be(0);
            float top = 0f;

            for (float t = 0f; t < 5f; t += DT)
            {
                system.Update(DT);
                top = Math.Max(top, pool.Z[0]);
            }

            system.ParticleCount.Should().Be(2);
            top.Should().BeInRange(0.3f, 5f, "it pops up a little");
            Vector2.Distance(new Vector2(pool.X[0], pool.Y[0]), new Vector2(10f, 10.2f)).Should().BeLessThan(0.45f, "it comes down about where it lay");
            pool.Z[0].Should().Be(0f);
            (pool.Flags[0] & ParticlePool.FLAG_RESTING).Should().NotBe(0, "it lies down again");
            (pool.X[1], pool.Y[1]).Should().Be((14f, 10f));
        }

        [Fact]
        public void SteadyStateFramesDoNotAllocate()
        {
            var (system, library, _) = Create();
            library.Add("stream", @"{
                ""light"": { ""radius"": 2, ""flicker"": 0.3 },
                ""emitters"": [{
                    ""rate"": 600, ""ratePerTile"": 20, ""life"": [0.5, 1],
                    ""velocity"": { ""speed"": [0, 2], ""up"": [10, 30] },
                    ""gravity"": 60, ""turbulence"": 1, ""drag"": 0.5,
                    ""collision"": { ""bounce"": 0.4 },
                    ""light"": { ""chance"": 0.1 }
                }]
            }");

            ParticleHandle handle = system.Attach("stream", Vector3.Zero);

            void Frame(int n)
            {
                system.Move(handle, new Vector3(n * 0.01f, 0, 8));
                system.Update(DT);
                system.BuildInstances(out _, out _);
                system.BuildLights(1f);
            }

            for (int n = 0; n < 120; n++)
            {
                Frame(n);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int n = 120; n < 240; n++)
            {
                Frame(n);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            system.ParticleCount.Should().BeGreaterThan(200);
            allocated.Should().Be(0);
        }
    }
}
