// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// Where a door stands while it is shut: on the south edge of its tile, or on the east one. The step before it is on one side
    /// of that edge, the room on the other.
    /// </summary>
    internal readonly record struct Doorway(int X, int Y, sbyte Z, bool South);

    /// <summary>
    /// The doorways around the player, whose steps are kept clear of snow (WorldLight.fx Doorstep), whether the doors are open or shut.
    /// </summary>
    internal sealed class DoorMap
    {
        /// <summary>Tiles each way (WorldLight.fx DOOR_MAP).</summary>
        public const int SIZE = 72;

        /// <summary>
        /// Layers of the map, one under the other, each for the doors that stand within so many z: a storey, so that doors over one
        /// another are always on layers of their own (WorldLight.fx DOOR_LAYERS, DOOR_STOREY).
        /// </summary>
        public const int LAYERS = 13, STOREY = 20;

        // Its corner moves by this much at a time.
        private const int STEP = 8;

        // Doors come in sets of 16: eight ways to hang one, each shut and then open. The first four stand on a south edge.
        private const int SET = 16;

        private static readonly ushort[] _sets =
        {
            0x0675, 0x0685, 0x0695, 0x06A5, 0x06B5, 0x06C5, 0x06D5, 0x06E5, // of metal, bars, rattan and wood
            0x0824, 0x0839, 0x084C, 0x0866, // gates
            0x1FED, 0x367B, 0x368B // bars, crystal, shadow
        };

        // Opened, a door is put this many tiles from where it stood, to swing about its hinge.
        private static readonly (sbyte X, sbyte Y)[] _swings = { (-1, 1), (1, 1), (-1, 0), (1, -1), (1, 1), (1, -1), (0, 0), (0, -1) };

        // For each graphic, one more than its place in its set.
        private static readonly byte[] _places = Places();

        // All there are on this facet, as far as they have been seen: the server only tells of doors nearby, and a step
        // does not snow over because one walks away from it.
        private readonly HashSet<Doorway> _doorways = new HashSet<Doorway>();
        private bool _changed;
        private int _facet = -1;

        private static byte[] Places()
        {
            var places = new byte[0x10000];

            foreach (ushort first in _sets)
            {
                for (int i = 0; i < SET; i++)
                {
                    places[first + i] = (byte)(i + 1);
                }
            }

            return places;
        }

        // Tiles kept clear in front of a door: enough to meet the road most houses stand by.
        private const int STEPS = 2;

        // How near a door the shader looks whether a place is kept clear for it.
        private const int NEAR = 2;

        /// <summary>
        /// For each tile of each layer, red: 255 where it is kept clear; green: how far up in its layer its door stands, of
        /// <see cref="STOREY"/>, times red (so that it can be read in between two tiles). Blue, on the first layer: 255 within
        /// <see cref="NEAR"/> tiles of a door on any.
        /// </summary>
        public Color[] Tiles { get; } = new Color[SIZE * SIZE * LAYERS];

        /// <summary>Whether a tile is kept clear for a door that stands about as high as this.</summary>
        public bool IsClear(int x, int y, sbyte z) => Tiles[At(x - Corner.X, y - Corner.Y, z)].R != 0;

        private static int At(int x, int y, sbyte z) => (((z + 128) / STOREY * SIZE) + y) * SIZE + x;

        /// <summary>The tile the map begins with.</summary>
        public Point Corner { get; private set; }

        public bool IsEmpty => _doorways.Count == 0;

        /// <summary>The doorway of a door of one of the usual sets, open or shut, that is on this tile now. False for any other thing.</summary>
        public static bool TryFind(ushort graphic, int x, int y, sbyte z, out Doorway doorway)
        {
            int place = _places[graphic] - 1;
            doorway = default;

            if (place < 0)
            {
                return false;
            }

            (int byX, int byY) = (place & 1) != 0 ? _swings[place >> 1] : default;
            doorway = new Doorway(x - byX, y - byY, z, place < SET / 2);

            return true;
        }

        /// <summary>Whether something is a door of another kind. Not a secret one: a clear step would give it away.</summary>
        public static bool IsOtherDoor(ushort graphic, in StaticTiles data) =>
            data.IsDoor && _places[graphic] == 0 && data.Name != null
            && !data.Name.Contains("wall", StringComparison.OrdinalIgnoreCase) && !data.Name.Contains("secret", StringComparison.OrdinalIgnoreCase);

        /// <summary>Forgets the doorways of another facet than this.</summary>
        public void Enter(int facet)
        {
            if (facet != _facet)
            {
                _facet = facet;
                _changed |= _doorways.Count != 0;
                _doorways.Clear();
            }
        }

        /// <summary>A doorway there is: its step is clear from now on.</summary>
        public void Add(in Doorway doorway) => _changed |= _doorways.Add(doorway);

        /// <summary>Forgets the doorways up to so many tiles from the player that are not among those there are.</summary>
        public void Keep(HashSet<Doorway> thereAre, int playerX, int playerY, int within) =>
            _changed |= _doorways.RemoveWhere(d => Math.Max(Math.Abs(d.X - playerX), Math.Abs(d.Y - playerY)) <= within && !thereAre.Contains(d)) != 0;

        /// <summary>Around the player. True when <see cref="Tiles"/> or <see cref="Corner"/> are new.</summary>
        public bool Update(int playerX, int playerY)
        {
            var corner = new Point(Begin(playerX), Begin(playerY));

            if (!_changed && corner == Corner)
            {
                return false;
            }

            _changed = false;
            Corner = corner;
            Array.Clear(Tiles);

            foreach (Doorway d in _doorways)
            {
                Put(d.X, d.Y, d.Z);

                for (int step = 1; step <= STEPS; step++)
                {
                    Put(d.South ? d.X : d.X + step, d.South ? d.Y + step : d.Y, d.Z);
                }
            }

            return true;
        }

        private static int Begin(int at) => (at & ~(STEP - 1)) - (SIZE - STEP) / 2;

        private void Put(int x, int y, sbyte z)
        {
            x -= Corner.X;
            y -= Corner.Y;

            // Nothing at its rim, where one layer meets the next.
            if (x < 1 || y < 1 || x >= SIZE - 1 || y >= SIZE - 1)
            {
                return;
            }

            ref Color tile = ref Tiles[At(x, y, z)];

            // Of two doors the upper one, in whatever order they come.
            tile = new Color((byte)255, Math.Max(tile.G, (byte)MathF.Round(255f * ((z + 128) % STOREY) / STOREY)), tile.B, (byte)255);

            for (int nearY = Math.Max(y - NEAR, 0); nearY <= Math.Min(y + NEAR, SIZE - 1); nearY++)
            {
                for (int nearX = Math.Max(x - NEAR, 0); nearX <= Math.Min(x + NEAR, SIZE - 1); nearX++)
                {
                    Tiles[nearY * SIZE + nearX].B = 255;
                }
            }
        }
    }
}
