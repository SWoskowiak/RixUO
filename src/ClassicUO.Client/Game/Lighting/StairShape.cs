// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassicUO.Assets;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// The true shape of a piece of stairs, or of a block under them, told by the outline of its art: all of them are a tile wide
    /// with three steps, going down to one side, round a corner, or not at all. Lamps light its steps from above and what faces
    /// between them from the front, and each by where it is, by that.
    /// </summary>
    internal sealed class StairShape
    {
        private const int STEPS = 3;

        // A tile's diamond on screen; half of it is a step of one tile along x or y.
        private const int WIDTH = 44, HALF = 22;

        // The least share of the pixels of the art and the shape together that are in both. Old stones have ragged edges, and few
        // rounds are quite round. What is no stairs by its flags has to be a block all the more clearly.
        private const float FITS = 0.88f, BLOCK_FITS = 0.93f;

        // Outlines this close to the best one are as good: a corner's can be the same as that of straight stairs.
        private const float ALIKE = 0.015f;

        // How much taller or lower (pixels) art is than its shape at most.
        private const int SLACK = 6;

        // What faces south and what faces east, in the screen frame.
        private static readonly Vector3 South = new Vector3(-0.70710678f, 0.70710678f, 0f), East = new Vector3(0.70710678f, 0.70710678f, 0f);

        // Places looked at along the line of sight, over the two tiles that is long at most.
        private const int LOOKS = 176;

        private static readonly StairShape None = new StairShape(false, false, false, false, false, 0);
        private static StairShape[] _known = new StairShape[0x4000];

        // The sides it goes down to; more than one meet at a corner, the inner one of an L where inner, on a round where round.
        private readonly bool _south, _east, _north, _west, _inner, _round;

        /// <summary>How high its highest step is, in z; 0 for no stairs.</summary>
        public readonly int Height;

        private StairShape(bool south, bool east, bool north, bool west, bool inner, int height, bool round = false)
        {
            _south = south;
            _east = east;
            _north = north;
            _west = west;
            _inner = inner;
            _round = round;
            Height = height;
        }

        /// <summary>
        /// How much its steps that go down toward the viewer rise a tile east and a tile south, all together, in z. None for
        /// others: hardly more than their front is seen of those.
        /// </summary>
        public Vector2 Slope
        {
            get
            {
                float all = _east && _south ? Height * 0.5f : Height;

                return new Vector2(_east ? -all : 0f, _south ? -all : 0f);
            }
        }

        /// <summary>How high the middle of that slope is over its foot; its top without one.</summary>
        public float Middle => Height * (_east && _south ? _inner ? 22f : 14f : _east || _south ? 18f : 27f) / 27f;

        /// <summary>The shape of a graphic; <see cref="Height"/> 0 when it is no stairs, or none known.</summary>
        public static StairShape Of(ushort graphic)
        {
            if (graphic >= _known.Length)
            {
                return None;
            }

            StairShape known = _known[graphic];

            if (known == null)
            {
                _known[graphic] = known = Find(graphic);
            }

            return known;
        }

        private static StairShape Find(ushort graphic)
        {
            ref StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[graphic];

            if (!data.IsSurface || data.IsWall || data.IsRoof || data.IsDoor || data.Height < STEPS || data.Height > 20)
            {
                return None;
            }

            ArtInfo art = Client.Game.UO.FileManager.Arts.GetArt(graphic + 0x4000u);

            return Fit(art.Pixels, art.Width, art.Height, data.Height, data.IsBridge) ?? None;
        }

        private static readonly Dictionary<int, StairShape[]> _all = new Dictionary<int, StairShape[]>();

        /// <summary>Works out ahead, on another thread, how the shapes of nearly all stairs look: they are 5 high.</summary>
        public static void Prepare() => Task.Run(() => All(5, true));

        /// <summary>All shapes that high there are: of stairs with <paramref name="steps"/>, else the block.</summary>
        private static StairShape[] All(int tall, bool steps)
        {
            int key = steps ? tall : -tall;

            lock (_all)
            {
                if (!_all.TryGetValue(key, out StairShape[] all))
                {
                    _all[key] = all = !steps ? new[] { new StairShape(false, false, false, false, false, tall) } : new[]
                    {
                        new StairShape(true, false, false, false, false, tall),
                        new StairShape(false, true, false, false, false, tall),
                        new StairShape(false, false, true, false, false, tall),
                        new StairShape(false, false, false, true, false, tall),
                        new StairShape(true, true, false, false, false, tall),
                        new StairShape(true, false, false, true, false, tall),
                        new StairShape(false, true, true, false, false, tall),
                        new StairShape(false, false, true, true, false, tall),
                        new StairShape(true, true, false, false, true, tall),
                        new StairShape(true, false, false, true, true, tall),
                        new StairShape(false, true, true, false, true, tall),
                        new StairShape(false, false, true, true, true, tall),
                        new StairShape(true, true, false, false, false, tall, true),
                        new StairShape(true, false, false, true, false, tall, true),
                        new StairShape(false, true, true, false, false, tall, true),
                        new StairShape(false, false, true, true, false, tall, true)
                    };

                    foreach (StairShape shape in all)
                    {
                        shape.Look();
                    }
                }

                return all;
            }
        }

        // Which way each pixel of its art faces, from the lowest row up: 0 nowhere, 1 south, 2 east, 3 up.
        private byte[] _look;

        private void Look()
        {
            _look = new byte[WIDTH * (WIDTH + 2 + Height * 4)];

            for (int i = 0; i < _look.Length; i++)
            {
                _look[i] = !Hit(i % WIDTH, i / WIDTH, out Vector3 normal) ? (byte)0 : normal.X < 0f ? (byte)1 : normal.X > 0f ? (byte)2 : (byte)3;
            }
        }

        private int LookAt(int column, int up)
        {
            int i = up * WIDTH + column;

            return up >= 0 && i < _look.Length ? _look[i] : 0;
        }

        /// <summary>
        /// The shape whose outline is that of the art, or null for none. Of those that are alike in that, it is the one whose sides
        /// the art is shaded by. <paramref name="steps"/>: it is stairs, no plain block.
        /// </summary>
        internal static StairShape Fit(ReadOnlySpan<uint> pixels, int width, int height, int tall, bool steps)
        {
            // The top of a block is a tile, over sides as tall as it is.
            int full = WIDTH + tall * 4;

            if (width != WIDTH || pixels.Length < width * height || height > full + SLACK || height < (steps ? WIDTH - SLACK : full - SLACK))
            {
                return null;
            }

            var fits = new List<(StairShape Shape, float Fit)>();
            float most = steps ? FITS : BLOCK_FITS;

            foreach (StairShape shape in All(tall, steps))
            {
                int both = 0, either = 0;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        bool art = pixels[y * width + x] != 0, own = shape.LookAt(x, height - 1 - y) != 0;
                        both += art && own ? 1 : 0;
                        either += art || own ? 1 : 0;
                    }
                }

                float fit = both / (float)Math.Max(either, 1);
                fits.Add((shape, fit));
                most = Math.Max(most, fit);
            }

            StairShape best = null;
            float shaded = -1f;

            foreach ((StairShape shape, float fit) in fits)
            {
                float by = fit >= most - ALIKE ? shape.ShadedBy(pixels, width, height) : -1f;

                // A little better counts for nothing: the simpler shapes come first.
                if (by > shaded + 0.01f)
                {
                    shaded = by;
                    best = shape;
                }
            }

            return best;
        }

        /// <summary>How much of the light and dark of the art is told by which way each of its pixels would face, 0..1.</summary>
        private float ShadedBy(ReadOnlySpan<uint> pixels, int width, int height)
        {
            Span<float> sums = stackalloc float[3], counts = stackalloc float[3];
            float all = 0f, squares = 0f, count = 0f;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint p = pixels[y * width + x];

                    int side = LookAt(x, height - 1 - y) - 1;

                    if (p == 0 || side < 0)
                    {
                        continue;
                    }

                    float bright = (p & 0xFF) + (p >> 8 & 0xFF) + (p >> 16 & 0xFF);
                    sums[side] += bright;
                    counts[side]++;
                    all += bright;
                    squares += bright * bright;
                    count++;
                }
            }

            float mean = all / Math.Max(count, 1f), told = 0f;

            for (int side = 0; side < 3; side++)
            {
                float off = sums[side] / Math.Max(counts[side], 1f) - mean;
                told += counts[side] * off * off;
            }

            return told / Math.Max(squares - all * mean, 1f);
        }

        // How high it is at a place on its tile, 0..1 from its north and its west edge.
        private float HeightAt(float x, float y)
        {
            if (_round)
            {
                // By how far it is from the corner all steps go round.
                float dx = _east ? x : 1f - x, dy = _south ? y : 1f - y, far = MathF.Sqrt(dx * dx + dy * dy);

                return far >= 1f ? 0f : (STEPS - (int)(far * STEPS)) / (float)STEPS * Height;
            }

            float high = _inner ? 0f : 1f;

            void Side(bool goes, float from)
            {
                if (goes)
                {
                    float step = (Math.Min((int)(from * STEPS), STEPS - 1) + 1) / (float)STEPS;
                    high = _inner ? Math.Max(high, step) : Math.Min(high, step);
                }
            }

            Side(_south, 1f - y);
            Side(_east, 1f - x);
            Side(_north, y);
            Side(_west, x);

            return high * Height;
        }

        /// <summary>
        /// Which way the shape faces at a pixel of the art, <paramref name="up"/> rows over its lowest, in the screen frame
        /// (WorldShading.fxh); false where nothing of it is.
        /// </summary>
        private bool Hit(int column, int up, out Vector3 normal)
        {
            // Along the line of sight x and y fall alike, and height with them: a tile of both is 44 pixels.
            float across = (column + 0.5f - HALF) / HALF, over = up + 0.5f;
            float front = 2f - MathF.Abs(across);
            normal = default;
            Vector3 south = South, east = East;
            float last = -1f;

            for (int i = 0; i <= LOOKS; i++)
            {
                float sum = front - 2f * i / LOOKS;

                if (sum < MathF.Abs(across))
                {
                    return false;
                }

                float x = (sum + across) * 0.5f, y = (sum - across) * 0.5f, z = (over - (2f - sum) * HALF) / 4f;
                float high = HeightAt(Math.Clamp(x, 0f, 0.9999f), Math.Clamp(y, 0f, 0.9999f));

                if (z < 0f)
                {
                    return false;
                }

                if (z <= high && high > 0f)
                {
                    // Into its front, into what rises from one step to the next, or down onto a step.
                    if (i == 0)
                    {
                        normal = across < 0f ? south : east;
                    }
                    else if (high > last + 0.001f)
                    {
                        float before = sum + 2f / LOOKS;
                        normal = HeightAt(x, Math.Clamp((before - across) * 0.5f, 0f, 0.9999f)) < high - 0.001f ? south : east;
                    }
                    else
                    {
                        normal = Vector3.UnitZ;
                    }

                    return true;
                }

                last = high;
            }

            return false;
        }

        /// <summary>The way each pixel of its art faces, packed as <see cref="ShapeNormals"/> does; the art's own ragged edges as what is beside them.</summary>
        public uint[] Normals(ReadOnlySpan<uint> pixels, int width, int height)
        {
            var normals = new uint[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pixels[y * width + x] == 0)
                    {
                        continue;
                    }

                    int side = 0;

                    for (int off = 0; off < 6 && side == 0; off++)
                    {
                        side = LookAt(x, height - 1 - y - off);
                        side = side != 0 ? side : LookAt(x, height - 1 - y + off);
                    }

                    normals[y * width + x] = ShapeNormals.Pack(side switch { 1 => South, 2 => East, 3 => Vector3.UnitZ, _ => new Vector3(0f, 0.70710678f, 0.70710678f) }, 0f);
                }
            }

            return normals;
        }
    }
}
