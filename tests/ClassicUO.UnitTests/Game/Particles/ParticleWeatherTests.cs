// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game.Audio;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Particles;
using ClassicUO.UnitTests.Game.Biomes;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleWeatherTests
    {
        private const float DT = 1f / 60f;

        private static readonly Rectangle View = new Rectangle(0, 0, 1280, 720);

        private static (ParticleSystem system, ParticleTestLibrary library) Create()
        {
            var library = new ParticleTestLibrary { Config = new ParticleConfig { MaxParticles = 65536, MaxLights = 256 } };

            return (new ParticleSystem(library, new FlatParticleTerrain { Z = 0 }), library);
        }

        private const string RAIN = @"{ ""duration"": -1, ""emitters"": [{
            ""name"": ""drops"", ""rate"": 600, ""life"": [5],
            ""spawn"": { ""shape"": ""view"", ""z"": [40, 60] },
            ""velocity"": { ""up"": [-200] },
            ""collision"": { ""onGround"": ""die"", ""walls"": false },
            ""onHit"": { ""emitter"": ""ripple"" }
        }, {
            ""name"": ""ripple"", ""burst"": [1], ""life"": [0.3]
        }] }";

        [Fact]
        public void ViewEmittersSpawnAcrossTheViewAboveTheEffectHeight()
        {
            var (system, library) = Create();
            library.Add("rain", RAIN);
            system.SetView(View);

            system.Attach("rain", new Vector3(500, 500, 0));
            system.Update(0.1f);

            system.ParticleCount.Should().BeInRange(40, 80, "600 per second for 0.1 s");

            for (int i = 0; i < system.Pool.Count; i++)
            {
                float x = system.Pool.X[i], y = system.Pool.Y[i], z = system.Pool.Z[i];
                float groundX = (x - y) * 22f;
                float groundY = (x + y) * 22f;

                z.Should().BeInRange(20f, 60f, "spawned 40-60 above the effect, then fell for up to 0.1 s");
                groundX.Should().BeInRange(View.Left - 1, View.Right + 1, "it lands inside the view horizontally");
                groundY.Should().BeInRange(View.Top - 1, View.Bottom + 60 * 4 + 1, "or just below it, so it still falls through the view");
            }
        }

        [Fact]
        public void ViewRateScalesWithTheVisibleArea()
        {
            var (system, library) = Create();
            library.Add("rain", RAIN);
            system.SetView(new Rectangle(0, 0, 2560, 1440)); // four times the reference area

            system.Attach("rain", Vector3.Zero);
            system.Update(0.1f);

            system.ParticleCount.Should().BeInRange(200, 280, "600 per second per 1280x720, four times over, for 0.1 s");
        }

        [Fact]
        public void ViewEmittersWaitForAView()
        {
            var (system, library) = Create();
            library.Add("rain", RAIN);

            system.Attach("rain", Vector3.Zero);
            system.Update(0.1f);

            system.ParticleCount.Should().Be(0);
        }

        [Fact]
        public void GroundHitsSpawnTheSubEmitterWhereTheyLand()
        {
            var (system, library) = Create();
            EffectDefinition def = library.Add("rain", RAIN);
            EmitterDefinition drops = def.Emitters[0], ripple = def.Emitters[1];
            library.Errors.Should().BeEmpty();
            drops.OnHit.Should().BeSameAs(ripple);
            ripple.IsSubEmitter.Should().BeTrue();
            def.IsWeather.Should().BeTrue();

            system.SetView(View);
            ParticleHandle handle = system.Attach("rain", new Vector3(500, 500, 0));
            system.Update(DT);
            system.Stop(handle); // one frame of drops, then watch them land

            int ripples = 0;

            for (int frame = 0; frame < 30; frame++)
            {
                system.Update(DT);

                for (int i = 0; i < system.Pool.Count; i++)
                {
                    if (system.Pool.Slot[i] == ripple.Slot)
                    {
                        ripples++;
                        system.Pool.Z[i].Should().Be(0f, "ripples start on the ground");
                    }
                }
            }

            ripples.Should().BeGreaterThan(0);
        }

        [Fact]
        public void SubEmittersDoNotEmitOnTheirOwn()
        {
            var (system, library) = Create();
            EffectDefinition def = library.Add("rain", RAIN);
            system.SetView(View);

            system.Attach("rain", new Vector3(500, 500, 0));
            system.Update(DT); // drops are high up: nothing has landed yet

            for (int i = 0; i < system.Pool.Count; i++)
            {
                system.Pool.Slot[i].Should().Be(def.Emitters[0].Slot, "the ripple's burst only fires on hits");
            }
        }

        [Fact]
        public void CompilerReportsBadOnHitLinks()
        {
            var errors = new List<string>();
            ParticleCompiler.CompileEffect("bad", @"{ ""emitters"": [
                { ""name"": ""a"", ""rate"": 1, ""onHit"": { ""emitter"": ""nope"" } },
                { ""name"": ""b"", ""rate"": 1, ""onHit"": { ""emitter"": ""b"" } },
                { ""name"": ""c"", ""rate"": 1, ""onHit"": { ""emitter"": ""d"" } },
                { ""name"": ""d"", ""rate"": 1, ""collision"": {}, ""onHit"": { ""emitter"": ""a"" } }
            ] }", errors);

            errors.Should().Contain(e => e.Contains("no emitter named 'nope'"));
            errors.Should().Contain(e => e.Contains("cannot spawn itself"));
            errors.Should().Contain(e => e.Contains("'c' needs collision"));
            errors.Should().Contain(e => e.Contains("'d' is spawned on hits, so its own onHit is ignored"));
            errors.Should().Contain(e => e.Contains("'d' is spawned on hits but has no burst"));
        }

        [Fact]
        public void CompilerWarnsAboutUnknownSpawnShapes()
        {
            var errors = new List<string>();
            EffectDefinition def = ParticleCompiler.CompileEffect("x", @"{ ""emitters"": [{ ""rate"": 1, ""spawn"": { ""shape"": ""cube"" } }] }", errors);

            errors.Should().ContainSingle(e => e.Contains("spawn.shape: unknown 'cube'"));
            def.Emitters[0].Shape.Should().Be(SpawnShape.Point);
            def.IsWeather.Should().BeFalse();
        }

        [Theory]
        [InlineData((int)WeatherType.WT_RAIN, 10, ParticleWeather.RAIN_LIGHT)]
        [InlineData((int)WeatherType.WT_RAIN, 40, ParticleWeather.RAIN_HEAVY)]
        [InlineData((int)WeatherType.WT_STORM_APPROACH, 5, ParticleWeather.RAIN_HEAVY)]
        [InlineData((int)WeatherType.WT_SNOW, 39, ParticleWeather.SNOW_LIGHT)]
        [InlineData((int)WeatherType.WT_SNOW, 70, ParticleWeather.SNOW_HEAVY)]
        [InlineData((int)WeatherType.WT_STORM_BREWING, 70, null)]
        public void ServerWeatherPicksAnEffectByDensity(int type, byte count, string expected)
        {
            ParticleWeather.FromServer((WeatherType)type, count, 40).Should().Be(expected);
        }

        [Theory]
        [InlineData((int)WeatherType.WT_RAIN, 0, 0f)]       // density 0: no weather at all
        [InlineData((int)WeatherType.WT_RAIN, 10, 0.25f)]   // light rain, a quarter of its band
        [InlineData((int)WeatherType.WT_RAIN, 39, 0.975f)]  // light rain, nearly full
        [InlineData((int)WeatherType.WT_RAIN, 40, 40f / 70f)] // heavy rain takes over
        [InlineData((int)WeatherType.WT_SNOW, 70, 1f)]
        [InlineData((int)WeatherType.WT_STORM_APPROACH, 35, 0.5f)]
        [InlineData((int)WeatherType.WT_STORM_BREWING, 70, 0f)]
        public void ServerDensityScalesTheEffectWithinItsBand(int type, byte count, float expected)
        {
            ParticleWeather.ServerIntensity((WeatherType)type, count, 40).Should().BeApproximately(expected, 1e-4f);
        }

        [Fact]
        public void DensityZeroMeansNoWeather()
        {
            ParticleWeather.FromServer(WeatherType.WT_SNOW, 0, 40).Should().BeNull();
        }

        [Fact]
        public void ResolveReportsTheServerDensityAndFullIntensityForPreviews()
        {
            var (weather, _) = CreateWeather(ParticleWeather.RAIN_LIGHT, ParticleWeather.SNOW_LIGHT);

            weather.Resolve(WeatherPreview.Server, WeatherType.WT_RAIN, 20, 40, out _, out float intensity);
            intensity.Should().BeApproximately(0.5f, 1e-4f);

            weather.Resolve(WeatherPreview.SnowLight, WeatherType.WT_RAIN, 20, 40, out _, out intensity);
            intensity.Should().Be(1f, "previews show the effect as authored");
        }

        [Fact]
        public void IntensityScalesEmission()
        {
            var (system, library) = Create();
            library.Add("rain", RAIN);
            system.SetView(View);

            ParticleHandle handle = system.Attach("rain", new Vector3(500, 500, 0));
            system.SetIntensity(handle, 0.25f);
            system.Update(0.1f);

            system.ParticleCount.Should().BeInRange(10, 20, "a quarter of 600 per second for 0.1 s");

            system.SetIntensity(handle, 0f);
            int before = system.ParticleCount;
            system.Update(DT);
            system.ParticleCount.Should().BeLessThanOrEqualTo(before, "intensity 0 emits nothing");
        }

        [Fact]
        public void ShowAppliesTheIntensityToTheRunningEffect()
        {
            var (weather, system) = CreateWeather(ParticleWeather.RAIN_LIGHT);

            weather.Show(ParticleWeather.RAIN_LIGHT, Vector3.Zero, 0.1f);
            system.Update(0.1f);
            int sparse = system.ParticleCount;

            weather.Show(ParticleWeather.RAIN_LIGHT, Vector3.Zero, 1f);
            system.Update(0.1f);

            (system.ParticleCount - sparse).Should().BeGreaterThan(sparse * 3, "the same effect thickens when the density rises");
        }

        private static (ParticleWeather weather, ParticleSystem system) CreateWeather(params string[] effects)
        {
            var (system, library) = Create();

            foreach (string id in effects)
            {
                library.Add(id, RAIN);
            }

            system.SetView(View);

            return (new ParticleWeather(system), system);
        }

        [Fact]
        public void ServerWeatherHidesTheLegacyWeatherOnlyWhenItsEffectExists()
        {
            var (weather, _) = CreateWeather(ParticleWeather.RAIN_LIGHT);

            weather.Resolve(WeatherPreview.Server, WeatherType.WT_RAIN, 10, 40, out bool hide, out _).Should().Be(ParticleWeather.RAIN_LIGHT);
            hide.Should().BeTrue();

            weather.Resolve(WeatherPreview.Server, WeatherType.WT_SNOW, 10, 40, out hide, out _).Should().BeNull();
            hide.Should().BeFalse("there is no snow effect, so the legacy flakes still show");

            weather.Resolve(WeatherPreview.Server, null, 0, 40, out hide, out _).Should().BeNull();
            hide.Should().BeFalse();
        }

        [Fact]
        public void PreviewsReplaceTheServerWeather()
        {
            var (weather, _) = CreateWeather(ParticleWeather.SNOW_HEAVY);

            weather.Resolve(WeatherPreview.SnowHeavy, WeatherType.WT_RAIN, 10, 40, out bool hide, out _).Should().Be(ParticleWeather.SNOW_HEAVY);
            hide.Should().BeTrue();

            weather.Resolve(WeatherPreview.None, WeatherType.WT_RAIN, 10, 40, out hide, out _).Should().BeNull();
            hide.Should().BeTrue("no weather means no legacy weather either");

            weather.Resolve(WeatherPreview.RainLight, WeatherType.WT_RAIN, 10, 40, out hide, out _).Should().BeNull("that effect is missing");
            hide.Should().BeTrue("a preview never falls back to the server's weather");
        }

        [Fact]
        public void ClassicWeatherIsTheServersWithoutParticlesOrDimming()
        {
            var (weather, _) = CreateWeather(ParticleWeather.RAIN_HEAVY);

            weather.Resolve(WeatherPreview.Classic, WeatherType.WT_RAIN, 70, 40, out bool hide, out _).Should().BeNull();
            hide.Should().BeFalse("the old lines are drawn");
            weather.Cover(WeatherPreview.Classic, WeatherType.WT_RAIN, 70, 40, out _).Should().Be(WeatherCover.None);
            RainAmbience.RainAmount(WeatherPreview.Classic, WeatherType.WT_RAIN, 70, 40).Should().Be(1f, "it still sounds");
        }

        [Fact]
        public void TheOptionsPickTheWeather()
        {
            var profile = new Profile();
            ParticleWeather.Choice(profile).Should().Be(WeatherPreview.Biomes, "the default, also for profiles that had the server's as theirs");

            profile.WeatherPreview = 6;
            ParticleWeather.Choice(profile).Should().Be(WeatherPreview.Server);

            profile.WeatherPreview = 5;
            ParticleWeather.Choice(profile).Should().Be(WeatherPreview.SnowHeavy);

            profile.WeatherSystem = 1;
            ParticleWeather.Choice(profile).Should().Be(WeatherPreview.Classic, "a fixed weather is the RixUO system's");

            ParticleWeather.Choice(new Profile { WeatherPreview = 99 }).Should().Be(WeatherPreview.Server, "never the classic one by a bad number");
        }

        [Fact]
        public void BiomeWeatherShowsAndSoundsLikeTheServers()
        {
            var (weather, _) = CreateWeather(ParticleWeather.RAIN_HEAVY);

            weather.Resolve(WeatherPreview.Biomes, WeatherType.WT_STORM_APPROACH, 70, 40, out bool hide, out float intensity).Should().Be(ParticleWeather.RAIN_HEAVY);
            hide.Should().BeTrue();
            intensity.Should().Be(1f);
            weather.Cover(WeatherPreview.Biomes, WeatherType.WT_RAIN, 70, 40, out _).Should().Be(WeatherCover.Heavy);
            RainAmbience.RainAmount(WeatherPreview.Biomes, WeatherType.WT_RAIN, 70, 40).Should().Be(1f);

            weather.Resolve(WeatherPreview.Biomes, WeatherType.WT_SNOW, 10, 40, out hide, out _).Should().BeNull("that effect is missing");
            hide.Should().BeFalse("so the old flakes stand in");
        }

        [Fact]
        public void TheEditorEffectWinsUntilCleared()
        {
            var (weather, _) = CreateWeather("my_fog", ParticleWeather.RAIN_LIGHT);
            weather.EditorEffect = "my_fog";

            weather.Resolve(WeatherPreview.None, WeatherType.WT_RAIN, 10, 40, out bool hide, out _).Should().Be("my_fog");
            hide.Should().BeTrue();

            weather.EditorEffect = null;
            weather.Resolve(WeatherPreview.Server, WeatherType.WT_RAIN, 10, 40, out _, out _).Should().Be(ParticleWeather.RAIN_LIGHT);
        }

        [Fact]
        public void ShowSwitchesEffectsAndLetsTheOldOneFinish()
        {
            var (weather, system) = CreateWeather(ParticleWeather.RAIN_LIGHT, ParticleWeather.RAIN_HEAVY);

            weather.Show(ParticleWeather.RAIN_LIGHT, Vector3.Zero);
            system.Update(DT);
            system.EffectCount.Should().Be(1);

            weather.Show(ParticleWeather.RAIN_HEAVY, Vector3.Zero);
            weather.Playing.Should().Be(ParticleWeather.RAIN_HEAVY);
            system.Update(DT);
            system.EffectCount.Should().Be(1, "the light rain was stopped and released; its drops keep falling");
            system.ParticleCount.Should().BeGreaterThan(0);

            weather.Show(null, Vector3.Zero);
            weather.Playing.Should().BeNull();
            system.Update(DT);
            system.EffectCount.Should().Be(0);
        }

        [Fact]
        public void ShippedWeatherEffectsLoadCleanly()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            result.Errors.Should().BeEmpty();

            foreach (string id in new[] { ParticleWeather.RAIN_LIGHT, ParticleWeather.RAIN_HEAVY, ParticleWeather.SNOW_LIGHT, ParticleWeather.SNOW_HEAVY })
            {
                EffectDefinition effect = result.Effects.SingleOrDefault(e => e.Id == id);
                effect.Should().NotBeNull(id);
                effect.IsWeather.Should().BeTrue();
            }

            result.Images["streak6"].Height.Should().Be(6);
            result.Images["streak10"].Height.Should().Be(10);
            result.Images["ripple"].Width.Should().Be(21, "three 7-pixel frames");
            result.Images["ripple"].Height.Should().Be(3);
        }

        [Fact]
        public void EachBiomesWeatherFallsWhereItIs()
        {
            var (system, library) = Create();
            library.Add(ParticleWeather.RAIN_HEAVY, RAIN);
            library.Add(ParticleWeather.SNOW_HEAVY, RAIN);

            // Tile (0, 0) of the screen is at the border: the squares left of x 640 snow, the others rain.
            var map = BiomeWeatherTests.Painted(string.Concat(new string('S', 10), new string('R', 10)));
            var blend = new WeatherBlend();
            WeatherNow Looks(BiomeWeatherKind? kind) => kind switch
            {
                BiomeWeatherKind.SnowHeavy => new WeatherNow(WeatherCover.Heavy, true, 0f, ParticleWeather.SNOW_HEAVY, 1f),
                BiomeWeatherKind.RainHeavy => new WeatherNow(WeatherCover.Heavy, false, 1f, ParticleWeather.RAIN_HEAVY, 1f),
                _ => default
            };
            var weather = new ParticleWeather(system);
            system.SetView(new Rectangle((640 - 30) * 22 - 1100, (640 + 30) * 22 - 700, 2200, 1400));

            for (int i = 0; i < 30; i++)
            {
                blend.SetBiomes(map, 640, 30, BiomeWeatherTests.Start.AddHours(1), Looks);
                weather.ShowAround(blend, new Vector3(640, 30, 0));
                system.Update(DT);
            }

            weather.Playing.Should().NotBeNull();
            system.EffectCount.Should().Be(2);
            var at = new List<(float x, bool snow)>();

            for (int i = 0; i < system.Pool.Count; i++)
            {
                at.Add((system.Pool.X[i], System.Array.IndexOf(library.GetEffect(ParticleWeather.SNOW_HEAVY).Emitters, library.Slots[system.Pool.Slot[i]]) >= 0));
            }

            at.Where(p => p.x < 622f).Should().NotBeEmpty().And.OnlyContain(p => p.snow, "that is deep in the snow");
            at.Where(p => p.x > 657f).Should().NotBeEmpty().And.OnlyContain(p => !p.snow, "and that in the rain");
            at.Where(p => p.x > 636f && p.x < 644f).Select(p => p.snow).Distinct().Should().HaveCount(2, "both fall along the border");
            float snowy = at.Count(p => p.x > 625f && p.x < 632f && p.snow) / (float)at.Count(p => p.x > 625f && p.x < 632f);
            snowy.Should().BeInRange(0.55f, 0.95f, "more snow than rain on the snow's side");

            // As many together as one alone.
            var (alone, other) = Create();
            other.Add(ParticleWeather.RAIN_HEAVY, RAIN);
            alone.SetView(new Rectangle(0, 0, 2200, 1400));
            var single = new ParticleWeather(alone);

            for (int i = 0; i < 30; i++)
            {
                single.Show(ParticleWeather.RAIN_HEAVY, Vector3.Zero);
                alone.Update(DT);
            }

            system.ParticleCount.Should().BeInRange((int)(alone.ParticleCount * 0.8f), (int)(alone.ParticleCount * 1.2f));

            // Out of the biomes there is but one.
            blend.SetEverywhere(new WeatherNow(WeatherCover.Heavy, false, 1f, ParticleWeather.RAIN_HEAVY, 1f));
            weather.ShowAround(blend, Vector3.Zero);
            weather.Playing.Should().Be(ParticleWeather.RAIN_HEAVY);
            blend.SetEverywhere(default);
            weather.ShowAround(blend, Vector3.Zero);
            weather.Playing.Should().BeNull();
        }
    }
}
