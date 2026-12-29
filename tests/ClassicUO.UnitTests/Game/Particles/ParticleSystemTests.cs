// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Particles;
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

        [Fact]
        public void FallingParticlesBounceThenRestOnTheGround()
        {
            var (system, library, floor) = Create();
            floor.Z = 5;
            library.Add("drop", @"{ ""emitters"": [{
                ""burst"": [20], ""life"": [10],
                ""velocity"": { ""up"": [0] },
                ""gravity"": 100,
                ""collision"": { ""bounce"": 0.5, ""friction"": 0.5, ""restSpeed"": 5 }
            }] }");

            system.Play("drop", new Vector3(0, 0, 30));
            float lowest = float.MaxValue;

            for (int frame = 0; frame < 300; frame++)
            {
                system.Update(DT);

                for (int i = 0; i < system.Pool.Count; i++)
                {
                    lowest = MathF.Min(lowest, system.Pool.Z[i]);
                }
            }

            lowest.Should().BeGreaterThanOrEqualTo(5f, "particles never sink through the ground");

            for (int i = 0; i < system.Pool.Count; i++)
            {
                system.Pool.Z[i].Should().Be(5f);
                (system.Pool.Flags[i] & ParticlePool.FLAG_RESTING).Should().NotBe(0);
            }
        }

        [Fact]
        public void DieOnGroundRemovesParticlesOnContact()
        {
            var (system, library, _) = Create();
            library.Add("rain", @"{ ""emitters"": [{
                ""burst"": [10], ""life"": [10], ""gravity"": 200,
                ""collision"": { ""onGround"": ""die"" }
            }] }");

            system.Play("rain", new Vector3(0, 0, 20));
            Run(system, 1f);

            system.ParticleCount.Should().Be(0);
        }

        [Fact]
        public void RatePerTileLeavesAnEvenTrail()
        {
            var (system, library, _) = Create();
            library.Add("trail", @"{ ""emitters"": [{ ""ratePerTile"": 10, ""life"": [5] }] }");

            ParticleHandle handle = system.Attach("trail", new Vector3(0, 0, 10));

            for (int frame = 1; frame <= 60; frame++)
            {
                system.Move(handle, new Vector3(frame * 0.1f, 0, 10));
                system.Update(DT);
            }

            system.ParticleCount.Should().BeInRange(59, 60, "6 tiles at 10 particles per tile");
        }

        [Fact]
        public void StoppedAttachedEffectFadesItsLightThenIsReleased()
        {
            var (system, library, _) = Create();
            library.Add("torch", @"{
                ""light"": { ""radius"": 2, ""intensity"": 1, ""fadeOut"": 0.2 },
                ""emitters"": [{ ""rate"": 30, ""life"": [0.1] }]
            }");

            ParticleHandle handle = system.Attach("torch", new Vector3(5, 5, 0));
            Run(system, 1f);

            system.EffectCount.Should().Be(1, "attached effects run until stopped");
            system.BuildLights(1f).Length.Should().BeGreaterThan(0);

            system.Stop(handle);
            Run(system, 0.1f);
            system.EffectCount.Should().Be(1, "the light is still fading out");

            Run(system, 0.3f);
            system.EffectCount.Should().Be(0);
            handle.IsValid.Should().BeFalse("a released instance invalidates old handles");
            system.BuildLights(1f).Length.Should().Be(0);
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
        public void FullPoolDropsSpawnsInsteadOfGrowing()
        {
            var (system, library, _) = Create();
            library.Config = new ParticleConfig { MaxParticles = 256, MaxLights = 16 };
            library.Add("lots", @"{ ""emitters"": [{ ""burst"": [1000], ""life"": [1] }] }");

            system.Play("lots", Vector3.Zero);
            system.Update(DT);

            system.ParticleCount.Should().Be(256);
            system.Dropped.Should().Be(1000 - 256);
        }

        [Fact]
        public void HotReloadChangesLiveParticlesThroughTheirSlot()
        {
            var (system, library, _) = Create();
            library.Add("glow", @"{ ""emitters"": [{ ""name"": ""a"", ""burst"": [5], ""life"": [10],
                ""color"": [{ ""t"": 0, ""c"": ""#ff0000"" }] }] }");

            system.Play("glow", Vector3.Zero);
            system.Update(DT);
            system.BuildInstances(out var before, out _);
            before[0].Color.Should().Be(new Color(255, 0, 0, 255));

            library.Add("glow", @"{ ""emitters"": [{ ""name"": ""a"", ""burst"": [5], ""life"": [10],
                ""color"": [{ ""t"": 0, ""c"": ""#0000ff"" }] }] }");
            system.Update(DT);
            system.BuildInstances(out var after, out _);

            system.ParticleCount.Should().Be(5, "reloading does not kill live particles");
            after[0].Color.Should().Be(new Color(0, 0, 255, 255));
        }

        [Fact]
        public void InstancesAreSplitByBlendModeAndUseWorldDepth()
        {
            var (system, library, _) = Create();
            library.Add("mixed", @"{ ""emitters"": [
                { ""name"": ""fire"", ""burst"": [3], ""life"": [5], ""blend"": ""additive"", ""fade"": ""dither"" },
                { ""name"": ""smoke"", ""burst"": [2], ""life"": [5], ""blend"": ""alpha"" }
            ] }");

            system.Play("mixed", new Vector3(10, 20, 4));
            system.Update(DT);
            system.BuildInstances(out var additive, out var alpha);

            additive.Length.Should().Be(3);
            alpha.Length.Should().Be(2);
            ((float)additive[0].SizeFlags.ToVector4().Z).Should().Be(ParticleInstance.FLAG_DITHER);
            additive[0].PosRot.X.Should().BeApproximately((10 - 20) * 22f, 0.01f);
            additive[0].PosRot.Y.Should().BeApproximately((10 + 20) * 22f - 4 * 4f, 0.01f);
            additive[0].PosRot.Z.Should().BeApproximately(30 + (127 + 4) * 0.01f + 1f, 0.001f);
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

        [Fact]
        public void ScreenToWorldInvertsTheIsometricProjection()
        {
            Vector3 w = ParticleSystem.ScreenToWorld((3.25f - 7.5f) * 22f, (3.25f + 7.5f) * 22f - 12 * 4f, 12);

            w.X.Should().BeApproximately(3.25f, 0.0001f);
            w.Y.Should().BeApproximately(7.5f, 0.0001f);
            w.Z.Should().Be(12);
        }

        [Fact]
        public void DisabledConfigClearsEverything()
        {
            var (system, library, _) = Create();
            library.Add("puff", @"{ ""emitters"": [{ ""burst"": [10], ""life"": [5] }] }");
            system.Play("puff", Vector3.Zero);
            system.Update(DT);

            library.Config = new ParticleConfig { Enabled = false };
            system.Update(DT);

            system.ParticleCount.Should().Be(0);
            system.EffectCount.Should().Be(0);
            system.Play("puff", Vector3.Zero).IsValid.Should().BeFalse();
        }
    }
}
