// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Game;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Biomes
{
    public class BiomeWeatherTests
    {
        internal static readonly DateTime Start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        private static BiomeRules Rules() => new BiomeRules { Id = "test", Key = "T", MinClear = 25, WeatherChance = 3.2, MinWeather = 20, ClearChance = 9 };

        private static AreaWeather Area(uint seed, double rollMinutes = 1) => new AreaWeather(Rules(), new double[] { 20, 8, 7, 0, 0 }, seed, rollMinutes);

        private static BiomeFile File(params string[] rows) => new BiomeFile
        {
            Seed = 1997,
            Start = "2026-12-01T00:00:00Z",
            Map = new BiomeMapFile { Cell = 64, Width = rows[0].Length, Height = rows.Length, Rows = rows.ToList() },
            Biomes = new List<BiomeRules>
            {
                new BiomeRules { Id = "always", Key = "A", MinClear = 0, WeatherChance = 100, MinWeather = 1, ClearChance = 0, Weather = new Dictionary<string, double> { ["snowHeavy"] = 1 } },
                new BiomeRules { Id = "never", Key = "N", MinClear = 10, WeatherChance = 0, MinWeather = 10, ClearChance = 10, Weather = new Dictionary<string, double> { ["storm"] = 1 } }
            }
        };

        /// <summary>A map where each letter always has one weather: S and L heavy and light snow, R heavy rain, N none.</summary>
        internal static BiomeMap Painted(params string[] rows)
        {
            BiomeRules Always(string key, string weather) => new BiomeRules { Id = key, Key = key, MinClear = 0, WeatherChance = weather == null ? 0 : 100, MinWeather = 1, ClearChance = 0, Weather = new Dictionary<string, double> { [weather ?? "storm"] = 1 } };
            BiomeFile file = File(rows);
            file.Biomes = new List<BiomeRules> { Always("S", "snowHeavy"), Always("L", "snowLight"), Always("R", "rainHeavy"), Always("N", null) };

            return new BiomeMap(file);
        }

        // The same numbers as tools/biome-editor/tests/weather.test.ts. If either side changes, the
        // editor and the game, or two players, no longer show the same weather.
        [Fact]
        public void RollsGiveTheEditorsResults()
        {
            AreaWeather.HashText("").Should().Be(2166136261);
            AreaWeather.HashText("a").Should().Be(0xe40c292c);
            uint area = AreaWeather.Seed(1997, "test", 3, 4);
            area.Should().Be(2318582508);
            new[] { AreaWeather.Roll(area, 0, 0), AreaWeather.Roll(area, 1, 0), AreaWeather.Roll(area, 1, 2), AreaWeather.Roll(area, 1000000, 1) }
                .Should().Equal(276219678, 1890960674, 788519874, 2525024374);

            AreaWeather weather = Area(area);
            var spells = new List<(BiomeWeatherKind?, long)>();

            for (long i = 0; i < 400;)
            {
                BiomeWeatherKind? kind = weather.At(i, out long from, out long to);
                from.Should().Be(i);
                spells.Add((kind, to));
                i = to;
            }

            spells.Should().Equal(
                (null, 29), (BiomeWeatherKind.RainLight, 61), (null, 89), (BiomeWeatherKind.RainHeavy, 122),
                (null, 185), (BiomeWeatherKind.RainLight, 226), (null, 252), (BiomeWeatherKind.RainHeavy, 276),
                (null, 318), (BiomeWeatherKind.RainLight, 347), (null, 373), (BiomeWeatherKind.RainLight, 403));
        }

        [Fact]
        public void TheWeatherDoesNotDependOnWhenItIsAskedFor()
        {
            AreaWeather steps = Area(7), jumps = Area(7);
            var seen = Enumerable.Range(0, 5000).Select(i => steps.At(i)).ToArray();

            foreach (int i in new[] { 4999, 12, 3000, 0, 2999, 4000 })
            {
                jumps.At(i).Should().Be(seen[i], $"of roll {i}, though the clock went back");
            }

            steps.At(-5).Should().BeNull("nothing happens before the start");
            seen.Distinct().Should().HaveCount(4, "clear and all three kinds come up");
        }

        [Fact]
        public void SquaresThatTouchAreOneArea()
        {
            var map = new BiomeMap(File("AA.A", "NANA", "NAA."));
            map.AreaCount.Should().Be(4, "two of A, since corners do not touch, and two of N");
            map.AreaAt(0, 0).Should().Be(map.AreaAt(2 * 64, 2 * 64 + 63));
            map.AreaAt(3 * 64, 0).Should().Be(map.AreaAt(3 * 64, 64)).And.NotBe(map.AreaAt(0, 0));
            map.AreaAt(0, 64).Should().NotBe(map.AreaAt(2 * 64, 64));

            foreach ((int x, int y) in new[] { (2 * 64, 0), (-1, 0), (0, -1), (4 * 64, 0), (0, 3 * 64) })
            {
                map.AreaAt(x, y).Should().Be(BiomeMap.NO_AREA, $"at {x},{y}");
                map.WeatherOf(map.AreaAt(x, y), Start).Should().BeNull();
            }
        }

        [Fact]
        public void TimeIsCountedFromTheStartInUtc()
        {
            BiomeFile file = File("A");
            file.RollMinutes = 5;
            var map = new BiomeMap(file);
            map.RollAt(Start).Should().Be(0);
            map.RollAt(Start.AddSeconds(299)).Should().Be(0);
            map.RollAt(Start.AddMinutes(5)).Should().Be(1);
            map.RollAt(Start.AddSeconds(-1)).Should().Be(-1);
            map.WeatherOf(0, Start.AddMinutes(4)).Should().BeNull("every area starts out clear");
            map.WeatherOf(0, Start.AddMinutes(5)).Should().Be(BiomeWeatherKind.SnowHeavy);
        }

        [Fact]
        public void BadFilesSayWhatIsWrong()
        {
            void Fails(string message, Action<BiomeFile> spoil)
            {
                BiomeFile file = File("AN");
                spoil(file);
                Action read = () => new BiomeMap(file);
                read.Should().Throw<InvalidDataException>().WithMessage($"*{message}*");
            }

            Fails("map", f => f.Map = null);
            Fails("start", f => f.Start = "soon");
            Fails("rollMinutes", f => f.RollMinutes = 0);
            Fails("rows", f => f.Map.Rows.Add("AN"));
            Fails("'Z'", f => f.Map.Rows[0] = "AZ");
            Fails("key", f => f.Biomes[0].Key = "N");
            Fails("at least 0.01", f => f.Biomes[0].WeatherChance = 0.001);
            Fails("hail", f => f.Biomes[0].Weather["hail"] = 1);
        }

        [Fact]
        public void TheGameReadsTheFileAndItsChanges()
        {
            string dir = Path.Combine(Path.GetTempPath(), "rixuo-biomes-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            try
            {
                string path = Path.Combine(dir, BiomeWeather.FILE_NAME);
                DateTime now = Start.AddHours(1);
                var written = DateTime.UtcNow.AddHours(-1);

                void Write(string text)
                {
                    System.IO.File.WriteAllText(path, text);
                    System.IO.File.SetLastWriteTimeUtc(path, written = written.AddSeconds(5));
                }

                string Json(string rows) => JsonSerializer.Serialize(File(rows), BiomeJsonContext.Default.BiomeFile);

                var weather = new BiomeWeather(dir);
                weather.Update(1f);
                weather.TryGet(0, 10, 10, now, out _).Should().BeFalse("there is no file yet");

                Write(Json("AN"));
                weather.Update(1f);
                weather.TryGet(0, 10, 10, now, out BiomeWeatherKind? kind).Should().BeTrue();
                kind.Should().Be(BiomeWeatherKind.SnowHeavy);
                weather.TryGet(1, 10, 10, now, out kind).Should().BeTrue("Trammel has the same map");
                weather.TryGet(2, 10, 10, now, out kind).Should().BeFalse("Ilshenar has none painted");
                kind.Should().BeNull();

                // Along the border at x 64 you stay in the weather you came from.
                BiomeWeatherKind? At(int x)
                {
                    weather.TryGet(0, x, 10, now, out BiomeWeatherKind? k).Should().BeTrue();

                    return k;
                }

                At(60).Should().Be(BiomeWeatherKind.SnowHeavy);
                At(67).Should().Be(BiomeWeatherKind.SnowHeavy, "only 4 tiles out");
                At(68).Should().BeNull();
                At(60).Should().BeNull("and the same going back");
                At(59).Should().Be(BiomeWeatherKind.SnowHeavy);

                Write("{ broken");
                weather.Update(1f);
                At(10).Should().Be(BiomeWeatherKind.SnowHeavy, "the last good file counts");

                Write(Json("NA"));
                weather.Update(1f);
                At(10).Should().BeNull("the change is read");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void EachKindLooksLikeItsEffect()
        {
            string Effect(BiomeWeatherKind kind)
            {
                (WeatherType type, byte count) = BiomeWeather.ToPacket(kind, 40);

                return ParticleWeather.FromServer(type, count, 40);
            }

            Effect(BiomeWeatherKind.RainLight).Should().Be(ParticleWeather.RAIN_LIGHT);
            Effect(BiomeWeatherKind.RainHeavy).Should().Be(ParticleWeather.RAIN_HEAVY);
            Effect(BiomeWeatherKind.Storm).Should().Be(ParticleWeather.RAIN_HEAVY);
            Effect(BiomeWeatherKind.SnowLight).Should().Be(ParticleWeather.SNOW_LIGHT);
            Effect(BiomeWeatherKind.SnowHeavy).Should().Be(ParticleWeather.SNOW_HEAVY);
        }

        [Fact]
        public void TheShippedFileIsGood()
        {
            string dir = AppContext.BaseDirectory;

            while (!Directory.Exists(Path.Combine(dir, "src", "ClassicUO.Client", "Data", "Weather")))
            {
                dir = Path.GetDirectoryName(dir);
            }

            string text = System.IO.File.ReadAllText(Path.Combine(dir, "src", "ClassicUO.Client", "Data", "Weather", BiomeWeather.FILE_NAME));
            new BiomeMap(JsonSerializer.Deserialize(text, BiomeJsonContext.Default.BiomeFile)).AreaCount.Should().BePositive();
        }
    }
}
