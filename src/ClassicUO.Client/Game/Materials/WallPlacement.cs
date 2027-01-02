// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Materials
{
    /// <summary>Which edge of its tile a wall piece stands on. UO walls stand on the front edges.</summary>
    internal enum WallEdge : byte
    {
        /// <summary>Not on an edge: a post, a pillar, an arch piece, a free-standing thing.</summary>
        None,

        /// <summary>The south edge (lower left of the tile's diamond on screen), between y and y + 1.</summary>
        South,

        /// <summary>The east edge (lower right of the diamond), between x and x + 1.</summary>
        East,

        /// <summary>Both front edges: a corner piece.</summary>
        Corner
    }

    /// <summary>
    /// Finds which front edge of its tile a wall piece stands on from its art. A tile's diamond is
    /// the bottom 44 rows of the art: its south edge runs from the west corner (left, 22 rows up)
    /// down to the south corner (bottom middle), its east edge from there up to the east corner.
    /// A wall on an edge fills, column by column, a strip as tall as its tiledata height standing
    /// on that line.
    /// </summary>
    internal static class WallPlacement
    {
        private const int TILE_WIDTH = 44;

        /// <summary>A column counts as wall when this share of its strip is opaque.</summary>
        private const float COLUMN_FILLED = 0.6f;

        /// <summary>An edge holds a wall when this share of its columns count.</summary>
        private const float EDGE_FILLED = 0.7f;

        /// <summary>
        /// The edge a piece <paramref name="tileHeight"/> z tall stands on, from its art's
        /// <paramref name="opaque"/> mask (<paramref name="width"/> by <paramref name="height"/>, row by row).
        /// </summary>
        public static WallEdge Classify(ReadOnlySpan<bool> opaque, int width, int height, int tileHeight)
        {
            if (width < 30 || width > 60 || height < TILE_WIDTH / 2 || opaque.Length < width * height)
            {
                return WallEdge.None;
            }

            int x0 = (width - TILE_WIDTH) / 2;
            int span = Math.Max(4, tileHeight * 4);

            float south = Score(opaque, width, height, x0, 1, 20, span, east: false);
            float east = Score(opaque, width, height, x0, 23, 42, span, east: true);

            bool s = south > EDGE_FILLED;
            bool e = east > EDGE_FILLED;

            return s && e ? WallEdge.Corner : s ? WallEdge.South : e ? WallEdge.East : WallEdge.None;
        }

        /// <summary>A z of height counts as filled across an edge from this share of the edge's columns.</summary>
        private const float ART_FILLED = 0.2f;

        /// <summary>
        /// The edges a piece <paramref name="tileHeight"/> z tall fills at any height at all, from its
        /// art's <paramref name="opaque"/> mask: an arch, too open for <see cref="Classify"/>, still
        /// fills its edge at its lintel. None when the art does not fit a tile.
        /// </summary>
        public static WallEdge ArtEdge(ReadOnlySpan<bool> opaque, int width, int height, int tileHeight)
        {
            if (width < 30 || width > 60 || height < TILE_WIDTH / 2 || opaque.Length < width * height || tileHeight <= 0)
            {
                return WallEdge.None;
            }

            bool s = FillsSome(opaque, width, height, tileHeight, east: false);
            bool e = FillsSome(opaque, width, height, tileHeight, east: true);

            return s && e ? WallEdge.Corner : s ? WallEdge.South : e ? WallEdge.East : WallEdge.None;
        }

        // A post's shaft is at most this wide, and its foot at most this far off its middle, in pixels.
        private const int POST_WIDTH = 30, POST_LEAN = 4;

        /// <summary>
        /// Whether a wall piece's art is a post or a column: narrow, standing on the point of its foot,
        /// rather than running along an edge.
        /// </summary>
        public static bool IsPost(ReadOnlySpan<bool> opaque, int width, int height)
        {
            if (width <= 0 || height <= 0 || opaque.Length < width * height)
            {
                return false;
            }

            int first = -1, foot = -1, narrow = 0, rows = 0, left = width, right = -1;

            for (int y = 0; y < height; y++)
            {
                int low = -1, high = -1;

                for (int x = 0; x < width; x++)
                {
                    if (opaque[y * width + x])
                    {
                        low = low < 0 ? x : low;
                        high = x;
                    }
                }

                if (low < 0)
                {
                    continue;
                }

                first = first < 0 ? y : first;
                foot = low + high;
                rows++;
                narrow += high - low < POST_WIDTH ? 1 : 0;
                left = Math.Min(left, low);
                right = Math.Max(right, high);
            }

            return rows >= TILE_WIDTH && narrow > rows * 0.7f && Math.Abs(foot - left - right) <= POST_LEAN * 2;
        }

        // A piece on the back half of its tile: how high its foot is over the bottom of its art, and how far to a side, in pixels.
        private const int BACK_FOOT = 11, BACK_SLACK = 2;

        /// <summary>
        /// Which way a low wall piece runs that stands on the back half of its tile, its front through the tile's middle: battlements,
        /// drawn so on the sides of a wall seen from inside. Its edge as if it stood in front; None for all other pieces.
        /// </summary>
        public static WallEdge BackEdge(ReadOnlySpan<bool> opaque, int width, int height, int tileHeight)
        {
            if (width < 40 || width > 48 || height < TILE_WIDTH || opaque.Length < width * height || tileHeight <= 0 || height > tileHeight * 4 + TILE_WIDTH + 6)
            {
                return WallEdge.None;
            }

            int left = -1, right = -1, x0 = (width - TILE_WIDTH) / 2;

            // The lowest pixel of each half of the art.
            for (int y = height - 1; y >= 0 && (left < 0 || right < 0); y--)
            {
                int l = Middle(opaque.Slice(y * width, width), 0, x0 + 22), r = Middle(opaque.Slice(y * width, width), x0 + 22, width);
                left = left < 0 && l >= 0 ? y * width + l : left;
                right = right < 0 && r >= 0 ? y * width + r : right;
            }

            bool south = IsFoot(right, x0 + 22 + BACK_FOOT), east = IsFoot(left, x0 + 22 - BACK_FOOT);

            return south && east ? WallEdge.Corner : south && left / width < right / width ? WallEdge.South : east && right / width < left / width ? WallEdge.East : WallEdge.None;

            bool IsFoot(int at, int x) => at >= 0 && Math.Abs(at % width - x) <= BACK_SLACK && Math.Abs(height - 1 - at / width - BACK_FOOT) <= BACK_SLACK;
        }

        // The middle of what is opaque of a row, -1 for nothing.
        private static int Middle(ReadOnlySpan<bool> row, int from, int to)
        {
            int low = row.Slice(from, to - from).IndexOf(true), high = row.Slice(from, to - from).LastIndexOf(true);

            return low < 0 ? -1 : from + (low + high) / 2;
        }

        /// <summary>The usual opening of a window over its foot, in z: that of the art's window walls.</summary>
        public const int SILL = 4, HEAD = 14;

        /// <summary>Clear pixels one above the other that count as part of an opening.</summary>
        private const int LEAST_GAP = 3;

        /// <summary>
        /// Where in a window <paramref name="tileHeight"/> z tall light gets through, in z over its
        /// foot: the usual place, and as far under and over it as its art's <paramref name="opaque"/> mask
        /// is clear with wall round it. The clear part alone is too little: seen from above, the
        /// ledge of a thick wall hides the opening's foot, and stained glass is painted.
        /// </summary>
        public static (int Sill, int Head) Opening(ReadOnlySpan<bool> opaque, int width, int height, int tileHeight)
        {
            int low = int.MaxValue, high = 0;

            for (int x = 0; x < width && opaque.Length >= width * height; x++)
            {
                int foot = -1, last = -1;

                for (int y = height - 1; y >= 0; y--)
                {
                    if (!opaque[y * width + x])
                    {
                        continue;
                    }

                    foot = foot < 0 ? y : foot;

                    // Clear from last - 1 up to y + 1.
                    if (last >= 0 && last - y > LEAST_GAP)
                    {
                        low = Math.Min(low, foot - last + 1);
                        high = Math.Max(high, foot - y);
                    }

                    last = y;
                }
            }

            int sill = Math.Min(low, SILL * 4), head = Math.Max(high, HEAD * 4);

            return (Math.Max(1, (int)MathF.Round(sill / 4f)), Math.Min(tileHeight - 1, (int)MathF.Round(head / 4f)));
        }

        // How far over the far edges of its tile art must reach to count as rising above it, in pixels.
        private const float FLAT_SLACK = 2f;

        /// <summary>
        /// The share of a piece's art, 0 to 1, that lies over the far edges of its tile. Lying flat it
        /// would be on the tiles behind; a flower or a curtain, with no height in tiledata, stands up.
        /// </summary>
        public static float Rising(ReadOnlySpan<bool> opaque, int width, int height)
        {
            if (width <= 0 || height <= 0 || opaque.Length < width * height)
            {
                return 0f;
            }

            int on = 0, over = 0;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (opaque[y * width + x])
                    {
                        on++;

                        if (y < height - TILE_WIDTH + MathF.Abs(x + 0.5f - width * 0.5f) - FLAT_SLACK)
                        {
                            over++;
                        }
                    }
                }
            }

            return on == 0 ? 0f : over / (float)on;
        }

        /// <summary>Whether some z of height (four rows of art over the edge's line) is filled across enough of the edge.</summary>
        private static bool FillsSome(ReadOnlySpan<bool> opaque, int width, int height, int tileHeight, bool east)
        {
            int x0 = (width - TILE_WIDTH) / 2;
            int c0 = east ? 23 : 1, c1 = east ? 42 : 20;

            for (int z = 0; z < tileHeight; z++)
            {
                int filled = 0;

                for (int c = c0; c <= c1; c++)
                {
                    int x = c + x0;
                    int baseRow = (int)MathF.Round(BaseRow(c, height, east));

                    for (int k = 0; k < 4 && x >= 0 && x < width; k++)
                    {
                        int y = baseRow - z * 4 - k;

                        if (y >= 0 && y < height && opaque[y * width + x])
                        {
                            filled++;

                            break;
                        }
                    }
                }

                if (filled / (float)(c1 - c0 + 1) >= ART_FILLED)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Row of the line a wall on the south or east edge stands on, at diamond column <paramref name="c"/>.</summary>
        internal static float BaseRow(int c, int height, bool east)
        {
            const float slope = 22f / 21.5f;

            return east ? height - 1 - (c - 22) * slope : height - 23 + c * slope;
        }

        private static float Score(ReadOnlySpan<bool> opaque, int width, int height, int x0, int c0, int c1, int span, bool east)
        {
            int columns = 0;
            int filled = 0;

            for (int c = c0; c <= c1; c++)
            {
                int x = c + x0;
                int baseRow = (int)MathF.Round(BaseRow(c, height, east));
                int on = 0;

                for (int r = 0; r < span; r++)
                {
                    int y = baseRow - r;

                    if (x >= 0 && x < width && y >= 0 && y < height && opaque[y * width + x])
                    {
                        on++;
                    }
                }

                columns++;

                if (on > COLUMN_FILLED * span)
                {
                    filled++;
                }
            }

            return columns == 0 ? 0f : filled / (float)columns;
        }
    }
}
