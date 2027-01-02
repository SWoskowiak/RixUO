// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Water
{
    /// <summary>The ground a static of stone or wood stands on, in parts of its tile, as its art shows it; and how high it is (z). Width 0: it is no such thing.</summary>
    internal readonly record struct Footing(float X0, float Y0, float X1, float Y1, int Height)
    {
        // A tile is this many pixels from its middle to its side.
        private const float HALF = 22f;

        // So thin a thing, in tiles, is a post.
        private const float POST = 0.6f;

        public bool Any => X1 > X0;

        public bool IsPost => Math.Max(X1 - X0, Y1 - Y0) <= POST;

        /// <summary>Of art as an opacity mask, row by row, whose last row is at the near corner of its tile.</summary>
        public static Footing Of(bool[] opaque, int width, int height, int high)
        {
            // Its near corner is the lowest of it, and its sides go back from there to the left and right ends.
            int left = -1, right = -1, lowest = -1, from = 0, to = 0;

            for (int x = 0; x < width; x++)
            {
                int y = height - 1;

                while (y >= 0 && !opaque[y * width + x])
                {
                    y--;
                }

                if (y < 0)
                {
                    continue;
                }

                left = left < 0 ? x : left;
                right = x;

                if (y > lowest)
                {
                    (lowest, from) = (y, x);
                }

                to = y == lowest ? x : to;
            }

            if (lowest < 0)
            {
                return default;
            }

            float corner = (from + to + 1) / 2f, across = corner - width / 2f, up = lowest + 1 - height;
            float x1 = 1f + (up + across) / (2f * HALF), y1 = 1f + (up - across) / (2f * HALF);

            return new Footing(x1 - (corner - left) / HALF, y1 - (right + 1 - corner) / HALF, x1, y1, high);
        }

        /// <summary>Moved to tile (<paramref name="x"/>, <paramref name="y"/>), to where it seems to meet water that is <paramref name="over"/> z below its foot.</summary>
        public Footing At(float x, float y, int over)
        {
            // 4 pixels for each z, which are as many up the screen as a part of a tile back.
            float back = over * 4f / (2f * HALF);

            return new Footing(X0 + x - back, Y0 + y - back, X1 + x - back, Y1 + y - back, Height);
        }

        public bool Touches(in Footing other, float gap) => X0 < other.X1 + gap && X1 > other.X0 - gap && Y0 < other.Y1 + gap && Y1 > other.Y0 - gap;
    }

    /// <summary>
    /// How a river goes past what stands in it, the supports of bridges and the posts of docks: it is pushed up before them, runs off in
    /// two lines that spread behind, and is slack between these. These stay where they are; the shader has the water run through them.
    /// </summary>
    internal readonly struct Wake
    {
        // Pieces this near to each other are one support. One wider than this (tiles) is a dam or the wall of a house.
        private const float GAP = 0.15f, WIDEST = 6f;

        /// <summary>Tiles around it that it can be seen: before it, behind it, and to its sides.</summary>
        private const float BEFORE = 1f, BEHIND = 9f, BESIDE = 4f;

        // Which way the river goes; where the front of it is along that, and its middle across; half its width, and its length.
        private readonly Vector2 _way;
        private readonly float _front, _middle, _half, _long;

        private Wake(List<Footing> pieces, Vector2 way)
        {
            float left = float.MaxValue, right = float.MinValue, front = float.MaxValue, rear = float.MinValue;

            foreach (Footing p in pieces)
            {
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? p.X0 : p.X1, y = (i & 2) == 0 ? p.Y0 : p.Y1;
                    float across = way.X * y - way.Y * x, along = way.X * x + way.Y * y;
                    (left, right) = (Math.Min(left, across), Math.Max(right, across));
                    (front, rear) = (Math.Min(front, along), Math.Max(rear, along));
                }
            }

            (_way, _front, _middle, _half, _long) = (way, front, (left + right) / 2f, (right - left) / 2f, rear - front);
        }

        /// <summary>The wakes of what stands in the water. <paramref name="flow"/>: which way it goes at a place, one tile long, or zero.</summary>
        public static List<Wake> Of(List<Footing> pieces, Func<float, float, Vector2> flow)
        {
            var groups = new List<List<Footing>>();

            foreach (Footing piece in pieces)
            {
                var own = new List<Footing> { piece };

                for (int i = groups.Count - 1; i >= 0; i--)
                {
                    if (groups[i].Exists(p => p.Touches(piece, GAP)))
                    {
                        own.AddRange(groups[i]);
                        groups.RemoveAt(i);
                    }
                }

                groups.Add(own);
            }

            var wakes = new List<Wake>();

            foreach (List<Footing> group in groups)
            {
                Vector2 middle = Vector2.Zero;

                foreach (Footing p in group)
                {
                    middle += new Vector2(p.X0 + p.X1, p.Y0 + p.Y1) / (2f * group.Count);
                }

                Vector2 way = flow(middle.X, middle.Y);

                if (way == Vector2.Zero)
                {
                    continue;
                }

                var wake = new Wake(group, way);

                if (wake._half * 2f <= WIDEST)
                {
                    wakes.Add(wake);
                }
            }

            return wakes;
        }

        /// <summary>The tiles it can be seen in: the lowest and the highest.</summary>
        public (Vector2 from, Vector2 to) Bounds()
        {
            Vector2 side = new Vector2(-_way.Y, _way.X) * (_half + BESIDE), middle = new Vector2(-_way.Y, _way.X) * _middle;
            Vector2 a = middle + _way * (_front - BEFORE), b = middle + _way * (_front + _long + BEHIND);
            Vector2 reach = new Vector2(Math.Abs(side.X), Math.Abs(side.Y));

            return (Vector2.Min(a, b) - reach, Vector2.Max(a, b) + reach);
        }

        /// <summary>How far the water at a place is thrown up, and how slack it is, both 0 to 1.</summary>
        public (float up, float slack) At(float x, float y)
        {
            float s = _way.X * x + _way.Y * y - _front, behind = s - _long;
            float a = Math.Abs(_way.X * y - _way.Y * x - _middle), beside = a - _half;

            if (s < -BEFORE || behind > BEHIND || beside > BESIDE)
            {
                return default;
            }

            // Posts hardly stop it.
            float much = Math.Min(1f, 0.55f + _half);

            if (s < 0f)
            {
                float off = Math.Max(beside + 0.05f, 0f);

                return (much * Bell((MathF.Sqrt(s * s + off * off) - 0.18f) / 0.10f), 0f);
            }

            // Both its front and its rear corners leave such lines.
            (float up, float slack) = Lines(beside, s, much);

            if (behind > 0f)
            {
                (float more, float low) = Lines(beside, behind, much * 0.85f);
                float lee = 1f - Step(_half * 0.3f, _half + 0.1f, a * (1f + 0.15f * behind));
                up = Math.Max(up, more);
                slack = Math.Max(Math.Max(slack, low), 0.8f * much * lee * MathF.Exp(-behind / 1.6f));
            }

            return (up, slack);
        }

        private (float up, float slack) Lines(float beside, float along, float much)
        {
            float off = beside - 0.13f - 0.36f * along, left = much * MathF.Exp(-along / (1.5f + 1.3f * _half));

            return (left * Bell(off / (0.10f + 0.03f * along)), 0.5f * left * Bell((off + 0.26f + 0.03f * along) / 0.14f));
        }

        private static float Bell(float x) => MathF.Exp(-x * x);

        private static float Step(float from, float to, float at)
        {
            at = Math.Clamp((at - from) / (to - from), 0f, 1f);

            return at * at * (3f - 2f * at);
        }
    }
}
