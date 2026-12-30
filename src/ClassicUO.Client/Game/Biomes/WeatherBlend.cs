// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Biomes
{
    /// <summary>One weather: how much it closes the sky, what falls and how much of it.</summary>
    /// <param name="Snow">Whether that is snow, not rain.</param>
    /// <param name="Rain">How much it rains, 0 (not at all) to 1.</param>
    /// <param name="Effect">The particle effect that shows it, or null.</param>
    /// <param name="Intensity">How much of its authored emission that has.</param>
    internal readonly record struct WeatherNow(WeatherCover Cover, bool Snow, float Rain, string Effect = null, float Intensity = 0f);

    /// <summary>
    /// The weather all round the player: one everywhere, or that of each area of the biomes nearby. Where
    /// two areas meet, one's weather goes over into the other's across <see cref="BAND"/> tiles: at each
    /// place every area has a share, by how much of a square that wide around it lies in the area.
    /// </summary>
    internal sealed class WeatherBlend
    {
        /// <summary>The most areas told apart at once, the nearest ones (WorldLight.fx has a colour channel for each).</summary>
        public const int MOST = 4;

        /// <summary>How wide the strip is in which two weathers mix, in tiles, half on each side of the border.</summary>
        public const int BAND = 32;

        /// <summary>The area of weather that is the same everywhere.</summary>
        public const int EVERYWHERE = -2;

        /// <summary>Side of the map <see cref="Fill"/> makes, in texels, and of one of those, in tiles.</summary>
        public const int MAP_SIZE = 64, MAP_TILES = 4;

        private const int NOTHING = int.MinValue;

        // How far from the player areas are looked for, in tiles; and how much nearer than one already known a new
        // one has to be to take its place.
        private const int REACH = 112;
        private const float STAYS = 8f;

        // The map moves in steps of this many tiles.
        private const int MAP_STEP = 32;

        private readonly int[] _areas = { NOTHING, NOTHING, NOTHING, NOTHING };
        private readonly WeatherNow[] _now = new WeatherNow[MOST];
        private readonly float[] _here = new float[MOST];
        private BiomeMap _map;
        private Func<BiomeWeatherKind?, WeatherNow> _looks;
        private int _nearest;

        /// <summary>Changes whenever an area gets or loses its place in the list, or the biomes are others.</summary>
        public int Layout { get; private set; }

        /// <summary>Whether the weather there was before is known: only the biomes'.</summary>
        public bool KnowsPast => _map != null;

        /// <summary>The painted map the weather is from, null when it is the same everywhere.</summary>
        public BiomeMap Map => _map;

        /// <summary>Whether there is an area at place <paramref name="i"/> of the list, 0 to <see cref="MOST"/>.</summary>
        public bool Has(int i) => _areas[i] != NOTHING;

        public int AreaOf(int i) => _areas[i];

        /// <summary>The weather there now.</summary>
        public WeatherNow this[int i] => _now[i];

        /// <summary>Its share where the player is, 0..1.</summary>
        public float Here(int i) => _here[i];

        /// <summary>One weather everywhere: the server's, or one picked.</summary>
        public void SetEverywhere(in WeatherNow now)
        {
            if (_map != null || _areas[0] != EVERYWHERE)
            {
                _map = null;
                Array.Fill(_areas, NOTHING);
                Array.Clear(_here);
                (_areas[0], _here[0], _nearest) = (EVERYWHERE, 1f, 0);
                Layout++;
            }

            _now[0] = now;
        }

        /// <summary>The weather of the biomes round a place at a moment (UTC).</summary>
        /// <param name="looks">What a kind of weather is like; null is a clear sky.</param>
        public void SetBiomes(BiomeMap map, int x, int y, DateTime utc, Func<BiomeWeatherKind?, WeatherNow> looks)
        {
            if (map != _map)
            {
                _map = map;
                Array.Fill(_areas, NOTHING);
                Layout++;
            }

            _looks = looks;
            Find(x, y);

            for (int i = 0; i < MOST; i++)
            {
                _now[i] = Has(i) ? looks(map.WeatherOf(_areas[i], utc)) : default;
            }

            Shares(x, y, _here);
        }

        /// <summary>What the weather of the area at place <paramref name="i"/> was at another moment (UTC). See <see cref="KnowsPast"/>.</summary>
        public WeatherNow At(int i, DateTime utc) => _looks(_map.WeatherOf(_areas[i], utc));

        // Picks the areas nearest to a place. Those there already keep their place in the list.
        private void Find(int x, int y)
        {
            Span<int> areas = stackalloc int[MOST];
            Span<float> far = stackalloc float[MOST];
            int count = 0, cell = _map.Cell;

            for (int cy = Floor(y - REACH, cell); cy <= Floor(y + REACH, cell); cy++)
            {
                for (int cx = Floor(x - REACH, cell); cx <= Floor(x + REACH, cell); cx++)
                {
                    int area = _map.AreaOfCell(cx, cy);
                    float away = Math.Max(Outside(x, cx * cell, cell), Outside(y, cy * cell, cell));
                    away -= away > 0f && Array.IndexOf(_areas, area) >= 0 ? STAYS : 0f;
                    int known = areas.Slice(0, count).IndexOf(area);

                    if (known >= 0)
                    {
                        if (far[known] <= away)
                        {
                            continue;
                        }

                        // Out, and in again where it belongs now.
                        for (int i = known; i < count - 1; i++)
                        {
                            (areas[i], far[i]) = (areas[i + 1], far[i + 1]);
                        }

                        count--;
                    }

                    int at = count;

                    while (at > 0 && far[at - 1] > away)
                    {
                        at--;
                    }

                    if (at >= MOST)
                    {
                        continue;
                    }

                    count = Math.Min(MOST, count + 1);

                    for (int i = count - 1; i > at; i--)
                    {
                        (areas[i], far[i]) = (areas[i - 1], far[i - 1]);
                    }

                    (areas[at], far[at]) = (area, away);
                }
            }

            areas = areas.Slice(0, count);

            for (int i = 0; i < MOST; i++)
            {
                if (Has(i) && !areas.Contains(_areas[i]))
                {
                    _areas[i] = NOTHING;
                    Layout++;
                }
            }

            foreach (int area in areas)
            {
                if (Array.IndexOf(_areas, area) < 0)
                {
                    _areas[Array.IndexOf(_areas, NOTHING)] = area;
                    Layout++;
                }
            }

            _nearest = Array.IndexOf(_areas, areas[0]);
        }

        private static int Floor(int at, int cell) => (int)Math.Floor(at / (double)cell);

        private static float Outside(int at, int from, int size) => Math.Max(0, Math.Max(from - at, at - (from + size - 1)));

        /// <summary>The share of each area at a place, all of them 1 together. Places in tiles, whole numbers in their middle.</summary>
        public void Shares(float x, float y, Span<float> into)
        {
            into.Slice(0, MOST).Clear();

            if (_map == null)
            {
                into[_nearest] = 1f;

                return;
            }

            const float HALF = BAND / 2f;
            float cell = _map.Cell, sum = 0f;
            (x, y) = (x + 0.5f, y + 0.5f); // from the corners of tiles, as squares are

            for (int cy = (int)MathF.Floor((y - HALF) / cell); cy * cell < y + HALF; cy++)
            {
                float high = Math.Min(y + HALF, (cy + 1) * cell) - Math.Max(y - HALF, cy * cell);

                for (int cx = (int)MathF.Floor((x - HALF) / cell); cx * cell < x + HALF; cx++)
                {
                    int i = Array.IndexOf(_areas, _map.AreaOfCell(cx, cy));

                    if (i >= 0)
                    {
                        float part = high * (Math.Min(x + HALF, (cx + 1) * cell) - Math.Max(x - HALF, cx * cell));
                        into[i] += part;
                        sum += part;
                    }
                }
            }

            // Far off, among areas there is no room for, it is as it is here.
            if (sum <= 0f)
            {
                into[_nearest] = 1f;

                return;
            }

            for (int i = 0; i < MOST; i++)
            {
                into[i] /= sum;
            }
        }

        /// <summary>Which areas have a share anywhere within <paramref name="tiles"/> of a place, a bit for each.</summary>
        public int Within(int x, int y, int tiles)
        {
            if (_map == null)
            {
                return 1 << _nearest;
            }

            int seen = 0, reach = tiles + BAND / 2, cell = _map.Cell;

            for (int cy = Floor(y - reach, cell); cy <= Floor(y + reach, cell); cy++)
            {
                for (int cx = Floor(x - reach, cell); cx <= Floor(x + reach, cell); cx++)
                {
                    int i = Array.IndexOf(_areas, _map.AreaOfCell(cx, cy));
                    seen |= 1 << (i < 0 ? _nearest : i);
                }
            }

            return seen;
        }

        /// <summary>The corner of the map round a place, in tiles: see <see cref="Fill"/>.</summary>
        public static Point MapCorner(int x, int y) => new Point(MapCorner(x), MapCorner(y));

        private static int MapCorner(int at) => Floor(at + MAP_STEP / 2, MAP_STEP) * MAP_STEP - MAP_SIZE * MAP_TILES / 2;

        /// <summary>
        /// Makes a map of the shares, a channel for each area. Texel n is where the corner of tile
        /// <paramref name="corner"/> + n * <see cref="MAP_TILES"/> is; shares change evenly from one to the next.
        /// </summary>
        public void Fill(Color[] into, Point corner)
        {
            Span<float> share = stackalloc float[MOST];

            for (int i = 0; i < into.Length; i++)
            {
                Shares(corner.X + i % MAP_SIZE * MAP_TILES - 0.5f, corner.Y + i / MAP_SIZE * MAP_TILES - 0.5f, share);
                into[i] = new Color(share[0], share[1], share[2], share[3]);
            }
        }

        /// <summary>How far clouds have closed the sky over the player (<see cref="WeatherCover"/>'s steps), and those that rain.</summary>
        public float Clouds(out float rain)
        {
            float cover = rain = 0f;

            for (int i = 0; i < MOST; i++)
            {
                cover += _here[i] * (float)_now[i].Cover;
                rain += _now[i].Snow ? 0f : _here[i] * (float)_now[i].Cover;
            }

            return cover;
        }

        /// <summary>How hard it rains around the player, 0..1, and what share of the weather there that is.</summary>
        public float Rain(out float share)
        {
            float rain = share = 0f;

            for (int i = 0; i < MOST; i++)
            {
                if (_now[i].Rain > 0f)
                {
                    rain += _here[i] * _now[i].Rain;
                    share += _here[i];
                }
            }

            return share > 0f ? rain / share : 0f;
        }
    }
}
