// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// Flat things lying on the floor whose art spills past their own tile: furs (two tiles wide),
    /// dropped weapons and clothing. A sprite has a single depth, its own tile's, so the part
    /// spilling over the tiles behind used to be drawn over whoever stood there. These are drawn
    /// in pieces instead, one per tile diamond the art covers, each at the depth of the tile it
    /// lies over, like a rug: above that tile's floor, below anyone standing on it.
    /// </summary>
    internal static class GroundDecal
    {
        /// <summary>Pixels past the tile's 44 x 44 below which art is drawn whole.</summary>
        private const int MIN_OVERHANG = 4;

        /// <summary>Most pieces one sprite is cut into (a 150 x 150 sprite needs about 50).</summary>
        internal const int MAX_PIECES = 64;

        /// <summary>A diamond clipped to a rectangle has at most 8 corners.</summary>
        internal const int MAX_CORNERS = 8;

        private static readonly int[] _rows = new int[MAX_PIECES];
        private static readonly int[] _counts = new int[MAX_PIECES];
        private static readonly Vector2[] _corners = new Vector2[MAX_PIECES * MAX_CORNERS];

        /// <summary>
        /// True for graphics drawn lying flat: anything wearable (its ground art is the item laid
        /// down) and floor coverings that tiledata does not mark. Tiledata heights cannot tell flat
        /// from upright: chairs, thrones and statuettes are as "low" as furs.
        /// </summary>
        public static bool IsFlat(ushort graphic, in StaticTiles data)
        {
            return data.IsWearable && !data.IsLight || IsFlatDecoration(graphic);
        }

        internal static bool IsFlatDecoration(ushort graphic)
        {
            return graphic >= 0x11F4 && graphic <= 0x11FB // furs
                || graphic >= 0x1F73 && graphic <= 0x1F7A // fur
                || graphic == 0x1078 || graphic == 0x1079 // pile of hides
                || graphic == 0x122F // blood smear
                || graphic >= 0x0A92 && graphic <= 0x0A95; // folded sheets
        }

        /// <summary>True if art this size spills far enough past its tile to be cut up.</summary>
        public static bool Overhangs(int width, int height)
        {
            return width > 44 + MIN_OVERHANG || height > 44 + MIN_OVERHANG;
        }

        /// <summary>
        /// Draws <paramref name="uv"/> of <paramref name="texture"/> with its top-left corner at
        /// <paramref name="position"/>, cut along the tile diamonds around the object's tile, whose
        /// centre is <paramref name="tileCenter"/>. Each piece is drawn at
        /// <paramref name="depth"/> plus the number of rows its tile lies in front of the object's.
        /// </summary>
        public static void Draw(
            UltimaBatcher2D batcher,
            Texture2D texture,
            Rectangle uv,
            Vector2 position,
            Vector2 tileCenter,
            Vector3 hue,
            float depth
        )
        {
            int pieces = Split(
                position.X,
                position.Y,
                position.X + uv.Width,
                position.Y + uv.Height,
                tileCenter,
                _rows,
                _counts,
                _corners
            );

            float invW = 1f / texture.Width;
            float invH = 1f / texture.Height;

            for (int i = 0; i < pieces; i++)
            {
                ReadOnlySpan<Vector2> poly = _corners.AsSpan(i * MAX_CORNERS, _counts[i]);
                float pieceDepth = depth + _rows[i];

                Vector2 t0 = ToTexture(poly[0]);

                for (int k = 1; k + 1 < poly.Length; k++)
                {
                    batcher.DrawTriangle(
                        texture,
                        poly[0],
                        poly[k],
                        poly[k + 1],
                        t0,
                        ToTexture(poly[k]),
                        ToTexture(poly[k + 1]),
                        hue,
                        pieceDepth
                    );
                }
            }

            Vector2 ToTexture(Vector2 p)
            {
                return new Vector2((uv.X + p.X - position.X) * invW, (uv.Y + p.Y - position.Y) * invH);
            }
        }

        /// <summary>
        /// Cuts the rectangle from (<paramref name="left"/>, <paramref name="top"/>) to
        /// (<paramref name="right"/>, <paramref name="bottom"/>) along the tile diamonds of a plane
        /// whose tile at <paramref name="center"/> is row 0. Piece i is the convex polygon
        /// <paramref name="corners"/>[i * MAX_CORNERS ..] with <paramref name="counts"/>[i] corners,
        /// on the tile <paramref name="rows"/>[i] rows in front (negative: behind). Returns the
        /// number of pieces; slivers without area are left out.
        /// </summary>
        internal static int Split(
            float left,
            float top,
            float right,
            float bottom,
            Vector2 center,
            Span<int> rows,
            Span<int> counts,
            Span<Vector2> corners
        )
        {
            // Tile centres sit at center + (22 a, 22 b) with a + b even: a is the screen column
            // (x - y), b the row (x + y). A diamond reaches 22 px each way from its centre.
            int aMin = (int)MathF.Floor((left - center.X) / 22f) - 1;
            int aMax = (int)MathF.Ceiling((right - center.X) / 22f) + 1;
            int bMin = (int)MathF.Floor((top - center.Y) / 22f) - 1;
            int bMax = (int)MathF.Ceiling((bottom - center.Y) / 22f) + 1;

            Span<Vector2> a = stackalloc Vector2[MAX_CORNERS];
            Span<Vector2> b = stackalloc Vector2[MAX_CORNERS];
            int pieces = 0;

            for (int row = bMin; row <= bMax; row++)
            {
                for (int col = aMin; col <= aMax; col++)
                {
                    if (((col + row) & 1) != 0 || pieces == rows.Length)
                    {
                        continue;
                    }

                    float cx = center.X + col * 22;
                    float cy = center.Y + row * 22;

                    // Clockwise on screen (y down), like a sprite's triangles.
                    a[0] = new Vector2(cx, cy - 22);
                    a[1] = new Vector2(cx + 22, cy);
                    a[2] = new Vector2(cx, cy + 22);
                    a[3] = new Vector2(cx - 22, cy);

                    int n = 4;
                    n = Clip(a, n, b, 0, left, 1);
                    n = Clip(b, n, a, 0, right, -1);
                    n = Clip(a, n, b, 1, top, 1);
                    n = Clip(b, n, a, 1, bottom, -1);

                    if (n < 3 || Area(a.Slice(0, n)) < 0.5f)
                    {
                        continue;
                    }

                    rows[pieces] = row;
                    counts[pieces] = n;
                    a.Slice(0, n).CopyTo(corners.Slice(pieces * MAX_CORNERS));
                    pieces++;
                }
            }

            return pieces;
        }

        /// <summary>
        /// One step of Sutherland-Hodgman: keeps the part of polygon <paramref name="src"/> where
        /// axis <paramref name="axis"/> (0 x, 1 y) times <paramref name="sign"/> is at least
        /// <paramref name="limit"/> times <paramref name="sign"/>.
        /// </summary>
        private static int Clip(ReadOnlySpan<Vector2> src, int count, Span<Vector2> dst, int axis, float limit, int sign)
        {
            int n = 0;

            for (int i = 0; i < count; i++)
            {
                Vector2 p = src[i];
                Vector2 q = src[(i + 1) % count];
                float dp = ((axis == 0 ? p.X : p.Y) - limit) * sign;
                float dq = ((axis == 0 ? q.X : q.Y) - limit) * sign;

                if (dp >= 0f && n < MAX_CORNERS)
                {
                    dst[n++] = p;
                }

                if ((dp >= 0f) != (dq >= 0f) && n < MAX_CORNERS)
                {
                    dst[n++] = Vector2.Lerp(p, q, dp / (dp - dq));
                }
            }

            return n;
        }

        internal static float Area(ReadOnlySpan<Vector2> poly)
        {
            float sum = 0f;

            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 p = poly[i];
                Vector2 q = poly[(i + 1) % poly.Length];
                sum += p.X * q.Y - q.X * p.Y;
            }

            return MathF.Abs(sum) * 0.5f;
        }
    }
}
