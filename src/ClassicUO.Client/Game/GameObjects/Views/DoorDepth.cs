// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// Doors stand on an edge of their tile, not its middle, and most on a front edge: the panel's
    /// foot is at the tile's front corner. Sorted like anything else on the tile (by its centre and
    /// height) a door went behind what stands higher on the same tile, so a vase on a side table
    /// or a wall torch beside the doorway was drawn over the open door. A door standing on a front
    /// edge is moved forward by a little over half a tile: in front of what is on its own tile,
    /// still behind what is on the tiles in front of it.
    /// </summary>
    internal static class DoorDepth
    {
        /// <summary>Depth added to a door on a front edge (one tile row is 1).</summary>
        public const float FRONT_EDGE_BIAS = 0.6f;

        /// <summary>
        /// A panel whose lowest pixel is at most this far above the art's bottom row stands on a
        /// front edge (the bottom row is the tile's front corner, 22 px below its centre).
        /// </summary>
        internal const int MAX_FOOT_RISE = 11;

        // 0 not yet known, 1 front edge, 2 not.
        private static readonly byte[] _state = new byte[0x10000];

        /// <summary>
        /// Depth to add when drawing <paramref name="graphic"/>, whose art is
        /// <paramref name="artHeight"/> rows tall: <see cref="FRONT_EDGE_BIAS"/> for a door
        /// standing on a front edge of its tile, else 0. Call once the art has been loaded.
        /// </summary>
        public static float Bias(ushort graphic, int artHeight)
        {
            byte state = _state[graphic];

            if (state == 0)
            {
                StaticTiles[] data = Client.Game.UO.FileManager.TileData.StaticData;

                if (graphic >= data.Length || !data[graphic].IsDoor)
                {
                    state = 2;
                }
                else
                {
                    var bounds = Client.Game.UO.Arts.GetRealArtBounds(graphic);

                    if (bounds.Width <= 0 || bounds.Height <= 0)
                    {
                        return 0f; // art not loaded yet: ask again next time
                    }

                    state = StandsOnFrontEdge(bounds.Bottom, artHeight) ? (byte)1 : (byte)2;
                }

                _state[graphic] = state;
            }

            return state == 1 ? FRONT_EDGE_BIAS : 0f;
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
