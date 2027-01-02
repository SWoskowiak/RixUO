// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Biomes;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// The snow and the wet that lie round the player, for each area of the weather apart
    /// (<see cref="WeatherBlend"/>). Of biomes the past is known, so an area is as its weather has left it when it
    /// comes near; other weather starts from bare dry ground.
    /// </summary>
    internal sealed class SettledWeather
    {
        /// <summary>A step further than this, in tiles, is a journey: the weather there is another.</summary>
        internal const int JOURNEY = 64;

        private sealed class Place
        {
            public int Area;
            public SnowCover Snow = new SnowCover();
            public SurfaceWetness Wet = new SurfaceWetness();
        }

        private readonly Place[] _places = new Place[WeatherBlend.MOST];
        private BiomeMap _biomes;
        private int _map = -1, _x, _y;

        /// <summary>The fires the snow melts around.</summary>
        public SnowFires Fires { get; } = new SnowFires();

        /// <summary>The snow of the area at place <paramref name="i"/> of the blend, or null.</summary>
        public SnowCover Snow(int i) => _places[i]?.Snow;

        /// <summary>How wet things are there, or null.</summary>
        public SurfaceWetness Wet(int i) => _places[i]?.Wet;

        /// <summary>Whether snow lies anywhere around.</summary>
        public bool SnowLies => Array.Exists(_places, p => p != null && p.Snow.Lies);

        /// <summary>Lets <paramref name="seconds"/> pass in the weather there is now.</summary>
        /// <param name="snowSettles">Whether snow settles at all.</param>
        public void Update(WeatherBlend weather, int map, int x, int y, DateTime utc, bool snowSettles, float seconds, MaterialRules rules)
        {
            bool journey = map != _map || Math.Max(Math.Abs(x - _x), Math.Abs(y - _y)) > JOURNEY;
            (_map, _x, _y) = (map, x, y);

            if (journey)
            {
                Fires.Reset();
            }

            Fires.MoveTo(x, y);
            Follow(weather, journey, utc, snowSettles, rules);

            for (int i = 0; i < _places.Length; i++)
            {
                if (_places[i] is not { } p)
                {
                    continue;
                }

                WeatherNow now = weather[i];

                if (snowSettles)
                {
                    p.Snow.Update(now.Snow ? now.Cover : Particles.WeatherCover.None, now.Rain, seconds, rules);
                }
                else
                {
                    p.Snow.Reset(0f);
                }

                p.Wet.Update(Math.Max(now.Rain, p.Snow.Water), seconds, rules);
            }

            Fires.Update(seconds, SnowLies);
        }

        // Has a place for each area of the weather, as that has left it so far.
        private void Follow(WeatherBlend weather, bool journey, DateTime utc, bool snowSettles, MaterialRules rules)
        {
            // What is under the player, for weather that takes over from another right here.
            Place here = null;

            if (!weather.KnowsPast && !journey)
            {
                here = _places[0];

                foreach (Place p in _places)
                {
                    here = p != null && _biomes != null && p.Area == _biomes.AreaAt(_x, _y) ? p : here;
                }
            }

            bool same = weather.Map == _biomes;
            _biomes = weather.Map;

            for (int i = 0; i < _places.Length; i++)
            {
                if (!weather.Has(i))
                {
                    _places[i] = null;
                }
                else if (_places[i] == null || !same || _places[i].Area != weather.AreaOf(i) || journey && !weather.KnowsPast)
                {
                    int place = i;
                    Place p = _places[i] = here ?? new Place();
                    p.Area = weather.AreaOf(i);

                    if (weather.KnowsPast)
                    {
                        PastWeather.Replay(Ago, snowSettles ? p.Snow : null, p.Wet, rules);
                    }

                    (Particles.WeatherCover, float) Ago(float seconds)
                    {
                        WeatherNow then = weather.At(place, utc.AddSeconds(-seconds));

                        return (then.Snow ? then.Cover : Particles.WeatherCover.None, then.Rain);
                    }
                }
            }
        }

        /// <summary>
        /// How deep to draw the snow of each area, and whether any lies in those <paramref name="seen"/> (a bit
        /// for each). <paramref name="light"/> and <paramref name="heavy"/>: see <see cref="SnowCover.Shown"/>.
        /// </summary>
        public bool FillSnow(int seen, float light, float heavy, out Vector4 depths)
        {
            Span<float> d = stackalloc float[WeatherBlend.MOST];
            bool lies = false;

            for (int i = 0; i < d.Length; i++)
            {
                d[i] = _places[i]?.Snow.Shown(light, heavy) ?? 0f;
                lies |= (seen >> i & 1) != 0 && d[i] > SnowCover.NONE;
            }

            depths = new Vector4(d[0], d[1], d[2], d[3]);

            return lies;
        }

        /// <summary>How deep the snow shows where the player is, 0..1, with some of each area's near a border.</summary>
        public float SnowHere(WeatherBlend weather, float light, float heavy)
        {
            float depth = 0f;

            for (int i = 0; i < _places.Length; i++)
            {
                depth += _places[i] is { } p && weather.Has(i) ? weather.Here(i) * p.Snow.Shown(light, heavy) : 0f;
            }

            return depth;
        }

        /// <summary>How much water stands on stone where the player is, 0..1.</summary>
        public float PoolsHere(WeatherBlend weather)
        {
            float pools = 0f;

            for (int i = 0; i < _places.Length; i++)
            {
                pools += _places[i] is { } p && weather.Has(i) ? weather.Here(i) * p.Wet.Pools : 0f;
            }

            return pools;
        }

        /// <summary>How much water stands on stone in each area (<see cref="SurfaceWetness.Pools"/>), and whether any does in those <paramref name="seen"/>.</summary>
        public bool FillPools(int seen, out Vector4 pools)
        {
            Span<float> p = stackalloc float[WeatherBlend.MOST];
            bool stands = false;

            for (int i = 0; i < p.Length; i++)
            {
                p[i] = _places[i]?.Wet.Pools ?? 0f;
                stands |= (seen >> i & 1) != 0 && p[i] > 0.01f;
            }

            pools = new Vector4(p[0], p[1], p[2], p[3]);

            return stands;
        }

        /// <summary>
        /// The renderer's table of materials (<see cref="SurfaceWetness.Fill"/>), a row for each area. False when
        /// nothing is wet in those <paramref name="seen"/>.
        /// </summary>
        public bool FillWet(int seen, Color[] table, MaterialRules rules)
        {
            bool wet = false;

            for (int i = 0; i < _places.Length; i++)
            {
                wet |= (seen >> i & 1) != 0 && _places[i] is { Wet.IsWet: true };
            }

            for (int i = 0; wet && i < _places.Length; i++)
            {
                Span<Color> row = table.AsSpan(i * WorldLightRenderer.MATERIALS, WorldLightRenderer.MATERIALS);
                row.Clear();
                _places[i]?.Wet.Fill(row, rules);
            }

            return wet;
        }
    }
}
