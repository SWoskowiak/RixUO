// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Biomes
{
    /// <summary>Kinds of biome weather, in the order a roll picks them (the biome editor's KINDS).</summary>
    internal enum BiomeWeatherKind
    {
        RainLight,
        RainHeavy,
        Storm,
        SnowLight,
        SnowHeavy
    }

    /// <summary>
    /// The weather of one area, worked out from the shared seed and the time alone, so everybody
    /// with the same biomes.json sees the same. An area is clear or has weather; nothing changes until
    /// the minimum time is over, and from then on each roll has a chance to change it. The steps are
    /// those of tools/biome-editor/src/lib/weather.ts and must give the same results to the bit.
    /// </summary>
    internal sealed class AreaWeather
    {
        public const int KINDS = 5;

        private const double RANGE = 4294967296.0;
        private const int START_WEATHER = 0, PICK_KIND = 1, STOP_WEATHER = 2;

        private readonly BiomeRules _rules;
        private readonly double[] _weights;
        private readonly uint _seed;
        private readonly double _rollMinutes;
        private readonly bool _hasWeather;

        // The spell last asked for; later ones are worked out from it.
        private BiomeWeatherKind? _kind;
        private long _from, _to;

        /// <param name="weights">How likely each kind is, by <see cref="BiomeWeatherKind"/>.</param>
        /// <param name="seed">The area's own (see <see cref="Seed"/>).</param>
        public AreaWeather(BiomeRules rules, double[] weights, uint seed, double rollMinutes)
        {
            _rules = rules;
            _weights = weights;
            _seed = seed;
            _rollMinutes = rollMinutes;
            _hasWeather = rules.WeatherChance > 0 && Array.Exists(weights, w => w > 0);
        }

        /// <summary>FNV-1a of an ASCII string.</summary>
        public static uint HashText(string text)
        {
            uint h = 0x811c9dc5;

            foreach (char c in text)
            {
                h = unchecked((h ^ c) * 0x01000193);
            }

            return h;
        }

        /// <summary>The seed of one area: the shared seed, its biome and its first square (top row, then left).</summary>
        public static uint Seed(long seed, string biome, int x, int y) => HashText(FormattableString.Invariant($"{seed}|{biome}|{x}|{y}"));

        /// <summary>A value from 0 to 2^32 - 1 for one roll.</summary>
        public static uint Roll(uint area, long index, int purpose)
        {
            unchecked
            {
                uint h = area ^ (uint)index * 0x9e3779b1 ^ (uint)(purpose + 1) * 0x85ebca6b;
                h = (h ^ h >> 16) * 0x85ebca6b;
                h = (h ^ h >> 13) * 0xc2b2ae35;

                return h ^ h >> 16;
            }
        }

        /// <summary>The weather during a roll, null when clear, and the rolls it lasts: from, and the first one after.</summary>
        public BiomeWeatherKind? At(long index, out long from, out long to)
        {
            if (index < 0)
            {
                (from, to) = (long.MinValue, 0);

                return null;
            }

            if (_to == 0 || index < _from)
            {
                Set(null, 0);
            }

            while (_to <= index)
            {
                Set(_kind == null ? Pick(Roll(_seed, _to, PICK_KIND)) : null, _to);
            }

            (from, to) = (_from, _to);

            return _kind;
        }

        public BiomeWeatherKind? At(long index) => At(index, out _, out _);

        private void Set(BiomeWeatherKind? kind, long from)
        {
            bool clear = kind == null;
            double chance = !clear ? _rules.ClearChance : _hasWeather ? _rules.WeatherChance : 0;
            _kind = kind;
            _from = from;

            if (chance <= 0)
            {
                _to = long.MaxValue;

                return;
            }

            double limit = chance / 100 * RANGE;
            int purpose = clear ? START_WEATHER : STOP_WEATHER;
            _to = from + Math.Max(1, (long)Math.Ceiling((clear ? _rules.MinClear : _rules.MinWeather) / _rollMinutes));

            while (Roll(_seed, _to, purpose) >= limit)
            {
                _to++;
            }
        }

        private BiomeWeatherKind Pick(uint value)
        {
            double total = 0;

            foreach (double w in _weights)
            {
                total += w;
            }

            double left = value / RANGE * total;
            int last = 0;

            for (int k = 0; k < KINDS; k++)
            {
                if (_weights[k] <= 0)
                {
                    continue;
                }

                last = k;

                if (left < _weights[k])
                {
                    break;
                }

                left -= _weights[k];
            }

            return (BiomeWeatherKind)last;
        }
    }
}
