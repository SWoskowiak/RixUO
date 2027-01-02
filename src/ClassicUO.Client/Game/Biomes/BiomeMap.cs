// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ClassicUO.Game.Water;

namespace ClassicUO.Game.Biomes
{
    /// <summary>
    /// The painted map: which area each square belongs to, and each area's weather. Squares of one
    /// biome that touch along their sides are one area with weather of its own.
    /// </summary>
    internal sealed class BiomeMap
    {
        public const int NO_AREA = -1;

        private const char NO_BIOME = '.';
        private const double SMALLEST_CHANCE = 0.01; // smaller ones would take the rolls ages to work out

        // The letters for waters, in the order of PaintedWater.
        private const string WATERS = ".PLCO01234567";
        private static readonly string[] KindNames = { "rainLight", "rainHeavy", "storm", "snowLight", "snowHeavy" };

        private readonly int _cell, _width, _height, _waterCell, _waterWidth, _waterHeight;
        private readonly int[] _areaOf;
        private readonly PaintedWater[] _waters;
        private readonly List<AreaWeather> _areas = new List<AreaWeather>();
        private readonly DateTime _start;
        private readonly double _rollMinutes;

        /// <exception cref="InvalidDataException">The file makes no sense; the message says what is wrong.</exception>
        public BiomeMap(BiomeFile file)
        {
            BiomeMapFile map = file?.Map;

            if (map?.Rows == null || file.Biomes == null)
            {
                throw new InvalidDataException("it needs \"map\" with \"rows\", and \"biomes\"");
            }

            if (!DateTime.TryParse(file.Start, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out _start))
            {
                throw new InvalidDataException("\"start\" must be a date like 2026-12-01T00:00:00Z");
            }

            Check(file.RollMinutes, 0.25, 60, "rollMinutes");
            Check(map.Cell, 1, 1024, "cell");

            if (map.Width < 1 || map.Rows.Count != map.Height || map.Rows.Any(r => r == null || r.Length != map.Width))
            {
                throw new InvalidDataException($"the map must have {map.Height} rows of {map.Width} characters");
            }

            _rollMinutes = file.RollMinutes;
            _cell = map.Cell;
            _width = map.Width;
            _height = map.Height;
            _areaOf = new int[_width * _height];
            Array.Fill(_areaOf, NO_AREA);

            if (map.Waters != null)
            {
                _waterCell = map.WaterCell == 0 ? _cell : map.WaterCell;

                if (_waterCell < 1 || _cell % _waterCell != 0)
                {
                    throw new InvalidDataException($"\"waterCell\" must go into the map's \"cell\", {_cell}, a whole number of times");
                }

                _waterWidth = _width * (_cell / _waterCell);
                _waterHeight = _height * (_cell / _waterCell);

                if (map.Waters.Count != _waterHeight || map.Waters.Any(r => r == null || r.Length > _waterWidth || r.Any(c => !WATERS.Contains(c))))
                {
                    throw new InvalidDataException($"\"waters\" must have {_waterHeight} rows of up to {_waterWidth} characters, each one of \"{WATERS}\"");
                }

                _waters = new PaintedWater[_waterWidth * _waterHeight];

                for (int y = 0; y < _waterHeight; y++)
                {
                    for (int x = 0; x < map.Waters[y].Length; x++)
                    {
                        _waters[y * _waterWidth + x] = (PaintedWater)WATERS.IndexOf(map.Waters[y][x]);
                    }
                }

                HasWaters = Array.Exists(_waters, w => w != PaintedWater.None);
            }

            var biomes = new Dictionary<char, (BiomeRules rules, double[] weights)>();

            foreach (BiomeRules b in file.Biomes)
            {
                if (string.IsNullOrEmpty(b?.Id) || b.Key?.Length != 1 || b.Key[0] == NO_BIOME || !biomes.TryAdd(b.Key[0], (b, Weights(b))))
                {
                    throw new InvalidDataException($"biome '{b?.Id}' needs an \"id\" and a \"key\" of one character that no other biome uses");
                }
            }

            var open = new Queue<int>();

            for (int first = 0; first < _areaOf.Length; first++)
            {
                char key = map.Rows[first / _width][first % _width];

                if (key == NO_BIOME || _areaOf[first] != NO_AREA)
                {
                    continue;
                }

                if (!biomes.TryGetValue(key, out var biome))
                {
                    throw new InvalidDataException($"the map uses '{key}', which is not a biome's key");
                }

                int area = _areas.Count;
                _areas.Add(new AreaWeather(biome.rules, biome.weights, AreaWeather.Seed(file.Seed, biome.rules.Id, first % _width, first / _width), _rollMinutes));

                void Join(int x, int y)
                {
                    if (x >= 0 && y >= 0 && x < _width && y < _height && _areaOf[y * _width + x] == NO_AREA && map.Rows[y][x] == key)
                    {
                        _areaOf[y * _width + x] = area;
                        open.Enqueue(y * _width + x);
                    }
                }

                Join(first % _width, first / _width);

                while (open.TryDequeue(out int cell))
                {
                    int x = cell % _width, y = cell / _width;
                    Join(x - 1, y);
                    Join(x + 1, y);
                    Join(x, y - 1);
                    Join(x, y + 1);
                }
            }
        }

        public int AreaCount => _areas.Count;

        /// <summary>Whether any water is painted.</summary>
        public bool HasWaters { get; }

        /// <summary>What the water of a tile was painted as.</summary>
        public PaintedWater WaterAt(int x, int y) =>
            _waters == null || x < 0 || y < 0 || x / _waterCell >= _waterWidth || y / _waterCell >= _waterHeight
                ? PaintedWater.None
                : _waters[y / _waterCell * _waterWidth + x / _waterCell];

        /// <summary>Side of a square, in tiles.</summary>
        public int Cell => _cell;

        /// <summary>The area of a square, or <see cref="NO_AREA"/>.</summary>
        public int AreaOfCell(int x, int y) => x < 0 || y < 0 || x >= _width || y >= _height ? NO_AREA : _areaOf[y * _width + x];

        /// <summary>The area a tile lies in, or <see cref="NO_AREA"/>.</summary>
        public int AreaAt(int x, int y)
        {
            if (x < 0 || y < 0 || x / _cell >= _width || y / _cell >= _height)
            {
                return NO_AREA;
            }

            return _areaOf[y / _cell * _width + x / _cell];
        }

        /// <summary>Whether an area reaches within some tiles of a place.</summary>
        public bool IsNear(int area, int x, int y, int tiles)
        {
            for (int dy = -tiles; dy <= tiles; dy += tiles)
            {
                for (int dx = -tiles; dx <= tiles; dx += tiles)
                {
                    if (AreaAt(x + dx, y + dy) == area)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>An area's weather at a moment (UTC); null when it is clear or there is no area.</summary>
        public BiomeWeatherKind? WeatherOf(int area, DateTime utc) => area == NO_AREA ? null : _areas[area].At(RollAt(utc));

        /// <summary>Which roll a moment falls in.</summary>
        public long RollAt(DateTime utc) => (long)Math.Floor((utc - _start).TotalMilliseconds / (_rollMinutes * 60000));

        private static double[] Weights(BiomeRules b)
        {
            Check(b.MinClear, 0, 10080, $"{b.Id}: minClear");
            Check(b.MinWeather, 0, 10080, $"{b.Id}: minWeather");
            CheckChance(b.WeatherChance, $"{b.Id}: weatherChance");
            CheckChance(b.ClearChance, $"{b.Id}: clearChance");

            var weights = new double[AreaWeather.KINDS];

            foreach (KeyValuePair<string, double> w in b.Weather ?? new Dictionary<string, double>())
            {
                int kind = Array.IndexOf(KindNames, w.Key);

                if (kind < 0)
                {
                    throw new InvalidDataException($"{b.Id}: unknown weather \"{w.Key}\"");
                }

                Check(w.Value, 0, 1000, $"{b.Id}: {w.Key}");
                weights[kind] = w.Value;
            }

            return weights;
        }

        private static void CheckChance(double value, string what)
        {
            Check(value, 0, 100, what);

            if (value > 0 && value < SMALLEST_CHANCE)
            {
                throw new InvalidDataException($"{what} must be 0 or at least 0.01");
            }
        }

        private static void Check(double value, double min, double max, string what)
        {
            if (!(value >= min && value <= max))
            {
                throw new InvalidDataException(FormattableString.Invariant($"{what} must be a number from {min} to {max}"));
            }
        }
    }
}
