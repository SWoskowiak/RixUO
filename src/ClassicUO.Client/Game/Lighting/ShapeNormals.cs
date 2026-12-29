// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Builds a normal map for a sprite from its outline and a declared shape. Each texel holds
    /// the surface normal in rgb (x right, y towards the viewer, z up; each mapped from -1..1 to
    /// 0..255) and, in alpha, its height in pixels above the sprite's base plus one (0 where the
    /// sprite is empty).
    /// </summary>
    internal static class ShapeNormals
    {
        /// <summary>The generated map and the sprite's base: the middle of its lowest row.</summary>
        public readonly struct Result
        {
            public readonly uint[] Pixels;
            public readonly int Width, Height;
            public readonly int BaseX, BaseY;

            public Result(uint[] pixels, int width, int height, int baseX, int baseY)
            {
                Pixels = pixels;
                Width = width;
                Height = height;
                BaseX = baseX;
                BaseY = baseY;
            }
        }

        /// <summary>
        /// An upright round shape, like a keg: the top is an ellipse <paramref name="cap"/> times as
        /// tall as it is wide and faces up; the sides face out across each row, turning from the
        /// viewer at the middle to sideways at the edges, and tilt up near the top and down near
        /// the bottom by <paramref name="bulge"/>. Returns null for an empty sprite.
        /// </summary>
        public static Result? Cylinder(ReadOnlySpan<bool> opaque, int width, int height, float cap, float bulge)
        {
            Span<int> left = height <= 512 ? stackalloc int[height] : new int[height];
            Span<int> right = height <= 512 ? stackalloc int[height] : new int[height];
            int top = -1, bottom = -1, widest = 0;

            for (int y = 0; y < height; y++)
            {
                left[y] = -1;
                right[y] = -1;

                for (int x = 0; x < width; x++)
                {
                    if (!opaque[y * width + x])
                    {
                        continue;
                    }

                    if (left[y] < 0)
                    {
                        left[y] = x;
                    }

                    right[y] = x;
                }

                if (left[y] >= 0)
                {
                    if (top < 0)
                    {
                        top = y;
                    }

                    bottom = y;
                    widest = Math.Max(widest, right[y] - left[y] + 1);
                }
            }

            if (top < 0)
            {
                return null;
            }

            float radius = widest * 0.5f;
            float capHalf = Math.Max(0.5f, radius * Math.Clamp(cap, 0f, 2f));
            float capCenterY = top + capHalf;
            int capRow = Math.Clamp((int)capCenterY, top, bottom);
            float capCenterX = RowCenter(left, right, capRow, top, bottom);
            float sideTop = capCenterY;
            float sideSpan = Math.Max(1f, bottom - sideTop);

            // The base: where the sprite stands, the middle of its lowest row.
            int baseX = (int)MathF.Round(RowCenter(left, right, bottom, top, bottom));
            int baseY = bottom;

            // The top faces up from the height of the cap's centre above the base's centre.
            float capHeight = Math.Max(0f, bottom - capHalf - capCenterY);

            var pixels = new uint[width * height];

            for (int y = top; y <= bottom; y++)
            {
                if (left[y] < 0)
                {
                    continue;
                }

                float rowCenter = (left[y] + right[y] + 1) * 0.5f;
                float rowHalf = Math.Max(0.5f, (right[y] - left[y] + 1) * 0.5f);

                for (int x = left[y]; x <= right[y]; x++)
                {
                    if (!opaque[y * width + x])
                    {
                        continue;
                    }

                    float cx = (x + 0.5f - capCenterX) / radius;
                    float cy = (y + 0.5f - capCenterY) / capHalf;
                    Vector3 normal;
                    float h;

                    if (cx * cx + cy * cy <= 1f)
                    {
                        normal = Vector3.UnitZ;
                        h = capHeight;
                    }
                    else
                    {
                        float u = Math.Clamp((x + 0.5f - rowCenter) / rowHalf, -1f, 1f);
                        float t = Math.Clamp((y - sideTop) / sideSpan, 0f, 1f);
                        normal = Vector3.Normalize(new Vector3(u, MathF.Sqrt(1f - u * u), bulge * (1f - 2f * t)));
                        h = bottom - y;
                    }

                    pixels[y * width + x] = Pack(normal, h);
                }
            }

            return new Result(pixels, width, height, baseX, baseY);
        }

        /// <summary>
        /// A box seen from the front corner, like a chest or a counter: a top facing up and, below
        /// it, two faces turned south (left of the front corner) and east (right of it). The front
        /// corner is the middle of the lowest row; the top's front corner lies
        /// <paramref name="heightPixels"/> above it, and its edges, like a tile's, rise one pixel per
        /// pixel to each side. Returns null for an empty sprite.
        /// </summary>
        public static Result? Box(ReadOnlySpan<bool> opaque, int width, int height, int heightPixels)
        {
            int top = -1, bottom = -1;

            for (int y = 0; y < height && top < 0; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (opaque[y * width + x])
                    {
                        top = y;

                        break;
                    }
                }
            }

            if (top < 0)
            {
                return null;
            }

            for (int y = height - 1; y >= top && bottom < 0; y--)
            {
                for (int x = 0; x < width; x++)
                {
                    if (opaque[y * width + x])
                    {
                        bottom = y;

                        break;
                    }
                }
            }

            int first = -1, last = -1;

            for (int x = 0; x < width; x++)
            {
                if (opaque[bottom * width + x])
                {
                    if (first < 0)
                    {
                        first = x;
                    }

                    last = x;
                }
            }

            float corner = (first + last + 1) * 0.5f;
            float rise = Math.Clamp(heightPixels, 0, bottom - top);
            float topCorner = bottom + 1 - rise;
            Vector3 south = Vector3.Normalize(new Vector3(-1f, 1f, 0f));
            Vector3 east = Vector3.Normalize(new Vector3(1f, 1f, 0f));
            var pixels = new uint[width * height];

            for (int y = top; y <= bottom; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!opaque[y * width + x])
                    {
                        continue;
                    }

                    float off = MathF.Abs(x + 0.5f - corner);

                    if (y + 0.5f < topCorner - off)
                    {
                        pixels[y * width + x] = Pack(Vector3.UnitZ, rise);
                    }
                    else
                    {
                        float h = Math.Clamp(bottom + 1 - off - (y + 0.5f), 0f, rise);
                        pixels[y * width + x] = Pack(x + 0.5f < corner ? south : east, h);
                    }
                }
            }

            return new Result(pixels, width, height, (int)MathF.Round(corner), bottom);
        }

        private static float RowCenter(ReadOnlySpan<int> left, ReadOnlySpan<int> right, int row, int top, int bottom)
        {
            // The nearest row with pixels, searching down then up.
            for (int y = row; y <= bottom; y++)
            {
                if (left[y] >= 0)
                {
                    return (left[y] + right[y] + 1) * 0.5f;
                }
            }

            for (int y = row; y >= top; y--)
            {
                if (left[y] >= 0)
                {
                    return (left[y] + right[y] + 1) * 0.5f;
                }
            }

            return 0f;
        }

        /// <summary>Packs a normal and a height as the client's Color (r in the low byte).</summary>
        internal static uint Pack(Vector3 normal, float height)
        {
            uint r = ToByte(normal.X * 0.5f + 0.5f);
            uint g = ToByte(normal.Y * 0.5f + 0.5f);
            uint b = ToByte(normal.Z * 0.5f + 0.5f);
            uint a = (uint)Math.Clamp((int)MathF.Round(height) + 1, 1, 255);

            return r | (g << 8) | (b << 16) | (a << 24);
        }

        /// <summary>The normal and height packed by <see cref="Pack"/>; height -1 for an empty texel.</summary>
        internal static (Vector3 Normal, float Height) Unpack(uint texel)
        {
            float x = (texel & 0xFF) / 255f * 2f - 1f;
            float y = ((texel >> 8) & 0xFF) / 255f * 2f - 1f;
            float z = ((texel >> 16) & 0xFF) / 255f * 2f - 1f;

            return (new Vector3(x, y, z), (int)(texel >> 24) - 1);
        }

        private static uint ToByte(float v)
        {
            return (uint)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
        }
    }
}
