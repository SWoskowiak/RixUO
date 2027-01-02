// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// The roads around the player, and how far in from its edge each of their tiles is, for the snow people walk thin
    /// (WorldLight.fx Trodden). A road less than three tiles wide is all edge.
    /// </summary>
    internal sealed class RoadMap
    {
        /// <summary>Tiles each way (WorldLight.fx ROAD_MAP).</summary>
        public const int SIZE = 192;

        // Its corner moves by this much at a time, or it would have to be made again with each step.
        private const int STEP = 16;

        /// <summary>Tiles in from a road's edge told apart (WorldLight.fx ROAD_IN).</summary>
        public const int MOST_IN = 2;

        private const int AROUND = MOST_IN + 1;
        private const int WIDE = SIZE + AROUND * 2;

        private const byte DIRT = 1, COBBLES = 2, PLANKS = 3;

        // What is built on a tile: a house, or a deck with a roof over it.
        private const byte HOUSE = 1, ROOFED = 2;

        // How far over the land (z) a wall or floor may be and still stand on it.
        private const int ON_LAND = 14;

        // A step up or down (z) from one tile to the next over which the road does not go on (WorldLight.fx ROAD_HIGH), and how
        // far over a deck something must be to keep the snow off it.
        private const int HIGH = 8;
        private const int COVER = 10;
        private const int BLOCK = 8;

        // What each tile is, and its z from -128; and those there were before.
        private byte[] _kinds = new byte[WIDE * WIDE], _kindsBefore = new byte[WIDE * WIDE];
        private byte[] _heights = new byte[WIDE * WIDE], _heightsBefore = new byte[WIDE * WIDE];
        private byte[] _built = new byte[WIDE * WIDE], _builtBefore = new byte[WIDE * WIDE];

        /// <summary>A static on tile (<paramref name="X"/>, <paramref name="Y"/>) of its block; <paramref name="Covers"/>: a roof or a floor; <paramref name="IsWall"/>: a wall people can not see over.</summary>
        public readonly record struct Piece(byte X, byte Y, sbyte Z, ushort Graphic, bool Covers, bool IsWall = false);

        /// <summary>Adds the statics of a block of 8 by 8 tiles to a list.</summary>
        public delegate void StaticsOf(int blockX, int blockY, List<Piece> into);

        private readonly List<Piece> _pieces = new List<Piece>();

        // What they were read from, and where they began.
        private MountainSnow.LandAt _land;
        private MaterialRules _rules;
        private Point _corner;

        /// <summary>For each tile, red: how far in from the road's edge, of <see cref="MOST_IN"/>; green: 1 for cobbles and planks, 0 for dirt; blue: its z, from -128.</summary>
        public Color[] Tiles { get; } = new Color[SIZE * SIZE];

        /// <summary>Whether a tile of <see cref="Tiles"/> is of the planks of a dock or bridge, open to the sky.</summary>
        public bool IsPlanks(int x, int y) => _kinds[At(x, y)] == PLANKS;

        /// <summary>Whether a house stands on it, its walls or its floor.</summary>
        public bool IsHouse(int x, int y) => _built[At(x, y)] == HOUSE;

        /// <summary>The same, or a deck with a roof over it.</summary>
        public bool IsBuiltOn(int x, int y) => _built[At(x, y)] != 0;

        /// <summary>Its z, or that of the planks on it, from -128.</summary>
        public byte HeightAt(int x, int y) => _heights[At(x, y)];

        private static int At(int x, int y) => (y + AROUND) * WIDE + x + AROUND;

        /// <summary>The tile the map begins with when the player is on this one.</summary>
        public static Point CornerFor(int x, int y) => new Point(Begin(x), Begin(y));

        private static int Begin(int at) => (int)MathF.Floor(at / (float)STEP + 0.5f) * STEP - SIZE / 2;

        /// <summary>Makes the map that begins at <paramref name="corner"/>. Of the same land it reads only the tiles it did not have.</summary>
        public void Fill(Point corner, MountainSnow.LandAt land, StaticsOf statics, MaterialRules rules)
        {
            Read(corner, land, statics, rules);

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = (y + AROUND) * WIDE + x + AROUND;

                    // None on the map's own edge: past it, that is what is read on and on.
                    bool road = _kinds[at] != 0 && x > 0 && y > 0 && x < SIZE - 1 && y < SIZE - 1;
                    byte into = road ? (byte)MathF.Round(255f * TilesIn(x + AROUND, y + AROUND) / MOST_IN) : (byte)0;
                    Tiles[y * SIZE + x] = new Color(into, _kinds[at] >= COBBLES ? (byte)255 : (byte)0, _heights[at], (byte)255);
                }
            }
        }

        // Within so many tiles of a road, and of a bank, their snow can be another (WorldLight.fx NEAR_ROAD, NEAR_BANK).
        private const int NEAR_ROAD = 2, NEAR_BANK = 4;

        private readonly byte[] _toRoad = new byte[SIZE * SIZE], _toBank = new byte[SIZE * SIZE];

        /// <summary>Puts into the alpha of <see cref="Tiles"/> whether a road is near (a third of 255), and a bank of <paramref name="lands"/> (two).</summary>
        public void MarkNear(LandMap lands)
        {
            for (int i = 0; i < Tiles.Length; i++)
            {
                _toRoad[i] = Tiles[i].R != 0 ? (byte)0 : (byte)255;
                _toBank[i] = lands.Tiles[i].R != 0 ? (byte)0 : (byte)255;
            }

            Nearest.Fill(_toRoad, SIZE);
            Nearest.Fill(_toBank, SIZE);

            for (int i = 0; i < Tiles.Length; i++)
            {
                Tiles[i].A = (byte)((_toRoad[i] <= NEAR_ROAD ? 85 : 0) + (_toBank[i] <= NEAR_BANK ? 170 : 0));
            }
        }

        private void Read(Point corner, MountainSnow.LandAt land, StaticsOf statics, MaterialRules rules)
        {
            bool same = _land == land && _rules == rules;
            int movedX = corner.X - _corner.X, movedY = corner.Y - _corner.Y;
            (_land, _rules, _corner) = (land, rules, corner);
            (_kinds, _kindsBefore) = (_kindsBefore, _kinds);
            (_heights, _heightsBefore) = (_heightsBefore, _heights);
            (_built, _builtBefore) = (_builtBefore, _built);

            // The part of the map there was before, in this one.
            var had = same ? Rectangle.Intersect(new Rectangle(-movedX, -movedY, WIDE, WIDE), new Rectangle(0, 0, WIDE, WIDE)) : Rectangle.Empty;

            for (int y = 0; y < WIDE; y++)
            {
                for (int x = 0; x < WIDE; x++)
                {
                    int at = y * WIDE + x;

                    if (had.Contains(x, y))
                    {
                        int before = (y + movedY) * WIDE + x + movedX;
                        _kinds[at] = _kindsBefore[before];
                        _heights[at] = _heightsBefore[before];
                        _built[at] = _builtBefore[before];

                        continue;
                    }

                    bool cobbled = false;
                    bool any = land(corner.X + x - AROUND, corner.Y + y - AROUND, out ushort graphic, out sbyte z);
                    _kinds[at] = !any || !rules.IsRoad(graphic, out cobbled) ? (byte)0 : cobbled ? COBBLES : DIRT;
                    _heights[at] = (byte)(any ? z + 128 : 0);
                    _built[at] = 0;
                }
            }

            int beginX = corner.X - AROUND, beginY = corner.Y - AROUND;

            for (int blockY = beginY >> 3; blockY * BLOCK < beginY + WIDE; blockY++)
            {
                for (int blockX = beginX >> 3; blockX * BLOCK < beginX + WIDE; blockX++)
                {
                    var block = new Rectangle(blockX * BLOCK - beginX, blockY * BLOCK - beginY, BLOCK, BLOCK);

                    if (!had.Contains(block))
                    {
                        _pieces.Clear();
                        statics(blockX, blockY, _pieces);
                        AddHouses(block, had, rules);
                        AddPlanks(block, had, rules);
                    }
                }
            }
        }

        // Before the planks, while the heights are still those of the land.
        private void AddHouses(Rectangle block, Rectangle had, MaterialRules rules)
        {
            foreach (Piece piece in _pieces)
            {
                int x = block.X + piece.X, y = block.Y + piece.Y;

                if (!piece.IsWall && !piece.Covers || x < 0 || y < 0 || x >= WIDE || y >= WIDE || had.Contains(x, y) || rules.IsPlank(piece.Graphic))
                {
                    continue;
                }

                int at = y * WIDE + x, over = piece.Z + 128 - _heights[at];

                if (over < ON_LAND && over > (piece.IsWall ? -ON_LAND : -1))
                {
                    _built[at] = HOUSE;
                }
            }
        }

        // The decks of bridges and docks go over the land under them.
        private void AddPlanks(Rectangle block, Rectangle had, MaterialRules rules)
        {
            foreach (Piece plank in _pieces)
            {
                int x = block.X + plank.X, y = block.Y + plank.Y;

                if (!rules.IsPlank(plank.Graphic) || x < 0 || y < 0 || x >= WIDE || y >= WIDE || had.Contains(x, y))
                {
                    continue;
                }

                bool covered = false;

                foreach (Piece over in _pieces)
                {
                    covered |= over.Covers && over.X == plank.X && over.Y == plank.Y && over.Z >= plank.Z + COVER;
                }

                int at = y * WIDE + x;
                byte height = (byte)(plank.Z + 128);

                if (covered && _built[at] == 0 && Math.Abs(height - _heights[at]) < ON_LAND)
                {
                    _built[at] = ROOFED;
                }

                if (!covered && (_kinds[at] != PLANKS || _heights[at] < height))
                {
                    _kinds[at] = PLANKS;
                    _heights[at] = height;
                }
            }
        }

        private float TilesIn(int x, int y)
        {
            int nearest = (MOST_IN + 1) * (MOST_IN + 1);

            for (int dy = -AROUND; dy <= AROUND; dy++)
            {
                for (int dx = -AROUND; dx <= AROUND; dx++)
                {
                    int away = dx * dx + dy * dy, there = (y + dy) * WIDE + x + dx;

                    // One tile over, corner to corner or not, is beside it. A deck high over a road is another.
                    if (away < nearest && (_kinds[there] == 0 || Math.Abs(_heights[there] - _heights[y * WIDE + x]) > HIGH * Math.Max(Math.Abs(dx), Math.Abs(dy))))
                    {
                        nearest = away <= 2 ? 1 : away;
                    }
                }
            }

            return MathF.Sqrt(nearest) - 1f;
        }
    }
}
