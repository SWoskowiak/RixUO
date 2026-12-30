// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// Doors stand on an edge of their tile, not its middle, and most on a front edge: the panel's
    /// foot is at the tile's front corner. Sorted like anything else on the tile (by its centre and
    /// height) a door went behind what stands higher on the same tile, so a vase on a side table
    /// or a wall torch beside the doorway was drawn over the open door. A door standing on a front
    /// edge is moved forward by a little over half a tile: in front of what is on its own tile,
    /// still behind what is on the tiles in front of it. Some doors, the iron ones above all, are
    /// taller than a storey: the rows that reach the floor or roof above stay behind it, or the top
    /// of the door shows on the roof (see <see cref="UnderStorey"/>).
    /// </summary>
    internal static class DoorDepth
    {
        /// <summary>The edge of its tile a door stands on.</summary>
        internal enum Edge : byte
        {
            Unknown,
            NoDoor,
            Front,
            Back
        }

        /// <summary>Depth added to a door on a front edge (one tile row is 1).</summary>
        public const float FRONT_EDGE_BIAS = 0.6f;

        /// <summary>
        /// A panel whose lowest pixel is at most this far above the art's bottom row stands on a
        /// front edge (the bottom row is the tile's front corner, 22 px below its centre).
        /// </summary>
        internal const int MAX_FOOT_RISE = 11;

        private static readonly Edge[] _edges = new Edge[0x10000];

        /// <summary>
        /// Depth to add when drawing <paramref name="graphic"/>, whose art is
        /// <paramref name="artHeight"/> rows tall: <see cref="FRONT_EDGE_BIAS"/> for a door
        /// standing on a front edge of its tile, else 0. Call once the art has been loaded.
        /// </summary>
        public static float Bias(ushort graphic, int artHeight) => EdgeOf(graphic, artHeight) == Edge.Front ? FRONT_EDGE_BIAS : 0f;

        /// <summary>The edge <paramref name="graphic"/> stands on if it is a door, once its art has been loaded.</summary>
        public static Edge EdgeOf(ushort graphic, int artHeight)
        {
            Edge edge = _edges[graphic];

            if (edge == Edge.Unknown)
            {
                StaticTiles[] data = Client.Game.UO.FileManager.TileData.StaticData;

                if (graphic >= data.Length || !data[graphic].IsDoor)
                {
                    edge = Edge.NoDoor;
                }
                else
                {
                    var bounds = Client.Game.UO.Arts.GetRealArtBounds(graphic);

                    if (bounds.Width <= 0 || bounds.Height <= 0)
                    {
                        return Edge.Unknown; // art not loaded yet: ask again next time
                    }

                    edge = StandsOnFrontEdge(bounds.Bottom, artHeight) ? Edge.Front : Edge.Back;
                }

                _edges[graphic] = edge;
            }

            return edge;
        }

        /// <summary>
        /// How the storey above a door, on its own tile, covers it. Storeys hidden while you are inside cover
        /// nothing, unless <paramref name="hiddenStoreys"/>.
        /// </summary>
        /// <param name="floor">How many z above the door the lowest floor or roof is, 0 for none.</param>
        /// <param name="bias">The depth to add to the rows that reach the storey, in place of the usual one.</param>
        /// <returns>How many rows from the top of the art reach it, 0 when none do.</returns>
        public static int UnderStorey(GameObject door, int artHeight, bool hiddenStoreys, out int floor, out float bias)
        {
            bias = FRONT_EDGE_BIAS;
            floor = 0;
            int rows = 0;

            if (door?.World?.Map == null)
            {
                return 0;
            }

            for (GameObject o = door.World.Map.GetTile(door.X, door.Y, false); o != null; o = o.TNext)
            {
                int dz = o.Z - door.Z;

                if (o == door || !hiddenStoreys && o.Z >= GameObject.DrawnBelowZ || RowsAtStorey(artHeight, dz) == 0)
                {
                    continue;
                }

                bool wall, storey;

                switch (o)
                {
                    case Static s:
                        wall = s.ItemData.IsWall;
                        storey = s.ItemData.IsRoof || GameObject.IsStoreyPiece(s.ItemData.Flags, 0);

                        break;

                    case Multi m:
                        wall = m.ItemData.IsWall;
                        // a roof counts here like any floor
                        storey = GameObject.IsStoreyPiece(m.ItemData.IsRoof ? TileFlag.Surface : m.ItemData.Flags, m.State);

                        break;

                    default:
                        continue;
                }

                if (!storey)
                {
                    continue;
                }

                rows = Math.Max(rows, RowsAtStorey(artHeight, dz));
                bias = Math.Min(bias, BiasUnder(o.PriorityZ - door.PriorityZ));

                if (!wall && (floor == 0 || dz < floor))
                {
                    floor = dz;
                }
            }

            return rows;
        }

        /// <summary>
        /// Rows at the top of a door standing higher than a floor <paramref name="floor"/> z above it: nothing of
        /// what is under the floor is that high on screen, 22 px more on a back edge. They are not drawn.
        /// </summary>
        internal static int RowsOverFloor(int artHeight, int floor, Edge edge)
        {
            int highest = floor * 4 + (edge == Edge.Back ? 22 : 0); // over the tile's centre, 22 px from the bottom

            return floor < GameObject.MIN_STOREY_GAP ? 0 : Math.Clamp(artHeight - 22 - highest, 0, artHeight);
        }

        /// <summary>
        /// The two parts a door under a storey is drawn in. The top <paramref name="top"/> rows, less the first
        /// <paramref name="over"/>, get <paramref name="under"/> added to their depth, the rest
        /// <paramref name="forward"/>. On a back edge the top lies over the tile behind: it stays behind the floor
        /// there too.
        /// </summary>
        public static void Split(GameObject door, Edge edge, int artHeight, out int over, out int top, out float under, out float forward)
        {
            forward = edge == Edge.Front ? FRONT_EDGE_BIAS : 0f;
            top = UnderStorey(door, artHeight, false, out int floor, out under);
            over = RowsOverFloor(artHeight, floor, edge);

            if (edge == Edge.Back)
            {
                if (floor == 0)
                {
                    top = 0;
                }

                under -= 1f;
            }
        }

        /// <summary>
        /// Rows from the top of art <paramref name="artHeight"/> rows tall that are high enough on screen to
        /// overlap a floor <paramref name="floorDz"/> z above it, whose front corner is 22 px below its centre.
        /// </summary>
        internal static int RowsAtStorey(int artHeight, int floorDz)
        {
            return floorDz < GameObject.MIN_STOREY_GAP ? 0 : Math.Clamp(artHeight - floorDz * 4, 0, artHeight);
        }

        /// <summary>Just behind something sorted <paramref name="priority"/> z higher on the same tile.</summary>
        internal static float BiasUnder(int priority)
        {
            return Math.Clamp(priority * 0.01f - 0.005f, 0f, FRONT_EDGE_BIAS);
        }

        /// <summary>
        /// True if a door whose lowest opaque row is <paramref name="lowestRow"/> in art
        /// <paramref name="artHeight"/> rows tall stands on a front edge of its tile.
        /// </summary>
        internal static bool StandsOnFrontEdge(int lowestRow, int artHeight)
        {
            return artHeight - 1 - lowestRow <= MAX_FOOT_RISE;
        }
    }
}
