// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How far the nearest thing of some kind is from each tile of a map. The shaders use it to pass over what cannot matter
    /// at a place: the walk of light over tiles with nothing in its way, and the snow at roads, banks and doors far from any.
    /// </summary>
    internal static class Nearest
    {
        /// <summary>
        /// Turns a map <paramref name="size"/> tiles a side, 0 where the thing is and 255 elsewhere, into tiles to the nearest one,
        /// along or across, whichever is more (255: that or farther).
        /// </summary>
        public static void Fill(byte[] away, int size)
        {
            for (int y = 0, at = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++, at++)
                {
                    int least = away[at];

                    if (least != 0)
                    {
                        least = x > 0 ? Math.Min(least, away[at - 1] + 1) : least;

                        if (y > 0)
                        {
                            least = Math.Min(least, away[at - size] + 1);
                            least = x > 0 ? Math.Min(least, away[at - size - 1] + 1) : least;
                            least = x < size - 1 ? Math.Min(least, away[at - size + 1] + 1) : least;
                        }

                        away[at] = (byte)least;
                    }
                }
            }

            for (int y = size - 1, at = size * size - 1; y >= 0; y--)
            {
                for (int x = size - 1; x >= 0; x--, at--)
                {
                    int least = away[at];

                    if (least != 0)
                    {
                        least = x < size - 1 ? Math.Min(least, away[at + 1] + 1) : least;

                        if (y < size - 1)
                        {
                            least = Math.Min(least, away[at + size] + 1);
                            least = x < size - 1 ? Math.Min(least, away[at + size + 1] + 1) : least;
                            least = x > 0 ? Math.Min(least, away[at + size - 1] + 1) : least;
                        }

                        away[at] = (byte)least;
                    }
                }
            }
        }
    }
}
