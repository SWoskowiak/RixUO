// SPDX-License-Identifier: BSD-2-Clause

using System.Diagnostics;
using System.IO;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleLibraryTests
    {
        private readonly ITestOutputHelper _output;

        public ParticleLibraryTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void LoadsTheShippedFolderIncludingPngTextures()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            result.Errors.Should().BeEmpty();
            result.Retry.Should().BeFalse();
            result.Effects.Should().HaveCountGreaterThanOrEqualTo(2);
            result.Bindings.Should().NotBeEmpty();

            result.Images.Should().ContainKey("ember3");
            result.Images["ember3"].Width.Should().Be(3);
            result.Images.Should().ContainKey("flame5");
            result.Images["flame5"].Width.Should().Be(20, "four 5-pixel frames");
            result.Images.Should().ContainKey("light", "built-ins are always present");
        }

        [Fact]
        public void ShippedLightningBindingMatchesTheBoltEffect()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            // LightningEffect always uses gump 0x4E20 (its frames follow), whatever the packet's graphic.
            BindingDefinition lightning = result.Bindings.Find(b => b.Name == "lightning");
            lightning.Should().NotBeNull();
            lightning.Graphic.Should().Be(0x4E20);
            lightning.Type.Should().Be(BindingEffectType.Lightning);
            lightning.Attach.Should().Be("spell_lightning_strike");
            result.Effects.Should().Contain(e => e.Id == "spell_lightning_strike");
        }

        [Fact]
        public void MissingFolderStillProvidesBuiltins()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(Path.Combine(Path.GetTempPath(), "rixuo-no-such-particles-dir"));

            result.Images.Should().ContainKeys("px1", "px2", "light");
            result.Effects.Should().BeEmpty();
            result.Errors.Should().ContainSingle().Which.Should().Contain("directory not found");
        }

        [Fact]
        public void FiftyThousandParticlesSimulateWithinAFrameBudget()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 65536, MaxLights = 2048 } };
            library.Add("load", @"{ ""emitters"": [{
                ""burst"": [50000], ""life"": [100],
                ""velocity"": { ""speed"": [0, 2], ""up"": [10, 40] },
                ""gravity"": 60, ""drag"": 0.3, ""turbulence"": 0.5,
                ""collision"": { ""bounce"": 0.5, ""restSpeed"": 0.1 },
                ""color"": [{ ""t"": 0, ""c"": ""#ffffff"" }, { ""t"": 1, ""c"": ""#ff000000"" }],
                ""light"": { ""chance"": 0.02 }
            }] }");

            var system = new ParticleSystem(library, new FlatParticleTerrain());
            system.Play("load", new Vector3(100, 100, 20));
            system.Update(1f / 60f);
            system.ParticleCount.Should().Be(50000);

            const int frames = 120;
            var sim = new Stopwatch();
            var build = new Stopwatch();

            for (int i = 0; i < frames; i++)
            {
                sim.Start();
                system.Update(1f / 60f);
                sim.Stop();

                build.Start();
                system.BuildInstances(out _, out _);
                system.BuildLights(1f);
                build.Stop();
            }

            double simMs = sim.Elapsed.TotalMilliseconds / frames;
            double buildMs = build.Elapsed.TotalMilliseconds / frames;
            _output.WriteLine($"50k particles: simulate {simMs:F2} ms, build instances+lights {buildMs:F2} ms per frame");

            // About 7 ms on a desktop and over 30 on a busy GitHub machine. This only catches order-of-magnitude regressions.
            (simMs + buildMs).Should().BeLessThan(100);
        }
    }
}
