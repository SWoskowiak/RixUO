// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// Whether something stands right in front of a window, covering it: a fireplace's chimney or
    /// a tall bookcase against it. The window's glow is a light-map pool with no depth, so it would
    /// light up whatever covers the window; a covered window does not glow.
    /// </summary>
    internal static class WindowCover
    {
        /// <summary>Height (z) a piece needs to cover a window.</summary>
        public const int MIN_HEIGHT = 10;

        /// <summary>How far (z) a piece may stand from the window's base and still be on its floor.</summary>
        public const int FLOOR_SLACK = 5;

        /// <summary>
        /// The tiles in front of a window, which cover it on screen: south of it in a wall running
        /// along x, east of it in a wall running along y, both for a window with no wall beside it.
        /// At a corner (wall both ways) the next wall piece is in front, so neither is checked.
        /// </summary>
        public static (bool South, bool East) FrontTiles(bool wallAlongX, bool wallAlongY)
        {
            if (wallAlongX && wallAlongY)
            {
                return (false, false);
            }

            return (wallAlongX || !wallAlongY, wallAlongY || !wallAlongX);
        }

        /// <summary>A wall or window piece on the window's floor beside it: tells which way the wall runs.</summary>
        public static bool IsWallPiece(TileFlag flags, int pieceZ, int windowZ)
        {
            return (flags & (TileFlag.Wall | TileFlag.Window)) != 0 && System.Math.Abs(pieceZ - windowZ) <= FLOOR_SLACK;
        }

        /// <summary>A solid piece standing on the window's floor, tall enough to cover it.</summary>
        public static bool Covers(TileFlag flags, byte height, int pieceZ, int windowZ)
        {
            if ((flags & (TileFlag.Window | TileFlag.Door)) != 0 || height < MIN_HEIGHT)
            {
                return false;
            }

            if ((flags & (TileFlag.Wall | TileFlag.Impassable)) == 0)
            {
                return false;
            }

            return pieceZ >= windowZ - FLOOR_SLACK && pieceZ <= windowZ + FLOOR_SLACK * 2;
        }
    }
}
