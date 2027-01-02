// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Water
{
    /// <summary>What water is like by itself, where nobody painted it (see <see cref="WaterKinds"/>).</summary>
    internal enum WaterBody : byte
    {
        None,
        Pond,
        Lake,

        /// <summary>The sea, up to its coasts, and what flows into it.</summary>
        Sea
    }

    /// <summary>
    /// The waters of a whole map told apart by their size: ponds, lakes and the sea. Tiles that touch along their sides are
    /// one body.
    /// </summary>
    internal sealed class WaterBodies
    {
        /// <summary>A body of water of at most this many tiles is a pond.</summary>
        public const int LARGEST_POND = 700;

        /// <summary>One of at most this many is a lake; a larger one is a sea.</summary>
        public const int LARGEST_LAKE = 60000;

        // Four tiles to a byte.
        private readonly byte[] _kinds;
        private readonly int _width, _height;

        private WaterBodies(int width, int height)
        {
            (_width, _height) = (width, height);
            _kinds = new byte[(width * height + 3) / 4];
        }

        public WaterBody At(int x, int y)
        {
            if (x < 0 || y < 0 || x >= _width || y >= _height)
            {
                return WaterBody.None;
            }

            int at = y * _width + x;

            return (WaterBody)(_kinds[at >> 2] >> ((at & 3) * 2) & 3);
        }

        // Tiles with water beside each other in a row, from First up to and without End.
        private struct Run
        {
            public int First, End, Body;
        }

        /// <summary>Tells the bodies apart. <paramref name="water"/>: whether there is water on each tile, row by row.</summary>
        public static WaterBodies Find(bool[] water, int width, int height, List<(int first, int tiles)> found = null)
        {
            var result = new WaterBodies(width, height);
            var runs = new List<Run>();
            var parents = new List<int>();
            int before = 0, beforeEnd = 0;

            int Root(int body)
            {
                while (parents[body] != body)
                {
                    body = parents[body] = parents[parents[body]];
                }

                return body;
            }

            for (int y = 0; y < height; y++)
            {
                int row = y * width, begin = runs.Count, above = before;

                for (int x = 0; x < width; x++)
                {
                    if (!water[row + x])
                    {
                        continue;
                    }

                    int first = x;

                    while (x < width && water[row + x])
                    {
                        x++;
                    }

                    int body = -1;

                    // Those in the row above that end after this one begins, up to the one that goes on past it.
                    while (above < beforeEnd && runs[above].End - row + width <= first)
                    {
                        above++;
                    }

                    for (int i = above; i < beforeEnd && runs[i].First - row + width < x; i++)
                    {
                        int there = Root(runs[i].Body);

                        if (body < 0)
                        {
                            body = there;
                        }
                        else if (body != there)
                        {
                            parents[Math.Max(body, there)] = Math.Min(body, there);
                            body = Math.Min(body, there);
                        }
                    }

                    if (body < 0)
                    {
                        body = parents.Count;
                        parents.Add(body);
                    }

                    runs.Add(new Run { First = row + first, End = row + x, Body = body });
                }

                (before, beforeEnd) = (begin, runs.Count);
            }

            var tiles = new int[parents.Count];
            var firsts = new int[parents.Count];

            foreach (Run run in runs)
            {
                int body = Root(run.Body);
                firsts[body] = tiles[body] == 0 ? run.First : firsts[body];
                tiles[body] += run.End - run.First;
            }

            foreach (Run run in runs)
            {
                byte kind = (byte)KindOf(tiles[Root(run.Body)]);

                for (int at = run.First; at < run.End; at++)
                {
                    result._kinds[at >> 2] |= (byte)(kind << (at & 3) * 2);
                }
            }

            for (int i = 0; found != null && i < tiles.Length; i++)
            {
                if (tiles[i] > 0)
                {
                    found.Add((firsts[i], tiles[i]));
                }
            }

            return result;
        }

        private static WaterBody KindOf(int tiles) => tiles <= LARGEST_POND ? WaterBody.Pond : tiles <= LARGEST_LAKE ? WaterBody.Lake : WaterBody.Sea;
    }
}
