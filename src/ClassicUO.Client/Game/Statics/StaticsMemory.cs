// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.Data;

namespace ClassicUO.Game.Statics
{
    /// <summary>A piece of a house its owner designed. X and Y count from the house's own tile, Z does not.</summary>
    internal readonly record struct HousePiece(ushort Graphic, ushort Hue, short X, short Y, sbyte Z, bool Custom);

    /// <summary>A thing the server told of that stays where it is: a door, a wall torch, a house. Never changed once made.</summary>
    internal sealed class RememberedStatic
    {
        public uint Serial { get; init; }
        public ushort Graphic { get; init; }
        public ushort Hue { get; init; }
        public ushort X { get; init; }
        public ushort Y { get; init; }
        public sbyte Z { get; init; }
        public ushort Amount { get; init; }
        public byte LightId { get; init; }
        public Flags Flags { get; init; }
        public bool IsHouse { get; init; }

        /// <summary>Which version of its design a house has (<see cref="Design"/>).</summary>
        public uint Revision { get; init; }

        /// <summary>All pieces of a house its owner designed; null for one that is as the game's files have it.</summary>
        public HousePiece[] Design { get; init; }

        public int DistanceTo(int x, int y) => Math.Max(Math.Abs(X - x), Math.Abs(Y - y));

        public bool IsSamePlace(RememberedStatic other) =>
            other != null && Graphic == other.Graphic && X == other.X && Y == other.Y && Z == other.Z;
    }

    /// <summary>What a facet is remembered to have, apart from what the server tells of right now.</summary>
    internal sealed class StaticsMemory
    {
        /// <summary>How long the server may take to tell of something that should be in its range, in milliseconds, before it counts as gone.</summary>
        public const uint GRACE = 3000;

        // Tiles to a side of the blocks things are looked up by, as a power of two.
        private const int BLOCK = 4;

        private readonly Dictionary<uint, RememberedStatic> _all = new Dictionary<uint, RememberedStatic>();
        private readonly Dictionary<int, List<RememberedStatic>> _blocks = new Dictionary<int, List<RememberedStatic>>();
        private readonly HashSet<uint> _removed = new HashSet<uint>();
        private readonly List<RememberedStatic> _near = new List<RememberedStatic>();
        private Dictionary<uint, uint> _awaited = new Dictionary<uint, uint>();
        private Dictionary<uint, uint> _awaitedBefore = new Dictionary<uint, uint>();

        public int Count => _all.Count;

        public IReadOnlyCollection<RememberedStatic> All => _all.Values;

        /// <summary>What was taken out and not put back: not to be read from the file again.</summary>
        public IReadOnlyCollection<uint> Removed => _removed;

        public bool Contains(uint serial) => _all.ContainsKey(serial);

        public void Put(RememberedStatic it)
        {
            Remove(it.Serial);
            _removed.Remove(it.Serial);
            _all[it.Serial] = it;
            int block = BlockOf(it.X >> BLOCK, it.Y >> BLOCK);

            if (!_blocks.TryGetValue(block, out List<RememberedStatic> list))
            {
                _blocks[block] = list = new List<RememberedStatic>();
            }

            list.Add(it);
        }

        /// <summary>Takes one out; null when it was not in there.</summary>
        public RememberedStatic Remove(uint serial)
        {
            _removed.Add(serial);

            if (!_all.Remove(serial, out RememberedStatic it))
            {
                return null;
            }

            int block = BlockOf(it.X >> BLOCK, it.Y >> BLOCK);
            List<RememberedStatic> list = _blocks[block];
            list.Remove(it);

            if (list.Count == 0)
            {
                _blocks.Remove(block);
            }

            return it;
        }

        /// <summary>Adds all within so many tiles to <paramref name="into"/>.</summary>
        public void AddNear(int x, int y, int within, List<RememberedStatic> into)
        {
            int maxX = (x + within) >> BLOCK, maxY = (y + within) >> BLOCK;

            for (int bx = Math.Max(0, x - within) >> BLOCK; bx <= maxX; bx++)
            {
                for (int by = Math.Max(0, y - within) >> BLOCK; by <= maxY; by++)
                {
                    if (!_blocks.TryGetValue(BlockOf(bx, by), out List<RememberedStatic> list))
                    {
                        continue;
                    }

                    foreach (RememberedStatic it in list)
                    {
                        if (it.DistanceTo(x, y) <= within)
                        {
                            into.Add(it);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Adds to <paramref name="into"/> what is not there any more: it has been within so many tiles of the player for
        /// <see cref="GRACE"/>, where the server tells of all there is, and it told of no such thing.
        /// </summary>
        public void AddGone(int x, int y, int within, uint now, List<RememberedStatic> into)
        {
            (_awaited, _awaitedBefore) = (_awaitedBefore, _awaited);
            _awaited.Clear();
            _near.Clear();
            AddNear(x, y, within, _near);

            foreach (RememberedStatic it in _near)
            {
                uint since = _awaitedBefore.TryGetValue(it.Serial, out uint before) ? before : now;
                _awaited[it.Serial] = since;

                if (now - since >= GRACE)
                {
                    into.Add(it);
                }
            }
        }

        private static int BlockOf(int x, int y) => (x << 16) | y;
    }

    /// <summary>Which items are worth remembering.</summary>
    internal static class StaticsRules
    {
        // The planks, hatches and tillermen of boats.
        private const ushort BOAT_FIRST = 0x3E4B, BOAT_LAST = 0x3EFF;

        // The first house among the multis. All before it are boats, which only newer tiledata says can move.
        private const ushort FIRST_HOUSE = 0x64;

        /// <summary>Whether a multi is a boat.</summary>
        public static bool IsBoat(ushort multi) => multi < FIRST_HOUSE;

        /// <summary>
        /// Whether an item on the ground is likely to be there still when one comes back. What can be picked up only is in a house:
        /// shards may call what is locked down there movable, to have its name shown.
        /// </summary>
        public static bool IsKept(ushort graphic, Flags flags, string name, bool inHouse)
        {
            if ((flags & Flags.Hidden) != 0 || (flags & Flags.Movable) != 0 && !inHouse)
            {
                return false;
            }

            return graphic != 0 && graphic != 0x2006 // a corpse
                && !(graphic >= BOAT_FIRST && graphic <= BOAT_LAST)
                && !StaticFilters.IsField(graphic) && !StaticFilters.IsWallOfStone(graphic)
                && !IsGate(graphic) && !IsBlood(name);
        }

        // Those of the towns look just like one somebody cast, gone within the minute.
        private static bool IsGate(ushort graphic) => graphic is 0x0F6C or 0x0DDA;

        private static bool IsBlood(string name) =>
            name != null && (name.Equals("blood", StringComparison.OrdinalIgnoreCase) || name.StartsWith("blood ", StringComparison.OrdinalIgnoreCase));
    }
}
