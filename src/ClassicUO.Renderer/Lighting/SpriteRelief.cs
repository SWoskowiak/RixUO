// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>What relief a sprite gets from its art (see <see cref="SpriteRelief"/>).</summary>
    public enum ReliefKind : byte
    {
        /// <summary>A surface: what is painted lighter on it stands out a little.</summary>
        Surface,

        /// <summary>A thing standing on its own: that, and it curves away toward its outline.</summary>
        Round
    }

    /// <summary>
    /// Works out how a sprite's surface leans from its art alone, so light falls on it as if it had
    /// depth. Each texel holds how far its surface leans to the right and up on screen, as slopes
    /// against the plane the sprite stands in (IsometricWorld.fx WorldNormal), over <see cref="RANGE"/>.
    /// </summary>
    public static class SpriteRelief
    {
        /// <summary>The steepest slope held.</summary>
        public const float RANGE = 4f;

        // Slope for a full step in brightness from one pixel to the next, after smoothing, and at most.
        private const float DETAIL = 1.6f, MOST_DETAIL = 0.45f;

        // Slope at the sides and at the top and bottom of a round thing's outline.
        private const float SIDE = 1f, TOP = 0.6f;

        /// <summary>
        /// A caller's own slopes for a graphic (right and up, unscaled), written into
        /// <paramref name="slopes"/>; false to work them out from the art as <paramref name="kind"/>.
        /// </summary>
        public delegate bool Source(uint graphic, ReadOnlySpan<uint> pixels, int width, int height, Span<Vector2> slopes, out ReliefKind kind);

        /// <summary>The slopes of <paramref name="pixels"/> (RGBA, alpha 0 where empty), <paramref name="width"/> by <paramref name="height"/>.</summary>
        public static void Compute(ReadOnlySpan<uint> pixels, int width, int height, ReliefKind kind, Span<Vector2> slopes)
        {
            int n = width * height;
            slopes.Slice(0, n).Clear();

            if (width < 3 || height < 3)
            {
                return;
            }

            // Brightness smoothed over the pixels around, so grain does not turn into bumps.
            float[] bright = System.Buffers.ArrayPool<float>.Shared.Rent(n);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    bright[i] = -1f;

                    if (pixels[i] >> 24 == 0)
                    {
                        continue;
                    }

                    float sum = 0f, weight = 0f;

                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int px = x + dx, py = y + dy;

                            if (px < 0 || py < 0 || px >= width || py >= height || pixels[py * width + px] >> 24 == 0)
                            {
                                continue;
                            }

                            float w = dx == 0 && dy == 0 ? 4f : dx == 0 || dy == 0 ? 2f : 1f;
                            sum += Brightness(pixels[py * width + px]) * w;
                            weight += w;
                        }
                    }

                    bright[i] = sum / weight;
                }
            }

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    float here = bright[i];

                    if (here < 0f)
                    {
                        continue;
                    }

                    // Nothing past an edge: the slope there is what the pixels inside it give.
                    float left = x > 0 && bright[i - 1] >= 0f ? bright[i - 1] : here;
                    float right = x < width - 1 && bright[i + 1] >= 0f ? bright[i + 1] : here;
                    float above = y > 0 && bright[i - width] >= 0f ? bright[i - width] : here;
                    float below = y < height - 1 && bright[i + width] >= 0f ? bright[i + width] : here;

                    // Lighter is higher: a surface leans away from what is lighter beside it.
                    slopes[i] = new Vector2
                    (
                        Math.Clamp((left - right) * DETAIL, -MOST_DETAIL, MOST_DETAIL),
                        Math.Clamp((below - above) * DETAIL, -MOST_DETAIL, MOST_DETAIL)
                    );
                }
            }

            System.Buffers.ArrayPool<float>.Shared.Return(bright);

            if (kind == ReliefKind.Round)
            {
                Curve(pixels, width, height, slopes);
            }
        }

        /// <summary>Leans each pixel toward the nearer side of its row and end of its column, more the nearer it is.</summary>
        private static void Curve(ReadOnlySpan<uint> pixels, int width, int height, Span<Vector2> slopes)
        {
            for (int y = 0; y < height; y++)
            {
                int first = -1, last = -1;

                for (int x = 0; x < width; x++)
                {
                    if (pixels[y * width + x] >> 24 != 0)
                    {
                        first = first < 0 ? x : first;
                        last = x;
                    }
                }

                float middle = (first + last) * 0.5f, half = (last - first + 1) * 0.5f;

                for (int x = first; first >= 0 && x <= last; x++)
                {
                    float t = (x - middle) / half;
                    slopes[y * width + x].X += SIDE * t * Math.Abs(t);
                }
            }

            for (int x = 0; x < width; x++)
            {
                int first = -1, last = -1;

                for (int y = 0; y < height; y++)
                {
                    if (pixels[y * width + x] >> 24 != 0)
                    {
                        first = first < 0 ? y : first;
                        last = y;
                    }
                }

                float middle = (first + last) * 0.5f, half = (last - first + 1) * 0.5f;

                for (int y = first; first >= 0 && y <= last; y++)
                {
                    float t = (middle - y) / half;
                    slopes[y * width + x].Y += TOP * t * Math.Abs(t);
                }
            }
        }

        public static NormalizedByte2 Pack(Vector2 slope) =>
            new NormalizedByte2(Math.Clamp(slope.X / RANGE, -1f, 1f), Math.Clamp(slope.Y / RANGE, -1f, 1f));

        private static float Brightness(uint rgba) =>
            ((rgba & 0xFF) * 0.299f + ((rgba >> 8) & 0xFF) * 0.587f + ((rgba >> 16) & 0xFF) * 0.114f) / 255f;
    }
}
