// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Plants
{
    /// <summary>
    /// A piece of a plant that moves by itself: a flower, or a few stalks of a thicket. <paramref name="Bounds"/> is where it is in the
    /// art, <paramref name="Parts"/> are the rectangles to draw for it, from above to below, with nothing of another piece in them.
    /// </summary>
    internal sealed record PlantPiece(Rectangle Bounds, Rectangle[] Parts);

    /// <summary>Cuts a plant's art into pieces that can move by themselves.</summary>
    internal static class PlantPieces
    {
        // Pixels so far apart still belong together. What is wider than WIDE is cut upright, into pieces about SLICE wide, where the
        // least is cut through, and each keeps OVERLAP columns of the next, to leave no hole when they part.
        private const int NEAR = 2, WIDE = 20, SLICE = 11, OVERLAP = 2;

        // A piece of fewer pixels goes along with the one next to it, if there is one this near.
        private const int TINY = 7, BESIDE = 4;

        public static PlantPiece[] Of(ReadOnlySpan<uint> pixels, int width, int height)
        {
            var owner = new int[width * height];
            var all = new List<List<int>>();

            for (int i = 0; i < owner.Length; i++)
            {
                if (pixels[i] != 0 && owner[i] == 0)
                {
                    all.Add(Flood(pixels, width, height, owner, i, all.Count + 1));
                }
            }

            Join(all, width);
            var cut = new List<List<int>>();

            foreach (List<int> piece in all)
            {
                Slice(piece, width, cut);
            }

            // Whose each pixel is; those of an overlap are of two.
            Array.Clear(owner);

            for (int n = 0; n < cut.Count; n++)
            {
                foreach (int i in cut[n])
                {
                    owner[i] = n + 1;
                }
            }

            var pieces = new PlantPiece[cut.Count];

            for (int n = 0; n < pieces.Length; n++)
            {
                pieces[n] = Cover(cut[n], owner, width);
            }

            return pieces;
        }

        private static List<int> Flood(ReadOnlySpan<uint> pixels, int width, int height, int[] owner, int from, int id)
        {
            var found = new List<int> { from };
            owner[from] = id;

            for (int next = 0; next < found.Count; next++)
            {
                int x = found[next] % width, y = found[next] / width;

                for (int v = Math.Max(0, y - NEAR); v <= Math.Min(height - 1, y + NEAR); v++)
                {
                    for (int u = Math.Max(0, x - NEAR); u <= Math.Min(width - 1, x + NEAR); u++)
                    {
                        int i = v * width + u;

                        if (pixels[i] != 0 && owner[i] == 0)
                        {
                            owner[i] = id;
                            found.Add(i);
                        }
                    }
                }
            }

            return found;
        }

        private static Rectangle BoundsOf(List<int> piece, int width)
        {
            int left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;

            foreach (int i in piece)
            {
                (left, right) = (Math.Min(left, i % width), Math.Max(right, i % width));
                (top, bottom) = (Math.Min(top, i / width), Math.Max(bottom, i / width));
            }

            return new Rectangle(left, top, right - left + 1, bottom - top + 1);
        }

        private static void Join(List<List<int>> all, int width)
        {
            for (int n = all.Count - 1; n >= 0; n--)
            {
                if (all[n].Count >= TINY)
                {
                    continue;
                }

                Rectangle around = BoundsOf(all[n], width);
                around.Inflate(BESIDE, BESIDE);
                int to = all.FindIndex(o => o != all[n] && o.Count >= TINY && o.Exists(i => around.Contains(i % width, i / width)));

                if (to >= 0)
                {
                    all[to].AddRange(all[n]);
                    all.RemoveAt(n);
                }
            }
        }

        private static void Slice(List<int> piece, int width, List<List<int>> into)
        {
            Rectangle bounds = BoundsOf(piece, width);

            if (bounds.Width <= WIDE)
            {
                into.Add(piece);

                return;
            }

            var thick = new int[bounds.Width];

            foreach (int i in piece)
            {
                thick[i % width - bounds.X]++;
            }

            int slices = (int)MathF.Round(bounds.Width / (float)SLICE), from = 0;

            for (int n = 1; n <= slices; n++)
            {
                int to = bounds.Width;

                if (n < slices)
                {
                    to = n * bounds.Width / slices;

                    for (int near = -3, mid = to; near <= 3; near++)
                    {
                        to = thick[mid + near] < thick[to] ? mid + near : to;
                    }
                }

                int first = bounds.X + from, end = bounds.X + to + (n < slices ? OVERLAP : 0);
                List<int> slice = piece.FindAll(i => i % width >= first && i % width < end);

                if (slice.Count != 0)
                {
                    into.Add(slice);
                }

                from = to;
            }
        }

        // As few rectangles as hold all of a piece and nothing of another.
        private static PlantPiece Cover(List<int> piece, int[] owner, int width)
        {
            Rectangle bounds = BoundsOf(piece, width);
            var mine = new HashSet<int>(piece);
            var parts = new List<Rectangle>();
            var open = new List<Rectangle>();

            bool Free(int x, int y) => owner[y * width + x] == 0 || mine.Contains(y * width + x);

            for (int y = bounds.Top; y < bounds.Bottom; y++)
            {
                var row = new List<Rectangle>();

                for (int x = bounds.Left; x < bounds.Right; x++)
                {
                    if (!mine.Contains(y * width + x))
                    {
                        continue;
                    }

                    int last = x;

                    for (int u = x + 1; u < bounds.Right && Free(u, y); u++)
                    {
                        last = mine.Contains(y * width + u) ? u : last;
                    }

                    row.Add(new Rectangle(x, y, last - x + 1, 1));
                    x = last;
                }

                // Goes on with the one above where what both take in is free.
                for (int n = 0; n < row.Count; n++)
                {
                    int above = open.FindIndex(o => o.Left < row[n].Right && row[n].Left < o.Right && IsFree(Rectangle.Union(o, row[n])));

                    if (above >= 0)
                    {
                        row[n] = Rectangle.Union(open[above], row[n]);
                        open.RemoveAt(above);
                    }
                }

                parts.AddRange(open);
                open = row;
            }

            parts.AddRange(open);

            return new PlantPiece(bounds, parts.ToArray());

            bool IsFree(Rectangle r)
            {
                for (int y = r.Top; y < r.Bottom; y++)
                {
                    for (int x = r.Left; x < r.Right; x++)
                    {
                        if (!Free(x, y))
                        {
                            return false;
                        }
                    }
                }

                return true;
            }
        }
    }
}
