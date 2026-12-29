// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Materials
{
    /// <summary>Whether a wall piece lines up with the walls beside it: shut doors and corners where walls meet.</summary>
    internal static class WallLines
    {
        /// <summary>
        /// Whether a door on tile (x, y) is shut: a wall or another door stands on the same edge of a
        /// tile beside it, at its height. An open door swings out across the wall line, alone on its edge.
        /// </summary>
        public static bool LinedUp(ITilePieceSource source, List<TilePiece> scratch, int x, int y, in TilePiece door)
        {
            if (door.Edge == WallEdge.Corner || door.Edge == WallEdge.None)
            {
                return true;
            }

            return OnLine(source, scratch, x, y, door, door.Edge == WallEdge.South);
        }

        /// <summary>
        /// Whether a wall or door stands on the same edge line as <paramref name="piece"/> on tile
        /// (x, y), on a tile beside it along that line (the south line runs along x, the east line
        /// along y), at its height.
        /// </summary>
        public static bool OnLine(ITilePieceSource source, List<TilePiece> scratch, int x, int y, in TilePiece piece, bool south)
        {
            int top = piece.Z + Math.Max(1, (int)piece.Height);

            for (int side = -1; side <= 1; side += 2)
            {
                int nx = south ? x + side : x;
                int ny = south ? y : y + side;

                if (nx < 0 || ny < 0)
                {
                    continue;
                }

                scratch.Clear();
                source.Collect(nx, ny, scratch);

                foreach (TilePiece n in scratch)
                {
                    bool sameEdge = n.Edge == WallEdge.Corner || n.Edge == (south ? WallEdge.South : WallEdge.East);

                    if (n.Block == LightBlock.Edge && sameEdge && n.Z < top && n.Z + Math.Max(1, (int)n.Height) > piece.Z)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
