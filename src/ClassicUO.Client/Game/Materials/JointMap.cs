// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// Where the planks of docks and bridges lie right beside cobbles, dirt or grass, for the snow there (WorldLight.fx Joint): the two
    /// hold it differently, and it would end in a line between them. It begins where <see cref="RoadMap"/> does and is as large.
    /// </summary>
    internal sealed class JointMap
    {
        private const int SIZE = RoadMap.SIZE;

        /// <summary>The furthest from a joint, and from a house, that is told apart, in tiles (WorldLight.fx JOINT_FAR).</summary>
        public const float FAR = 2.5f;

        private const int AROUND = 3;

        // A deck this much (z) over the land beside it, or under it, does not meet it.
        private const int HIGH = 8;

        private enum Lies : byte
        {
            Other,
            Ground,
            Planks
        }

        private readonly Lies[] _lies = new Lies[SIZE * SIZE];
        private readonly bool[] _near = new bool[SIZE * SIZE], _meets = new bool[SIZE * SIZE];

        /// <summary>
        /// For each tile, red: how far its middle is from the joint, from -<see cref="FAR"/> to <see cref="FAR"/>, over 0 on planks;
        /// green: its z, from -128; blue: how far it is from a house, of <see cref="FAR"/>; alpha: 255 where a joint is near.
        /// </summary>
        public Color[] Tiles { get; } = new Color[SIZE * SIZE];

        /// <summary>Makes the map from those of the roads and the land. False when there is no joint on it.</summary>
        public bool Fill(RoadMap roads, LandMap lands)
        {
            Array.Clear(_near);
            Array.Clear(_meets);

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = y * SIZE + x;
                    Color land = lands.Tiles[at];
                    _lies[at] = roads.IsBuiltOn(x, y) ? Lies.Other
                        : roads.IsPlanks(x, y) ? Lies.Planks
                        : land.A != 0 && land.R == 0 ? Lies.Ground : Lies.Other;

                    Tiles[at] = new Color((byte)0, roads.HeightAt(x, y), (byte)255, (byte)0);
                }
            }

            // Most places have no planks, and need not be looked at any further.
            for (int i = 0; i < _lies.Length; i++)
            {
                if (_lies[i] == Lies.Planks)
                {
                    Mark(_near, i % SIZE, i / SIZE, AROUND);
                }
            }

            bool any = false;

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = y * SIZE + x;

                    if (!_near[at])
                    {
                        continue;
                    }

                    Measure(x, y, roads, out float joint, out float house);

                    if (joint < FAR)
                    {
                        any = true;
                        Mark(_meets, x, y, 1);
                    }

                    ref Color tile = ref Tiles[at];
                    tile.R = (byte)MathF.Round((_lies[at] == Lies.Planks ? FAR + joint : FAR - joint) / (FAR * 2f) * 255f);
                    tile.B = (byte)MathF.Round(house / FAR * 255f);
                }
            }

            for (int i = 0; any && i < Tiles.Length; i++)
            {
                Tiles[i].A = _meets[i] ? (byte)255 : (byte)0;
            }

            return any;
        }

        // How far from the middle of a tile the nearest of the other kind begins, and the nearest house.
        private void Measure(int x, int y, RoadMap roads, out float joint, out float house)
        {
            Lies own = _lies[y * SIZE + x], other = own == Lies.Planks ? Lies.Ground : Lies.Planks;
            int height = roads.HeightAt(x, y);
            joint = house = FAR;

            for (int toY = Math.Max(y - AROUND, 0); toY <= Math.Min(y + AROUND, SIZE - 1); toY++)
            {
                for (int toX = Math.Max(x - AROUND, 0); toX <= Math.Min(x + AROUND, SIZE - 1); toX++)
                {
                    bool meets = own != Lies.Other && _lies[toY * SIZE + toX] == other && Math.Abs(roads.HeightAt(toX, toY) - height) <= HIGH;
                    bool built = roads.IsHouse(toX, toY);

                    if (!meets && !built)
                    {
                        continue;
                    }

                    float dx = Math.Max(0f, Math.Abs(toX - x) - 0.5f), dy = Math.Max(0f, Math.Abs(toY - y) - 0.5f), away = MathF.Sqrt(dx * dx + dy * dy);
                    joint = meets ? Math.Min(joint, away) : joint;
                    house = built ? Math.Min(house, away) : house;
                }
            }
        }

        private static void Mark(bool[] marks, int x, int y, int around)
        {
            for (int toY = Math.Max(y - around, 0); toY <= Math.Min(y + around, SIZE - 1); toY++)
            {
                Array.Fill(marks, true, toY * SIZE + Math.Max(x - around, 0), Math.Min(x + around, SIZE - 1) - Math.Max(x - around, 0) + 1);
            }
        }
    }
}
