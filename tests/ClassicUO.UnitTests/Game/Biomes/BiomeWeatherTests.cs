// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Water;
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

        [Theory]
        [InlineData(0, 6032, 1500, true)]   // Britain's sewers
        [InlineData(1, 5120, 0, true)]
        [InlineData(0, 5119, 1500, false)]
        [InlineData(0, 5700, 3200, false)]  // the Lost Lands
        [InlineData(3, 6032, 1500, false)]
        public void DungeonsAreUnderground(int map, int x, int y, bool underground)
        {
            BiomeWeather.IsUnderground(map, x, y).Should().Be(underground);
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
        public void RiversArePaintedWithTheWayTheyFlow()
        {
            BiomeFile file = File("AAAAAAAA");
            file.Map.Waters = new List<string> { "01234567" };
            var map = new BiomeMap(file);

            for (int i = 0; i < 8; i++)
            {
                map.WaterAt(i * 64 + 5, 5).Should().Be((PaintedWater)((int)PaintedWater.RiverNorth + i));
            }

            file.Map.Waters[0] = "01234568";
            ((Action)(() => new BiomeMap(file))).Should().Throw<InvalidDataException>();
        }

        [Fact]
        public void WaterCanBePaintedInSmallerSquares()
        {
            BiomeFile file = File("AA");
            file.Map.WaterCell = 32;
            file.Map.Waters = new List<string> { "..L", "" };
            var map = new BiomeMap(file);

            map.WaterAt(64, 31).Should().Be(PaintedWater.Lake);
            map.WaterAt(95, 0).Should().Be(PaintedWater.Lake);
            map.WaterAt(96, 0).Should().Be(PaintedWater.None, "the row ends before it");
            map.WaterAt(64, 32).Should().Be(PaintedWater.None);

            file.Map.WaterCell = 48;
            ((Action)(() => new BiomeMap(file))).Should().Throw<InvalidDataException>();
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
