// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Materials;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// The shores of the land around the player, for how the water there moves (shaders/Water.fxh): how far each place is from
    /// the waterline, and what kind of water is at it. Read from the map files with <see cref="ReadTiles"/>, then worked out with
    /// <see cref="Work"/>. Both take a while and touch nothing of the game: they can be done beside it. Between them
    /// <see cref="FindFootings"/>, which looks at art, can not.
    /// </summary>
    internal sealed class ShoreMap
    {
        /// <summary>Cells to a tile, each way.</summary>
        public const int PER = 8;

        // Its corner moves by this many tiles at a time, or it would have to be made again with each step.
        private const int STEP = 16;
        private const int UNSURE = 16;

        // One tile more on the low sides, and some on the high ones for the heights of their corners.
        private const int BEFORE = 1, AROUND = 4;

        private const int BLOCK = 8;
        private const int NO_WATER = int.MinValue;

        // The water of swamps.
        private const ushort FIRST_SWAMP = 0x3DE9, LAST_SWAMP = 0x3DEC;

        /// <summary>What <see cref="Cells"/> has for a cliff where the water is a swamp.</summary>
        public const float SWAMP = -1f;

        // How far away land is told at most, in tiles, and how far off it is taken to be where there is none.
        private const float FARTHEST = 39.8f, NO_LAND = 40f;

        // A shore this much higher than its water (z) begins to be a cliff, and is one all over that much further up.
        private const float CLIFF_FROM = 9f, CLIFF_OVER = 8f;

        // The sea only runs up beaches: shores where this much of the ground so many tiles around is bare sand, all of it so
        // much further on. Any other, however low, is like the foot of a cliff.
        private const int BEACH_AROUND = 2;
        private const float BEACH_FROM = 0.15f, BEACH_OVER = 0.2f;
        private const ushort FIRST_SEABED = 0x004C, LAST_SEABED = 0x006F;

        // A floor less than this over the land (z) covers it, and what is covered is this far from the waterline at least.
        private const int DECK = 20;
        private const float DRY = 1f;

        // Waves are this many tiles long at sea, this much of it at the waterline, and get there over about so many tiles.
        private const float WAVE_TILES = 5.6f, WAVE_LEAST = 0.4f, WAVE_SLOWS = 4f;

        // Tiles around in which the width of the water counts (WaterKinds.Of's open), and over which painted kinds mix, and ways to
        // flow: no more than half the smallest square that can be painted, 8 tiles, or nothing would be left of one.
        // What stands in a river reaches so far out of it (z); a post may end as far over it: there it still looks as if it did.
        private const int STANDS_OVER = 3, POST_ENDS = 6;

        private const int OPEN_AROUND = 18, OPEN_SOFT = 3, PAINT_SOFT = 3, FLOW_SOFT = 3;

        // How far from a bank (tiles) a river still turns to run along it, and from where on it wholly does.
        private const float BANK_FROM = 9f, BANK_ALL = 3f;

        private static readonly float[] WavesAway = Waves();

        private readonly int _wide, _size;
        private readonly int[] _land, _water;
        private readonly bool[] _all, _swamp, _decked, _sand, _other;
        private readonly WaterBody[] _bodies;
        private readonly PaintedWater[] _painted;
        private readonly float[] _beach;
        private readonly List<RoadMap.Piece> _pieces = new List<RoadMap.Piece>();
        private readonly List<Footing> _footings = new List<Footing>();

        // The blocks with a river, where they begin, and all that is on its tiles.
        private readonly List<(int left, int top, RoadMap.Piece[] pieces)> _inRivers = new List<(int left, int top, RoadMap.Piece[] pieces)>();
        private bool _anyPainted, _anyRiver;

        // Cells, which are many: used again each time.
        private readonly bool[] _isWater;
        private readonly int[] _toLand, _toWater;
        private readonly float[] _far, _cliff, _wider, _widest, _spare;

        /// <summary>Tiles each way.</summary>
        public int Tiles { get; }

        /// <summary>The tile it begins with.</summary>
        public Point Corner { get; private set; }

        /// <summary>Whether there is any water on it.</summary>
        public bool HasWater { get; private set; }

        public bool HasSwamp { get; private set; }

        /// <summary>For each cell: tiles to the waterline, below 0 on land; how much of a cliff the shore is, as any is that is no beach; z of the water; how many waves away land is. On a map
        /// with a river, where no waves break: how far the water is thrown up there, or below 0 how slack it is behind it (<see cref="Wake"/>).</summary>
        public HalfVector4[] Cells { get; }

        /// <summary>For each tile what the water at it is like (<see cref="WaterKinds"/>).</summary>
        public HalfVector4[] Kinds { get; }

        /// <summary>For each tile which way a river flows there, along its banks; how long that is tells how much of one it is, 0 to 1.</summary>
        public HalfVector2[] Flows { get; }

        /// <summary>What stands in the water of swamps that something stirs beside now and then: logs, stumps, reeds.</summary>
        public List<(ushort graphic, int x, int y)> Things { get; } = new List<(ushort graphic, int x, int y)>();

        public ShoreMap(int tiles)
        {
            Tiles = tiles;
            _wide = tiles + AROUND;
            _size = tiles * PER;
            int all = _wide * _wide, cells = _size * _size;
            _land = new int[all];
            _water = new int[all];
            _all = new bool[all];
            _swamp = new bool[all];
            _decked = new bool[all];
            _sand = new bool[all];
            _other = new bool[all];
            _beach = new float[all];
            _bodies = new WaterBody[all];
            _painted = new PaintedWater[all];
            _isWater = new bool[cells];
            _toLand = new int[cells];
            _toWater = new int[cells];
            _far = new float[cells];
            _cliff = new float[cells];
            _wider = new float[cells];
            _widest = new float[cells];
            _spare = new float[cells];
            Cells = new HalfVector4[cells];
            Kinds = new HalfVector4[tiles * tiles];
            Flows = new HalfVector2[tiles * tiles];
        }

        /// <summary>The tile a map of this many tiles begins with when the player is on this one.</summary>
        public static Point CornerFor(int x, int y, int tiles) => new Point(Begin(x, tiles), Begin(y, tiles));

        private static int Begin(int at, int tiles) => (int)MathF.Floor(at / (float)STEP + 0.5f) * STEP - tiles / 2;

        /// <summary>How far from the player a map of this many tiles is good: near its edges it can't tell land that is just past them.</summary>
        public static int Reach(int tiles) => tiles / 2 - STEP / 2 - UNSURE;

        public static bool IsSwamp(ushort land) => land is >= FIRST_SWAMP and <= LAST_SWAMP;

        /// <summary>Whether a tile has water on it, or a part of it.</summary>
        public bool IsWaterAt(int x, int y) => HeightAt(x, y) != NO_WATER;

        /// <summary>Whether someone at this z wades in a swamp there.</summary>
        public bool IsWading(int x, int y, int z)
        {
            int height = HeightAt(x, y);

            return height != NO_WATER && _swamp[Of(x, y)] && Math.Abs(z - height) <= 2;
        }

        private int Of(int x, int y) => (y - Corner.Y + BEFORE) * _wide + x - Corner.X + BEFORE;

        private int HeightAt(int x, int y)
        {
            x -= Corner.X;
            y -= Corner.Y;

            return x < 0 || y < 0 || x >= Tiles || y >= Tiles ? NO_WATER : _water[(y + BEFORE) * _wide + x + BEFORE];
        }

        /// <summary>
        /// Reads the tiles of the map that begins at <paramref name="corner"/>. <paramref name="bodies"/>: null when they
        /// are not known: then all water is like a lake. <paramref name="painted"/>: what the water of a tile was painted as, or null.
        /// </summary>
        public void Read(Point corner, MountainSnow.LandAt land, RoadMap.StaticsOf statics, MaterialLibrary library, WaterBodies bodies, Func<int, int, PaintedWater> painted)
        {
            ReadTiles(corner, land, statics, library, bodies, painted);
            FindFootings(library);
        }

        /// <summary><see cref="Read"/> but for what stands in rivers. Of the library it asks only for land.</summary>
        public void ReadTiles(Point corner, MountainSnow.LandAt land, RoadMap.StaticsOf statics, MaterialLibrary library, WaterBodies bodies, Func<int, int, PaintedWater> painted)
        {
            Corner = corner;
            HasWater = HasSwamp = _anyPainted = _anyRiver = false;
            Things.Clear();
            _footings.Clear();
            _inRivers.Clear();

            for (int y = 0; y < _wide; y++)
            {
                for (int x = 0; x < _wide; x++)
                {
                    int at = y * _wide + x, tx = corner.X + x - BEFORE, ty = corner.Y + y - BEFORE;
                    bool there = land(tx, ty, out ushort graphic, out sbyte z);
                    bool water = there && library.Land(graphic) == TileMaterial.Water;
                    _land[at] = z;
                    _water[at] = water ? z : NO_WATER;
                    _all[at] = water;
                    _swamp[at] = water && IsSwamp(graphic);
                    _decked[at] = false;
                    // The slopes of banks are drawn on sand too.
                    _sand[at] = there && library.Land(graphic) == TileMaterial.Sand && !library.Rules.IsFace(graphic);
                    _other[at] = there && !water && !_sand[at] && graphic is < FIRST_SEABED or > LAST_SEABED;
                    _bodies[at] = bodies?.At(tx, ty) ?? WaterBody.Lake;
                    _painted[at] = painted?.Invoke(tx, ty) ?? PaintedWater.None;
                    _anyPainted |= _painted[at] != PaintedWater.None;
                    _anyRiver |= _painted[at] >= PaintedWater.RiverNorth;
                    HasWater |= water;
                    HasSwamp |= _swamp[at];
                }
            }

            for (int by = corner.Y - BEFORE >> 3; by * BLOCK < corner.Y - BEFORE + _wide; by++)
            {
                for (int bx = corner.X - BEFORE >> 3; bx * BLOCK < corner.X - BEFORE + _wide; bx++)
                {
                    _pieces.Clear();
                    statics(bx, by, _pieces);

                    foreach (RoadMap.Piece s in _pieces)
                    {
                        int x = bx * BLOCK + s.X - corner.X + BEFORE, y = by * BLOCK + s.Y - corner.Y + BEFORE;

                        if (x < 0 || y < 0 || x >= _wide || y >= _wide)
                        {
                            continue;
                        }

                        // Docks, piers and floors.
                        _decked[y * _wide + x] |= s.Covers && s.Z < _land[y * _wide + x] + DECK;

                        if (WaterSurvey.IsWater(s.Graphic))
                        {
                            _water[y * _wide + x] = Math.Max(_water[y * _wide + x], s.Z);
                            HasWater = true;
                        }
                        else if (SwampLife.Stirs(s.Graphic) && _swamp[y * _wide + x])
                        {
                            Things.Add((s.Graphic, bx * BLOCK + s.X, by * BLOCK + s.Y));
                        }
                    }

                    if (_anyRiver)
                    {
                        _pieces.RemoveAll(s => !IsRiver(bx * BLOCK + s.X - corner.X + BEFORE, by * BLOCK + s.Y - corner.Y + BEFORE));

                        if (_pieces.Count != 0)
                        {
                            _inRivers.Add((bx * BLOCK, by * BLOCK, _pieces.ToArray()));
                        }
                    }
                }
            }
        }

        private bool IsRiver(int x, int y) =>
            x >= 0 && y >= 0 && x < _wide && y < _wide && _water[y * _wide + x] != NO_WATER && _painted[y * _wide + x] >= PaintedWater.RiverNorth;

        /// <summary>After <see cref="ReadTiles"/>: looks at the art of what stands in rivers.</summary>
        public void FindFootings(MaterialLibrary library)
        {
            foreach ((int left, int top, RoadMap.Piece[] pieces) in _inRivers)
            {
                AddFootings(left, top, pieces, library);
            }

            _inRivers.Clear();
        }

        // What stands in the rivers of a block, the lowest piece of it on each tile.
        private void AddFootings(int left, int top, RoadMap.Piece[] pieces, MaterialLibrary library)
        {
            foreach (RoadMap.Piece s in pieces)
            {
                int at = (top + s.Y - Corner.Y + BEFORE) * _wide + left + s.X - Corner.X + BEFORE;

                if (s.Z > _water[at] + POST_ENDS)
                {
                    continue;
                }

                Footing footing = library.FootingOf(s.Graphic);
                int over = s.Z - _water[at];

                if (!footing.Any || over + footing.Height < STANDS_OVER || over > 1 && !footing.IsPost)
                {
                    continue;
                }

                bool stands = true;

                foreach (RoadMap.Piece other in pieces)
                {
                    if (other.X == s.X && other.Y == s.Y && other != s)
                    {
                        // Not on a deck, nor on another piece.
                        int from = other.Z - _water[at];
                        stands &= !(other.Covers && from > 0 && other.Z <= s.Z);
                        stands &= !(other.Z < s.Z && library.FootingOf(other.Graphic) is { Any: true } low && from + low.Height >= STANDS_OVER);
                    }
                }

                if (stands)
                {
                    _footings.Add(footing.At(left + s.X, top + s.Y, over));
                }
            }
        }

        /// <summary>As if there were no water.</summary>
        public void Forget() => HasWater = HasSwamp = false;

        // The tile a cell is on.
        private int TileOf(int cell) => (cell / _size / PER + BEFORE) * _wide + cell % _size / PER + BEFORE;

        /// <summary>Works out <see cref="Cells"/>, <see cref="Kinds"/> and <see cref="Flows"/> from the tiles read.</summary>
        public void Work()
        {
            FindWater();
            Nearest(_isWater, false, _toLand);
            Nearest(_isWater, true, _toWater);
            FindCliffs();

            for (int i = 0; i < _far.Length; i++)
            {
                int nearest = _isWater[i] ? _toLand[i] : _toWater[i];
                float far = NO_LAND;

                if (nearest >= 0)
                {
                    float dx = nearest % _size - i % _size, dy = nearest / _size - i / _size;
                    far = (MathF.Sqrt(dx * dx + dy * dy) - 0.5f) / PER;
                }

                _far[i] = _isWater[i] ? far : -far;
            }

            Blur(_far, _far, 2);

            // How many waves away land is. Far out their fronts are smooth, whatever the coast is like.
            Blur(_far, _wider, 8);
            Blur(_wider, _wider, 8);
            Blur(_far, _widest, 28);
            Blur(_widest, _widest, 28);

            for (int i = 0; i < _far.Length; i++)
            {
                float d = _far[i], away = 0f;

                if (d > 0f)
                {
                    float smooth = MathHelper.Lerp(d, _wider[i], MathHelper.SmoothStep(0f, 1f, (d - 0.4f) / 2.5f));
                    smooth = MathHelper.Lerp(smooth, _widest[i], MathHelper.SmoothStep(0f, 1f, (d - 3f) / 7f));
                    smooth = MathHelper.Clamp(smooth, 0f, FARTHEST) * 10f;
                    away = MathHelper.Lerp(WavesAway[(int)smooth], WavesAway[(int)smooth + 1], smooth - (int)smooth);
                }

                int water = _isWater[i] ? i : _toWater[i], tile = water < 0 ? -1 : TileOf(water);

                // The sea washes over no planks, nor what lies on them.
                if (_decked[TileOf(i)])
                {
                    d = d < 0f ? Math.Min(d, -DRY) : Math.Max(d, DRY);
                }

                Cells[i] = new HalfVector4(d, tile >= 0 && _swamp[tile] ? SWAMP : _cliff[i], tile < 0 ? 0f : _water[tile], away);
            }

            FindKinds();
            FindFlows();
            FindWakes();
        }

        // Into the cells, in place of the waves, which only coasts have.
        private void FindWakes()
        {
            if (!_anyRiver)
            {
                return;
            }

            List<Wake> wakes = Wake.Of(_footings, (x, y) =>
            {
                int tx = (int)MathF.Floor(x) - Corner.X, ty = (int)MathF.Floor(y) - Corner.Y;
                Vector2 flow = tx < 0 || ty < 0 || tx >= Tiles || ty >= Tiles ? Vector2.Zero : Flows[ty * Tiles + tx].ToVector2();
                float length = flow.Length();

                return length < 0.3f ? Vector2.Zero : flow / length;
            });

            float[] up = _wider, slack = _widest;
            Array.Clear(up);
            Array.Clear(slack);

            foreach (Wake wake in wakes)
            {
                (Vector2 from, Vector2 to) = wake.Bounds();
                int x0 = Cell(from.X - Corner.X), x1 = Cell(to.X - Corner.X), y1 = Cell(to.Y - Corner.Y);

                for (int y = Cell(from.Y - Corner.Y); y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        (float high, float low) = wake.At(Corner.X + (x + 0.5f) / PER, Corner.Y + (y + 0.5f) / PER);
                        int i = y * _size + x;
                        up[i] = Math.Max(up[i], high);
                        slack[i] = Math.Max(slack[i], low);
                    }
                }
            }

            for (int i = 0; i < Cells.Length; i++)
            {
                if (Kinds[i / _size / PER * Tiles + i % _size / PER].ToVector4().Z == 0f)
                {
                    Vector4 cell = Cells[i].ToVector4();
                    cell.W = up[i] - slack[i];
                    Cells[i] = new HalfVector4(cell);
                }
            }
        }

        private int Cell(float tiles) => Math.Clamp((int)(tiles * PER), 0, _size - 1);

        // Land under the water of a static, and what lies as low as water beside it, is under it too.
        private void FindWater()
        {
            for (int ty = 0; ty < Tiles; ty++)
            {
                for (int tx = 0; tx < Tiles; tx++)
                {
                    int tile = (ty + BEFORE) * _wide + tx + BEFORE, height = _water[tile];
                    float a = _land[tile], b = _land[tile + 1], c = _land[tile + _wide], d = _land[tile + _wide + 1];

                    for (int y = 0; y < PER; y++)
                    {
                        int row = (ty * PER + y) * _size + tx * PER;
                        float fy = (y + 0.5f) / PER;

                        for (int x = 0; x < PER; x++)
                        {
                            float fx = (x + 0.5f) / PER, z = MathHelper.Lerp(MathHelper.Lerp(a, b, fx), MathHelper.Lerp(c, d, fx), fy);
                            _isWater[row + x] = height != NO_WATER && (z <= height + 0.5f || _all[tile] && z <= height + 1.5f);
                        }
                    }
                }
            }
        }

        // How much of a beach the shore at each tile is.
        private void FindBeaches()
        {
            for (int i = 0; i < _beach.Length; i++)
            {
                int x = i % _wide, y = i / _wide, sand = 0, all = 0;

                for (int by = Math.Max(y - BEACH_AROUND, 0); by <= Math.Min(y + BEACH_AROUND, _wide - 1); by++)
                {
                    for (int bx = Math.Max(x - BEACH_AROUND, 0); bx <= Math.Min(x + BEACH_AROUND, _wide - 1); bx++)
                    {
                        int at = by * _wide + bx;
                        sand += _sand[at] ? 1 : 0;
                        all += _sand[at] || _other[at] ? 1 : 0;
                    }
                }

                _beach[i] = all == 0 ? 0f : MathHelper.Clamp(((float)sand / all - BEACH_FROM) / BEACH_OVER, 0f, 1f);
            }
        }

        private void FindCliffs()
        {
            FindBeaches();

            for (int i = 0; i < _cliff.Length; i++)
            {
                int land = _isWater[i] ? _toLand[i] : i, water = _isWater[i] ? i : _toWater[i];
                _cliff[i] = 0f;

                if (land < 0 || water < 0)
                {
                    continue;
                }

                int tile = TileOf(land);
                int top = Math.Max(Math.Max(_land[tile], _land[tile + 1]), Math.Max(_land[tile + _wide], _land[tile + _wide + 1]));
                _cliff[i] = Math.Max(MathHelper.Clamp((top - _water[TileOf(water)] - CLIFF_FROM) / CLIFF_OVER, 0f, 1f), 1f - _beach[tile]);
            }

            Blur(_cliff, _cliff, 5);
            Blur(_cliff, _cliff, 5);
        }

        private void FindKinds()
        {
            int tiles = Tiles, most = tiles * tiles;
            var far = new float[most];
            var open = new float[most];
            var soft = new float[most];

            for (int i = 0; i < most; i++)
            {
                far[i] = _far[Middle(i)];
            }

            // The farthest from land anywhere around, a way at a time.
            for (int pass = 0; pass < 2; pass++)
            {
                float[] from = pass == 0 ? far : soft, to = pass == 0 ? soft : open;

                for (int i = 0; i < most; i++)
                {
                    int x = i % tiles, y = i / tiles, at = pass == 0 ? x : y, step = pass == 0 ? 1 : tiles;
                    float max = float.MinValue;

                    for (int k = -Math.Min(at, OPEN_AROUND); k <= OPEN_AROUND && at + k < tiles; k++)
                    {
                        max = Math.Max(max, from[i + k * step]);
                    }

                    to[i] = max;
                }
            }

            Blur(open, open, OPEN_SOFT, tiles, soft);

            for (int i = 0; i < most; i++)
            {
                int cell = Middle(i), water = _isWater[cell] ? cell : _toWater[cell];

                if (water < 0)
                {
                    Kinds[i] = default;

                    continue;
                }

                WaterBody body = _bodies[TileOf(water)];
                Vector4 kind;

                if (_anyPainted)
                {
                    // Kinds that were painted run into those beside them, though not as far as to the middle of the smallest
                    // squares. Land has none, whatever square it is in.
                    kind = Vector4.Zero;
                    int parts = 0;
                    PaintedWater last = _painted[TileOf(water)];
                    Vector4 part = WaterKinds.Of(body, last, far[i], open[i]);

                    for (int dy = -PAINT_SOFT; dy <= PAINT_SOFT; dy++)
                    {
                        for (int dx = -PAINT_SOFT; dx <= PAINT_SOFT; dx++)
                        {
                            int x = Math.Clamp(i % tiles + BEFORE + dx, 0, _wide - 1), y = Math.Clamp(i / tiles + BEFORE + dy, 0, _wide - 1);
                            int at = y * _wide + x;

                            if (_water[at] != NO_WATER)
                            {
                                if (_painted[at] != last)
                                {
                                    last = _painted[at];
                                    part = WaterKinds.Of(body, last, far[i], open[i]);
                                }

                                kind += part;
                                parts++;
                            }
                        }
                    }

                    kind = parts != 0 ? kind / parts : part;
                }
                else
                {
                    kind = WaterKinds.Of(body, PaintedWater.None, far[i], open[i]);
                }

                Kinds[i] = new HalfVector4(kind);
            }
        }

        private void FindFlows()
        {
            if (!_anyRiver)
            {
                Array.Clear(Flows);

                return;
            }

            int tiles = Tiles, most = tiles * tiles;
            var east = new float[most];
            var south = new float[most];
            var share = new float[most];
            var wet = new float[most];
            var spare = new float[most];

            for (int i = 0; i < most; i++)
            {
                int at = (i / tiles + BEFORE) * _wide + i % tiles + BEFORE;
                Vector2 way = _water[at] != NO_WATER ? WaterKinds.Flow(_painted[at]) : Vector2.Zero;
                (east[i], south[i], share[i], wet[i]) = (way.X, way.Y, way == Vector2.Zero ? 0f : 1f, _water[at] != NO_WATER ? 1f : 0f);
            }

            // Rivers run into each other, and out into other water. Their banks are not that: a narrow one is as much of a river.
            foreach (float[] part in new[] { east, south, share, wet })
            {
                Blur(part, part, FLOW_SOFT, tiles, spare);
                Blur(part, part, FLOW_SOFT, tiles, spare);
            }

            for (int i = 0; i < most; i++)
            {
                float of = wet[i] > 0.001f ? 1f / wet[i] : 0f;
                share[i] = Math.Min(share[i] * of, 1f);
                Vector2 way = AlongBanks(i, new Vector2(east[i], south[i]) * of);
                (east[i], south[i]) = (way.X, way.Y);
            }

            // Once around a corner of its bank.
            Blur(east, east, 1, tiles, spare);
            Blur(south, south, 1, tiles, spare);

            for (int i = 0; i < most; i++)
            {
                var way = new Vector2(east[i], south[i]);
                float length = way.Length();
                Flows[i] = new HalfVector2(length < 0.05f ? Vector2.Zero : way / length * share[i] * Math.Min(1f, length * 2f));
            }
        }

        // Where water runs that is to go some way, one tile long.
        private Vector2 AlongBanks(int tile, Vector2 way)
        {
            float length = way.Length();

            if (length < 0.05f)
            {
                return Vector2.Zero;
            }

            way /= length;
            int cell = Middle(tile), cx = cell % _size, cy = cell / _size;
            Vector2 off = Vector2.Zero;

            float Far(int x, int y) => _far[Math.Clamp(y, 0, _size - 1) * _size + Math.Clamp(x, 0, _size - 1)];

            for (int k = 1; k <= 3; k++)
            {
                int r = k * 10;
                off += new Vector2(Far(cx + r, cy) - Far(cx - r, cy), Far(cx, cy + r) - Far(cx, cy - r)) * PER / r;
            }

            float steep = off.Length();

            if (steep < 0.01f)
            {
                return way;
            }

            off /= steep;
            Vector2 along = way - off * Vector2.Dot(way, off);
            float near = MathHelper.Clamp((BANK_FROM - _far[cell]) / (BANK_FROM - BANK_ALL), 0f, 1f);
            // Not where it runs right at a bank: that is no side of it.
            float turn = near * near * (3f - 2f * near) * Math.Min(1f, steep * 0.9f) * MathHelper.Clamp(along.Length() * 3f - 0.3f, 0f, 1f);

            return Vector2.Normalize(Vector2.Lerp(way, along, turn));
        }

        // The cell in the middle of a tile, counted without those around.
        private int Middle(int tile) => (tile / Tiles * PER + PER / 2) * _size + tile % Tiles * PER + PER / 2;

        // How many waves lie between the waterline and each tenth of a tile from it: they are long out at sea and crowd
        // together as they slow down in the shallows.
        private static float[] Waves()
        {
            var waves = new float[(int)(NO_LAND * 10f)];

            for (int i = 1; i < waves.Length; i++)
            {
                waves[i] = waves[i - 1] + 0.1f / (WAVE_TILES * (WAVE_LEAST + (1f - WAVE_LEAST) * (1f - MathF.Exp(-i * 0.1f / WAVE_SLOWS))));
            }

            return waves;
        }

        private void Blur(float[] from, float[] to, int by) => Blur(from, to, by, _size, _spare);

        // The mean of what is within so many cells each way; past the edge the last one goes on. Into itself too.
        private static void Blur(float[] from, float[] to, int by, int size, float[] spare)
        {
            float part = 1f / (2 * by + 1);

            for (int y = 0; y < size; y++)
            {
                Span<float> row = from.AsSpan(y * size, size), into = spare.AsSpan(y * size, size);
                float sum = 0f;

                for (int x = -by; x <= by; x++)
                {
                    sum += row[Math.Clamp(x, 0, size - 1)];
                }

                for (int x = 0; x < size; x++)
                {
                    into[x] = sum * part;
                    sum += row[Math.Min(x + by + 1, size - 1)] - row[Math.Max(x - by, 0)];
                }
            }

            // Down, all columns at once.
            var sums = new float[size];

            for (int y = -by; y <= by; y++)
            {
                Add(sums, spare.AsSpan(Math.Clamp(y, 0, size - 1) * size, size));
            }

            for (int y = 0; y < size; y++)
            {
                Span<float> into = to.AsSpan(y * size, size);
                Span<float> next = spare.AsSpan(Math.Min(y + by + 1, size - 1) * size, size), last = spare.AsSpan(Math.Max(y - by, 0) * size, size);

                for (int x = 0; x < size; x++)
                {
                    into[x] = sums[x] * part;
                    sums[x] += next[x] - last[x];
                }
            }
        }

        private static void Add(float[] to, ReadOnlySpan<float> what)
        {
            for (int i = 0; i < to.Length; i++)
            {
                to[i] += what[i];
            }
        }

        // For each cell the nearest one that is (or is not) water, or -1: passed on from cell to cell, down and up again.
        private void Nearest(bool[] water, bool what, int[] nearest)
        {
            int size = _size;

            for (int i = 0; i < nearest.Length; i++)
            {
                nearest[i] = water[i] == what ? i : -1;
            }

            for (int y = 0; y < size; y++)
            {
                int row = y * size;

                for (int x = 0; x < size; x++)
                {
                    int i = row + x;

                    if (nearest[i] != i)
                    {
                        Try(nearest, i, x, y, x - 1, y);
                        Try(nearest, i, x, y, x, y - 1);
                        Try(nearest, i, x, y, x - 1, y - 1);
                        Try(nearest, i, x, y, x + 1, y - 1);
                    }
                }

                for (int x = size - 2; x >= 0; x--)
                {
                    Try(nearest, row + x, x, y, x + 1, y);
                }
            }

            for (int y = size - 1; y >= 0; y--)
            {
                int row = y * size;

                for (int x = size - 1; x >= 0; x--)
                {
                    int i = row + x;

                    if (nearest[i] != i)
                    {
                        Try(nearest, i, x, y, x + 1, y);
                        Try(nearest, i, x, y, x, y + 1);
                        Try(nearest, i, x, y, x + 1, y + 1);
                        Try(nearest, i, x, y, x - 1, y + 1);
                    }
                }

                for (int x = 1; x < size; x++)
                {
                    Try(nearest, row + x, x, y, x - 1, y);
                }
            }
        }

        private void Try(int[] nearest, int i, int x, int y, int besideX, int besideY)
        {
            int size = _size;

            if ((uint)besideX >= (uint)size || (uint)besideY >= (uint)size)
            {
                return;
            }

            int there = nearest[besideY * size + besideX], own = nearest[i];

            if (there < 0 || there == own)
            {
                return;
            }

            if (own >= 0)
            {
                int dx = there % size - x, dy = there / size - y, ox = own % size - x, oy = own / size - y;

                if (dx * dx + dy * dy >= ox * ox + oy * oy)
                {
                    return;
                }
            }

            nearest[i] = there;
        }
    }
}
