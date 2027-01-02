// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// A patch of wind-blown sea that repeats in space and time: many waves of all lengths, each with the speed its length has,
    /// added up (J. Tessendorf, "Simulating Ocean Water"). Crests are carried forward by the water, and there is foam where
    /// they fold over. Worked out once.
    /// </summary>
    internal static class WaveField
    {
        /// <summary>Cells each way.</summary>
        public const int SIZE = 256;

        public const int FRAMES = 108;

        /// <summary>Side of the patch (shaders/Water.fxh PATCH), and seconds until it comes round.</summary>
        public const float TILES = 32f, LOOP = 10.8f;

        // The waves there is most of, in tiles, and the shortest; how fast they go; and where they run to.
        private const float PEAK = 5.2f, SHORTEST = 0.45f, GRAVITY = 1.9f, WIND_X = 0.8f, WIND_Y = 0.6f;

        // How far crests are carried, as the mean of how much that squeezes them.
        private const float CARRY = 0.42f;

        // Shares of the surface that fold enough to foam at all, and all white.
        private const float FOAMS = 0.045f, WHITE = 0.004f;

        // Frames before the first that foam gathers over.
        private const int LEAD = 50;

        private const float CELL = TILES / SIZE;
        private static readonly float[] Cos = new float[SIZE], Sin = new float[SIZE];

        static WaveField()
        {
            for (int i = 0; i < SIZE; i++)
            {
                (Sin[i], Cos[i]) = MathF.SinCos(MathHelper.TwoPi * i / SIZE);
            }
        }

        /// <summary>The frames, each with height (1 is usual), how far the water there is carried (x and y, in tiles) and foam.</summary>
        public static HalfVector4[][] Build()
        {
            const int N = SIZE;
            var real = new float[N * N];
            var imaginary = new float[N * N];
            var speed = new float[N * N];
            var wayX = new float[N * N];
            var wayY = new float[N * N];
            Spectrum(real, imaginary, speed, wayX, wayY);

            var heights = new float[FRAMES][];
            var carriedX = new float[FRAMES][];
            var carriedY = new float[FRAMES][];
            var folds = new float[FRAMES][];

            // Not on all of the processor: the game goes on beside it.
            var few = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 3) };
            Parallel.For(0, FRAMES, few, f => (heights[f], carriedX[f], carriedY[f]) = Surface(f * LOOP / FRAMES, real, imaginary, speed, wayX, wayY));

            // How high and how steep it came out, for it to be as wanted.
            double sum = 0, squeezed = 0;

            for (int i = 0; i < N * N; i++)
            {
                float slope = (carriedX[0][i & ~(N - 1) | i + 1 & N - 1] - carriedX[0][i]) / CELL;
                sum += heights[0][i] * heights[0][i];
                squeezed += slope * slope;
            }

            float unit = 1f / (float)Math.Sqrt(sum / (N * N)), carry = -CARRY / (float)Math.Sqrt(squeezed / (N * N));
            Parallel.For(0, FRAMES, few, f => folds[f] = Carry(ref heights[f], ref carriedX[f], ref carriedY[f], unit, carry));

            var some = new float[N * N];

            for (int i = 0; i < some.Length; i++)
            {
                some[i] = folds[(i & 3) * FRAMES / 4][i & ~3];
            }

            Array.Sort(some);
            float most = some[(int)(some.Length * FOAMS)], full = some[(int)(some.Length * WHITE)];

            var frames = new HalfVector4[FRAMES][];
            var foam = new float[N * N];
            var next = new float[N * N];

            for (int step = 0; step < FRAMES + LEAD; step++)
            {
                int f = (step + FRAMES - LEAD) % FRAMES;

                // Made where the surface folds; it spreads a little, and goes.
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++)
                    {
                        int i = y * N + x;
                        float around = (foam[y * N + (x + 1 & N - 1)] + foam[y * N + (x - 1 & N - 1)] + foam[(y + 1 & N - 1) * N + x] + foam[(y - 1 & N - 1) * N + x]) * 0.25f;
                        next[i] = MathF.Max(MathHelper.Lerp(foam[i], around, 0.22f) * 0.945f - 0.004f, MathHelper.Clamp((most - folds[f][i]) / (most - full), 0f, 1f));
                    }
                }

                (foam, next) = (next, foam);

                if (step < LEAD)
                {
                    continue;
                }

                var frame = frames[f] = new HalfVector4[N * N];

                for (int i = 0; i < frame.Length; i++)
                {
                    frame[i] = new HalfVector4(heights[f][i], carriedX[f][i], carriedY[f][i], foam[i]);
                }
            }

            return frames;
        }

        // How much there is of each wave: most of those of PEAK that run with the wind.
        private static void Spectrum(float[] real, float[] imaginary, float[] speed, float[] wayX, float[] wayY)
        {
            const int N = SIZE;
            const float first = MathHelper.TwoPi / LOOP;
            var random = new Random(11);

            float Gauss() => (float)(Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));

            for (int y = 0; y < N; y++)
            {
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x;
                    float kx = (x < N / 2 ? x : x - N) * MathHelper.TwoPi / TILES, ky = (y < N / 2 ? y : y - N) * MathHelper.TwoPi / TILES;
                    float k = MathF.Sqrt(kx * kx + ky * ky), a = Gauss(), b = Gauss();

                    if (k < 0.3f)
                    {
                        continue;
                    }

                    wayX[i] = kx / k;
                    wayY[i] = ky / k;
                    const float peak = MathHelper.TwoPi / PEAK;
                    float with = wayX[i] * WIND_X + wayY[i] * WIND_Y, length = MathHelper.TwoPi / k;
                    float power = MathF.Exp(-1.25f * peak * peak / (k * k)) / (k * k * k * k)
                        * (with > 0f ? with * with : 0.06f * with * with)
                        * MathF.Exp(-(SHORTEST / length) * (SHORTEST / length));
                    float much = MathF.Sqrt(power);
                    real[i] = a * much;
                    imaginary[i] = b * much;

                    // Rounded for a whole number of them to pass until it comes round.
                    speed[i] = MathF.Max(1f, MathF.Round(MathF.Sqrt(GRAVITY * k) / first)) * first;
                }
            }
        }

        private static (float[] height, float[] x, float[] y) Surface(float t, float[] real, float[] imaginary, float[] speed, float[] wayX, float[] wayY)
        {
            const int N = SIZE;
            float[] hr = new float[N * N], hi = new float[N * N], dr = new float[N * N], di = new float[N * N];

            for (int y = 0; y < N; y++)
            {
                for (int x = 0; x < N; x++)
                {
                    int i = y * N + x, m = (N - y) % N * N + (N - x) % N;
                    (float s, float c) = MathF.SinCos(speed[i] * t);
                    (float s2, float c2) = MathF.SinCos(speed[m] * t);
                    s = -s;
                    float r = real[i] * c - imaginary[i] * s + real[m] * c2 + imaginary[m] * s2;
                    float q = real[i] * s + imaginary[i] * c + real[m] * s2 - imaginary[m] * c2;
                    hr[i] = r;
                    hi[i] = q;

                    // Both ways it is carried in one transform, whose results are real: x in the real part, y in the other.
                    dr[i] = q * wayX[i] + r * wayY[i];
                    di[i] = -r * wayX[i] + q * wayY[i];
                }
            }

            Transform(hr, hi);
            Transform(dr, di);

            return (hr, dr, di);
        }

        // Moves everything to where it is carried; how much the surface is squeezed there: 1 not at all, below 0 it folds over.
        private static float[] Carry(ref float[] height, ref float[] x, ref float[] y, float unit, float carry)
        {
            const int N = SIZE;
            const float by = 0.5f / CELL;
            float[] h = height, dx = x, dy = y;
            float[] squeezed = new float[N * N], folds = new float[N * N], h2 = new float[N * N], x2 = new float[N * N], y2 = new float[N * N];

            for (int i = 0; i < N * N; i++)
            {
                h[i] *= unit;
                dx[i] *= carry;
                dy[i] *= carry;
            }

            for (int py = 0; py < N; py++)
            {
                for (int px = 0; px < N; px++)
                {
                    int i = py * N + px, e = py * N + (px + 1 & N - 1), w = py * N + (px - 1 & N - 1), s = (py + 1 & N - 1) * N + px, n = (py - 1 & N - 1) * N + px;
                    float cross = (dx[s] - dx[n]) * by;
                    squeezed[i] = (1f + (dx[e] - dx[w]) * by) * (1f + (dy[s] - dy[n]) * by) - cross * cross;
                }
            }

            for (int py = 0; py < N; py++)
            {
                for (int px = 0; px < N; px++)
                {
                    // Where the water that is here now came from.
                    float qx = px, qy = py;

                    for (int n = 0; n < 4; n++)
                    {
                        float ex = px - At(dx, qx, qy) / CELL, ey = py - At(dy, qx, qy) / CELL;
                        qx = (qx + ex) / 2f;
                        qy = (qy + ey) / 2f;
                    }

                    int i = py * N + px;
                    folds[i] = At(squeezed, qx, qy);
                    h2[i] = At(h, qx, qy);
                    x2[i] = At(dx, qx, qy);
                    y2[i] = At(dy, qx, qy);
                }
            }

            (height, x, y) = (h2, x2, y2);

            return folds;
        }

        private static float At(float[] a, float x, float y)
        {
            int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
            float fx = x - x0, fy = y - y0;
            int x1 = x0 + 1 & SIZE - 1, y1 = (y0 + 1 & SIZE - 1) * SIZE;
            x0 &= SIZE - 1;
            y0 = (y0 & SIZE - 1) * SIZE;

            return (a[y0 + x0] * (1f - fx) + a[y0 + x1] * fx) * (1f - fy) + (a[y1 + x0] * (1f - fx) + a[y1 + x1] * fx) * fy;
        }

        // The inverse Fourier transform, unscaled, along rows and then columns.
        private static void Transform(float[] real, float[] imaginary)
        {
            const int N = SIZE;
            var a = new float[N];
            var b = new float[N];

            for (int y = 0; y < N; y++)
            {
                Transform(real.AsSpan(y * N, N), imaginary.AsSpan(y * N, N));
            }

            for (int x = 0; x < N; x++)
            {
                for (int y = 0; y < N; y++)
                {
                    a[y] = real[y * N + x];
                    b[y] = imaginary[y * N + x];
                }

                Transform(a.AsSpan(), b.AsSpan());

                for (int y = 0; y < N; y++)
                {
                    real[y * N + x] = a[y];
                    imaginary[y * N + x] = b[y];
                }
            }
        }

        private static void Transform(Span<float> a, Span<float> b)
        {
            const int N = SIZE;

            for (int i = 1, j = 0; i < N; i++)
            {
                int bit = N >> 1;

                for (; (j & bit) != 0; bit >>= 1)
                {
                    j ^= bit;
                }

                j ^= bit;

                if (i < j)
                {
                    (a[i], a[j]) = (a[j], a[i]);
                    (b[i], b[j]) = (b[j], b[i]);
                }
            }

            for (int length = 2; length <= N; length <<= 1)
            {
                for (int i = 0; i < N; i += length)
                {
                    for (int k = 0; k < length / 2; k++)
                    {
                        float c = Cos[k * (N / length)], s = Sin[k * (N / length)];
                        int u = i + k, v = u + length / 2;
                        float x = a[v] * c - b[v] * s, y = a[v] * s + b[v] * c;
                        a[v] = a[u] - x;
                        b[v] = b[u] - y;
                        a[u] += x;
                        b[u] += y;
                    }
                }
            }
        }
    }
}
