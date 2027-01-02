// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How high up its mountain each tile of rock around the player is, for the snow on it (WorldLight.fx OnRock). The land's
    /// own heights jump up and down from tile to tile, so they are run together here, or the snow would lie in blots.
    /// It begins where <see cref="RoadMap"/> does and is as large.
    /// </summary>
    internal sealed class RockMap
    {
        private const int SIZE = RoadMap.SIZE;

        // The furthest from other land (tiles) that makes a place count as higher.
        private const float FAR = 16f;

        // How many tiles on each side the heights are run together with, and how often.
        private const int BLUR = 2, TIMES = 2;

        // Ground beside a mountain this steep (degrees) is drawn up its side.
        private const double DRAWN_UP = 45;

        private const float ASIDE = 1f, ACROSS = 1.414f;

        // Over how many tiles past the bare foot the snow comes in, and the most tiles into the rock that are told apart (ROCK_IN).
        private const float COMES_IN = 1.5f;
        private const float MOST_IN = 8f;

        private readonly float[] _up = new float[SIZE * SIZE], _far = new float[SIZE * SIZE], _foot = new float[SIZE * SIZE], _spare = new float[SIZE * SIZE];
        private readonly float[] _in = new float[SIZE * SIZE], _unused = new float[SIZE * SIZE];
        private readonly bool[] _rock = new bool[SIZE * SIZE], _ground = new bool[SIZE * SIZE];

        /// <summary>
        /// For each tile, red: how far up it is from where the mountain is bare to where it is white, from -0.5 to 1.5; green: how
        /// many tiles into what is rock all over, of <see cref="MOST_IN"/>; blue: how much snow may lie for that, from 0 at its foot to 1. Alpha is
        /// for the first corner of the tile: 0 where ground lies at it, 1 where only what goes up a mountain does.
        /// </summary>
        public Color[] Tiles { get; } = new Color[SIZE * SIZE];

        /// <summary>Makes the map that begins at <paramref name="corner"/>. False when there is no mountain on it.</summary>
        public bool Fill(Point corner, MountainSnow.LandAt land, MaterialLibrary library)
        {
            bool any = false;

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = y * SIZE + x;
                    bool there = land(corner.X + x, corner.Y + y, out ushort graphic, out sbyte z);
                    LandKind kind = there ? library.KindOfLand(graphic) : LandKind.Other;
                    bool rock = _rock[at] = kind != LandKind.Other;
                    any |= rock;
                    _up[at] = _foot[at] = z;
                    _far[at] = rock ? float.MaxValue : 0f;
                    _in[at] = kind is LandKind.Mountain or LandKind.Opening ? float.MaxValue : 0f;
                }
            }

            if (!any)
            {
                return false;
            }

            // Before the heights are run together.
            FindGround(corner, land);
            FindNearest(_far, _foot);
            FindNearest(_in, _unused);

            for (int at = 0; at < _up.Length; at++)
            {
                // A wide low mountain is white in its middle too.
                _far[at] = Math.Min(_far[at], FAR);
                _up[at] = _rock[at] ? Math.Max(_up[at] - _foot[at], 0f) + _far[at] : 0f;
            }

            for (int i = 0; i < TIMES; i++)
            {
                Blur(_up, _spare, 1, SIZE);
                Blur(_spare, _up, SIZE, 1);
            }

            float foot = library.Rules.MountainFoot;
            float from = library.Rules.MountainBare, over = Math.Max(library.Rules.MountainWhite - from, 1f);

            for (int at = 0; at < _up.Length; at++)
            {
                Tiles[at] = new Color(Math.Clamp((_up[at] - from) / over * 0.5f + 0.25f, 0f, 1f), Math.Min(_in[at] / MOST_IN, 1f),
                    foot > 0f ? Math.Clamp((_in[at] - foot - 0.5f) / COMES_IN, 0f, 1f) : 1f, GroundAt(at) ? 0f : 1f);
            }

            return true;
        }

        // Which tiles are ground that lies as ground does. A tile takes its height from those south and east of it too, so beside
        // a mountain some are pulled up its side by a corner.
        private void FindGround(Point corner, MountainSnow.LandAt land)
        {
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = y * SIZE + x;
                    _ground[at] = !_rock[at] && !(IsBesideRock(x, y) && land(corner.X + x, corner.Y + y, out _, out sbyte z)
                        && MountainSnow.Steepness(corner.X + x, corner.Y + y, z, land) >= DRAWN_UP);
                }
            }
        }

        private bool IsBesideRock(int x, int y)
        {
            for (int j = Math.Max(y - 1, 0); j <= Math.Min(y + 1, SIZE - 1); j++)
            {
                for (int i = Math.Max(x - 1, 0); i <= Math.Min(x + 1, SIZE - 1); i++)
                {
                    if (_rock[j * SIZE + i])
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // Whether any of the four tiles that meet at the first corner of this one is ground.
        private bool GroundAt(int at)
        {
            int west = at % SIZE > 0 ? 1 : 0, north = at >= SIZE ? SIZE : 0;

            return _ground[at] || _ground[at - west] || _ground[at - north] || _ground[at - north - west];
        }

        // How far each tile is from the nearest that is 0 away, and the height of that one: handed on from tile to tile, once each way.
        private static void FindNearest(float[] far, float[] foot)
        {
            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    From(far, foot, x, y, -1, 0, ASIDE);
                    From(far, foot, x, y, 0, -1, ASIDE);
                    From(far, foot, x, y, -1, -1, ACROSS);
                    From(far, foot, x, y, 1, -1, ACROSS);
                }
            }

            for (int y = SIZE - 1; y >= 0; y--)
            {
                for (int x = SIZE - 1; x >= 0; x--)
                {
                    From(far, foot, x, y, 1, 0, ASIDE);
                    From(far, foot, x, y, 0, 1, ASIDE);
                    From(far, foot, x, y, 1, 1, ACROSS);
                    From(far, foot, x, y, -1, 1, ACROSS);
                }
            }
        }

        private static void From(float[] far, float[] foot, int x, int y, int dx, int dy, float step)
        {
            if ((uint)(x + dx) >= SIZE || (uint)(y + dy) >= SIZE)
            {
                return;
            }

            int at = y * SIZE + x, there = at + dy * SIZE + dx;

            if (far[there] + step < far[at])
            {
                far[at] = far[there] + step;
                foot[at] = foot[there];
            }
        }

        // Along lines of tiles that are step apart, each line next from the one before.
        private static void Blur(float[] from, float[] to, int step, int next)
        {
            for (int line = 0; line < SIZE; line++)
            {
                int first = line * next, last = first + (SIZE - 1) * step;
                float sum = from[first] * (BLUR + 1);

                for (int i = 1; i <= BLUR; i++)
                {
                    sum += from[first + i * step];
                }

                for (int at = first; ; at += step)
                {
                    to[at] = sum / (BLUR * 2 + 1);

                    if (at == last)
                    {
                        break;
                    }

                    sum += from[Math.Min(at + (BLUR + 1) * step, last)] - from[Math.Max(at - BLUR * step, first)];
                }
            }
        }
    }
}
