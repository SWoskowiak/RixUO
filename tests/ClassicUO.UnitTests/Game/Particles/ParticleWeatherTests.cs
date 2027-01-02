// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using System.Collections.Generic;
using System.Linq;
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
