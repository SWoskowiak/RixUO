// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using ClassicUO.Game.Materials;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Light spread through the tiles around the player: the sky's light comes in through doors and
    /// windows and fades further in, and lamp light carries round corners. Space is cut into
    /// cells a tile wide and <see cref="LEVEL_HEIGHT"/> z tall; each takes the brightest of its
    /// neighbours' light, a little dimmed, through whatever walls, floors and roofs lie between.
    ///
    /// The tiles are read on the game's thread, a few each frame; all else runs on another, and is
    /// eased from one result to the next.
    /// </summary>
    internal sealed class LightVolume
    {
        public const int SIZE = 96, LEVELS = 8, LEVEL_HEIGHT = 10;
        public const int CELLS = SIZE * SIZE * LEVELS;

        /// <summary>Levels under the floor the player stands on.</summary>
        public const int LEVELS_BELOW = 2;

        /// <summary>A light that starts from a tile: rgb its colour times its strength.</summary>
        public readonly record struct Source(int X, int Y, float Z, Vector3 Colour);

        private const uint STEP_MS = 100;      // between two results
        private const float REFRESH_MS = 1000f; // to read every tile again
        private const float EASE = 0.5f;
        private const float DIAGONAL = 1.41421356f;

        // A floor this far (z) or more over a cell boundary belongs to the one above it: a pixel on
        // it is read 3 z up, which must fall in the cell over the boundary.
        private const int FLOOR_UP = 7;

        // New tiles read in one frame, a row's worth, and rows read again in one at most.
        private const int NEW_TILES = SIZE;
        private const float MOST_ROWS = 4f;

        // What is kept of a tile: for its east and then its south edge the light through it and the z it spans, then how many
        // covers it has (TileGrid.Covers) and their z. It does not depend on where the cells begin.
        private const int EDGES = 6, READ = EDGES + 1 + TileGrid.MAX_COVERS;

        private readonly TileGrid _tiles;
        private readonly Func<uint> _clock;

        // The tiles as last read, each at its world position modulo SIZE.
        private readonly int[] _tileX = new int[SIZE * SIZE];
        private readonly int[] _tileY = new int[SIZE * SIZE];
        private readonly byte[] _read = new byte[SIZE * SIZE * READ];
        private readonly List<(int x, int y)> _touched = new List<(int x, int y)>();

        private int _base = int.MinValue;
        private int _originX = int.MinValue, _originY = int.MinValue;
        private int _row;
        private float _rowsDue;
        private uint _lastRead, _lastRun;
        private int _next; // of the tiles around, those before this one are known
        private bool _changed = true, _settled;
        private int _sourcesHash;

        private Job _job;
        private Task _task;
        private Job _shown;

        public LightVolume(TileGrid tiles, Func<uint> clock = null)
        {
            _tiles = tiles;
            _clock = clock ?? (() => Time.Ticks);
            Array.Fill(_tileX, int.MinValue);
        }

        /// <summary>A finished spread: where it lies and its cells as two RGBA textures, SIZE wide and SIZE x LEVELS tall.</summary>
        internal sealed class Job
        {
            public int OriginX, OriginY, Base;
            public float Carry;
            public readonly byte[] Read = new byte[SIZE * SIZE * READ];

            /// <summary>The light through the edges of each cell.</summary>
            public readonly byte[] East = new byte[CELLS], South = new byte[CELLS];

            /// <summary>For each tile a bit for each cell that is closed below, and the lowest cell under the open sky.</summary>
            public readonly byte[] Floors = new byte[SIZE * SIZE], Open = new byte[SIZE * SIZE];
            public readonly List<Source> Sources = new List<Source>();
            public readonly Vector4[] Light = new Vector4[CELLS], Eased = new Vector4[CELLS];
            public readonly byte[] Values = new byte[CELLS * 4], Links = new byte[CELLS * 4];
            public bool Settled;
        }

        private Job _spare;

        /// <summary>
        /// Reads the tiles around (<paramref name="x"/>, <paramref name="y"/>) and starts another spread when
        /// something changed. <paramref name="floor"/> is the height of the floor there, which
        /// the cells line up with, or null to leave them as they are. True when a new result is
        /// ready in <paramref name="result"/>, to be used before the next call.
        /// </summary>
        public bool Update(int x, int y, int? floor, List<Source> sources, float carry, out Job result)
        {
            result = null;

            if (_task != null && _task.IsCompleted)
            {
                if (_task.IsCompletedSuccessfully)
                {
                    result = _job;
                    _settled = _job.Settled;
                    _spare = _shown;
                    _shown = _job;
                }
                else
                {
                    _spare = _job;
                }

                _job = null;
                _task = null;
            }

            Read(x, y, floor);

            int hash = Hash(sources, carry);
            uint now = _clock();
            bool due = _task == null && _next == SIZE * SIZE && (_shown == null || now - _lastRun >= STEP_MS);

            if (due && (_changed || !_settled || hash != _sourcesHash || _shown == null || _shown.OriginX != x - SIZE / 2 || _shown.OriginY != y - SIZE / 2))
            {
                _lastRun = now;
                _changed = false;
                _sourcesHash = hash;
                _job = _spare ?? new Job();
                _spare = null;
                Fill(_job, x - SIZE / 2, y - SIZE / 2, sources, carry);
                Job job = _job, before = _shown;
                _task = Task.Run(() => Spread(job, before));
            }

            return result != null;
        }

        /// <summary>Reads tile (x, y) again with the next <see cref="Update"/>: something on it changed (a door opened).</summary>
        public void Touch(int x, int y)
        {
            int t = Index(x, y);

            if (_tileX[t] == x && _tileY[t] == y)
            {
                _tileX[t] = int.MinValue;
                _touched.Add((x, y));
            }
        }

        /// <summary>Waits for a spread under way (tests).</summary>
        internal void Wait() => _task?.Wait();

        private static int Hash(List<Source> sources, float carry)
        {
            var hash = new HashCode();
            hash.Add(carry);

            foreach (Source s in sources)
            {
                // Flickering lights change a little every frame; only a visible change counts.
                hash.Add(s.X);
                hash.Add(s.Y);
                hash.Add((int)s.Z);
                hash.Add((int)(s.Colour.X * 16f));
                hash.Add((int)(s.Colour.Y * 16f));
                hash.Add((int)(s.Colour.Z * 16f));
            }

            return hash.ToHashCode();
        }

        private void Read(int x, int y, int? floor)
        {
            uint now = _clock();
            int bottom = floor.HasValue ? floor.Value - LEVELS_BELOW * LEVEL_HEIGHT : _base == int.MinValue ? -LEVELS_BELOW * LEVEL_HEIGHT : _base;

            if (bottom != _base)
            {
                _base = bottom;
                _changed = true;
            }

            int originX = x - SIZE / 2, originY = y - SIZE / 2;
            int left = NEW_TILES;

            if (originX != _originX || originY != _originY)
            {
                // All at once where you arrive, or when they came faster than they are read.
                if (_next != SIZE * SIZE || Math.Abs((long)originX - _originX) > 1 || Math.Abs((long)originY - _originY) > 1)
                {
                    left = int.MaxValue;
                }

                (_originX, _originY, _next) = (originX, originY, 0);
            }

            foreach ((int tx, int ty) in _touched)
            {
                if (tx >= originX && ty >= originY && tx < originX + SIZE && ty < originY + SIZE)
                {
                    ReadTile(Index(tx, ty), tx, ty);
                }
            }

            _touched.Clear();

            // New tiles first, the others in turn.
            for (; _next < SIZE * SIZE && left > 0; _next++)
            {
                int tx = originX + _next % SIZE, ty = originY + _next / SIZE, t = Index(tx, ty);

                if (_tileX[t] != tx || _tileY[t] != ty)
                {
                    ReadTile(t, tx, ty);
                    left--;
                }
            }

            _rowsDue = Math.Min(MOST_ROWS, _rowsDue + (now - _lastRead) * SIZE / REFRESH_MS);
            _lastRead = now;

            if (left < NEW_TILES)
            {
                return;
            }

            for (; _rowsDue >= 1f; _rowsDue -= 1f)
            {
                _row = (_row + 1) % SIZE;

                for (int i = 0; i < SIZE; i++)
                {
                    ReadTile(Index(originX + i, originY + _row), originX + i, originY + _row);
                }
            }
        }

        private static int Mod(int v) => (v % SIZE + SIZE) % SIZE;

        private static int Index(int x, int y) => Mod(y) * SIZE + Mod(x);

        private void ReadTile(int t, int x, int y)
        {
            _tileX[t] = x;
            _tileY[t] = y;

            _tiles.EastEdge(x, y, out byte east, out int eastMin, out int eastMax);
            _tiles.SouthEdge(x, y, out byte south, out int southMin, out int southMax);

            Span<int> covers = stackalloc int[TileGrid.MAX_COVERS];
            int n = _tiles.Covers(x, y, covers);
            Span<byte> read = stackalloc byte[READ];
            read.Clear();
            (read[0], read[1], read[2]) = (east, (byte)eastMin, (byte)eastMax);
            (read[3], read[4], read[5]) = (south, (byte)southMin, (byte)southMax);
            read[EDGES] = (byte)n;

            for (int i = 0; i < n; i++)
            {
                read[EDGES + 1 + i] = (byte)covers[i];
            }

            Span<byte> had = _read.AsSpan(t * READ, READ);

            if (!read.SequenceEqual(had))
            {
                read.CopyTo(had);
                _changed = true;
            }
        }

        /// <summary>Works out what closes the cells of <paramref name="job"/> from the tiles read.</summary>
        private static void Close(Job job)
        {
            const int LAYER = SIZE * SIZE;

            for (int o = 0; o < LAYER; o++)
            {
                ReadOnlySpan<byte> read = job.Read.AsSpan(o * READ, READ);
                int floors = 0, open = 0;

                for (int i = 0; i < read[EDGES]; i++)
                {
                    int level = CellOver((sbyte)read[EDGES + 1 + i], job.Base);
                    open = Math.Max(open, Math.Min(level, LEVELS));

                    if (level > 0 && level < LEVELS)
                    {
                        floors |= 1 << level;
                    }
                }

                job.Floors[o] = (byte)floors;
                job.Open[o] = (byte)open;

                for (int k = 0; k < LEVELS; k++)
                {
                    int z = job.Base + k * LEVEL_HEIGHT;
                    job.East[k * LAYER + o] = Link(read[0], (sbyte)read[1], (sbyte)read[2], z);
                    job.South[k * LAYER + o] = Link(read[3], (sbyte)read[4], (sbyte)read[5], z);
                }
            }
        }

        /// <summary>The cell whose bottom a floor or roof at <paramref name="z"/> is, cells starting at <paramref name="bottom"/>.</summary>
        internal static int CellOver(int z, int bottom)
        {
            int d = z - bottom + (LEVEL_HEIGHT - FLOOR_UP);

            return d < 0 ? 0 : d / LEVEL_HEIGHT;
        }

        // The player has to be this far (z) from the level the cells were laid by to lay them anew, where nothing else tells.
        private const int KEPT = 15;

        /// <summary>
        /// The height the cells line up with for a player at <paramref name="z"/>, or null to leave them as they are, at
        /// <paramref name="level"/> (null for none yet). A <paramref name="house"/>'s floor underfoot is that height itself. On
        /// the <paramref name="land"/> it is a multiple of <see cref="LEVEL_HEIGHT"/>, the same wherever one came from. On
        /// anything else, a flight of stairs above all, the cells only move by whole ones: laid by each step they would cut
        /// all the houses around at other heights with every step.
        /// </summary>
        internal static int? LevelFor(int z, bool house, bool land, int? level)
        {
            if (house)
            {
                return z;
            }

            if (level == null || land && level.Value % LEVEL_HEIGHT != 0)
            {
                return Whole(z);
            }

            return Math.Abs(z - level.Value) < KEPT ? null : level.Value + Whole(z - level.Value);
        }

        private static int Whole(int z) => (int)MathF.Round(z / (float)LEVEL_HEIGHT) * LEVEL_HEIGHT;

        /// <summary>
        /// Light through an edge for the cell from <paramref name="z"/> up: a wall lets
        /// <paramref name="light"/> (255 all) through over the heights it spans and all of it elsewhere.
        /// What is under its foot in the cell it begins in is the ground it stands on, not a gap.
        /// </summary>
        internal static byte Link(byte light, int min, int max, int z)
        {
            int covered = max > z && min < z + LEVEL_HEIGHT ? Math.Min(max - z, LEVEL_HEIGHT) : 0;

            if (light == TileGrid.OPEN || covered <= 0)
            {
                return TileGrid.OPEN;
            }

            // A window's wall is mostly wall: half of what the window itself lets through.
            float through = light / 255f * 0.5f;
            float open = 1f - covered / (float)LEVEL_HEIGHT;

            // A gap of a z or two over or under a wall is a drawing tolerance, not an opening.
            return (byte)MathF.Round(255f * (open <= 0.3f ? through : through + (1f - through) * open));
        }

        private void Fill(Job job, int originX, int originY, List<Source> sources, float carry)
        {
            job.OriginX = originX;
            job.OriginY = originY;
            job.Base = _base;
            job.Carry = Math.Clamp(carry, 0f, 0.98f);
            job.Sources.Clear();
            job.Sources.AddRange(sources);

            // Each row in two parts: from where the first tile is kept on, and round from the start.
            int split = Mod(originX), first = (SIZE - split) * READ;

            for (int j = 0; j < SIZE; j++)
            {
                int row = Mod(originY + j) * SIZE * READ, into = j * SIZE * READ;
                Array.Copy(_read, row + split * READ, job.Read, into, first);
                Array.Copy(_read, row, job.Read, into + first, split * READ);
            }
        }

        /// <summary>Spreads the light of <paramref name="job"/>, eased from what <paramref name="before"/> showed.</summary>
        internal static void Spread(Job job, Job before)
        {
            const int LAYER = SIZE * SIZE;
            Close(job);
            Vector4[] light = job.Light;
            byte[] east = job.East, south = job.South;

            for (int k = 0; k < LEVELS; k++)
            {
                for (int o = 0; o < LAYER; o++)
                {
                    light[k * LAYER + o] = new Vector4(0f, 0f, 0f, k >= job.Open[o] ? 1f : 0f);
                }
            }

            foreach (Source s in job.Sources)
            {
                int i = s.X - job.OriginX, j = s.Y - job.OriginY, k = (int)MathF.Floor((s.Z - job.Base) / LEVEL_HEIGHT);

                if (i >= 0 && j >= 0 && k >= 0 && i < SIZE && j < SIZE && k < LEVELS)
                {
                    ref Vector4 cell = ref light[k * LAYER + j * SIZE + i];
                    cell = Vector4.Max(cell, new Vector4(s.Colour, 0f));
                }
            }

            float straight = job.Carry / 255f;
            float slant = MathF.Pow(job.Carry, DIAGONAL) / (255f * 255f);
            float rise = MathF.Pow(job.Carry, LEVEL_HEIGHT * 4f / 31.1f);

            // Light through the corner between a cell and the one down-right (or down-left) of it:
            // by the more open of the two ways round.
            float DownRight(int c) => Math.Max(east[c] * south[c + 1], south[c] * east[c + SIZE]) * slant;
            float DownLeft(int c) => Math.Max(east[c - 1] * south[c - 1], south[c] * east[c + SIZE - 1]) * slant;

            for (int pass = 0; pass < 3; pass++)
            {
                for (int k = 0; k < LEVELS; k++)
                {
                    for (int j = 0; j < SIZE; j++)
                    {
                        for (int i = 0; i < SIZE; i++)
                        {
                            int o = j * SIZE + i, c = k * LAYER + o;
                            Vector4 v = light[c];

                            if (i > 0)
                            {
                                v = Vector4.Max(v, light[c - 1] * (east[c - 1] * straight));
                            }

                            if (j > 0)
                            {
                                v = Vector4.Max(v, light[c - SIZE] * (south[c - SIZE] * straight));

                                if (i > 0)
                                {
                                    v = Vector4.Max(v, light[c - SIZE - 1] * DownRight(c - SIZE - 1));
                                }

                                if (i < SIZE - 1)
                                {
                                    v = Vector4.Max(v, light[c - SIZE + 1] * DownLeft(c - SIZE + 1));
                                }
                            }

                            if (k > 0 && (job.Floors[o] & (1 << k)) == 0)
                            {
                                v = Vector4.Max(v, light[c - LAYER] * rise);
                            }

                            light[c] = v;
                        }
                    }
                }

                for (int k = LEVELS - 1; k >= 0; k--)
                {
                    for (int j = SIZE - 1; j >= 0; j--)
                    {
                        for (int i = SIZE - 1; i >= 0; i--)
                        {
                            int o = j * SIZE + i, c = k * LAYER + o;
                            Vector4 v = light[c];

                            if (i < SIZE - 1)
                            {
                                v = Vector4.Max(v, light[c + 1] * (east[c] * straight));
                            }

                            if (j < SIZE - 1)
                            {
                                v = Vector4.Max(v, light[c + SIZE] * (south[c] * straight));

                                if (i < SIZE - 1)
                                {
                                    v = Vector4.Max(v, light[c + SIZE + 1] * DownRight(c));
                                }

                                if (i > 0)
                                {
                                    v = Vector4.Max(v, light[c + SIZE - 1] * DownLeft(c));
                                }
                            }

                            if (k < LEVELS - 1 && (job.Floors[o] & (1 << (k + 1))) == 0)
                            {
                                v = Vector4.Max(v, light[c + LAYER] * rise);
                            }

                            light[c] = v;
                        }
                    }
                }
            }

            Finish(job, before);
        }

        /// <summary>Smooths each cell with those open to it, eases it from the result before, and writes the textures.</summary>
        private static void Finish(Job job, Job before)
        {
            const int LAYER = SIZE * SIZE;
            int di = 0, dj = 0, dk = 0;
            bool ease = before != null && (job.Base - before.Base) % LEVEL_HEIGHT == 0;

            if (ease)
            {
                di = job.OriginX - before.OriginX;
                dj = job.OriginY - before.OriginY;
                dk = (job.Base - before.Base) / LEVEL_HEIGHT;
            }

            float most = 0f;

            for (int k = 0; k < LEVELS; k++)
            {
                for (int j = 0; j < SIZE; j++)
                {
                    for (int i = 0; i < SIZE; i++)
                    {
                        int c = k * LAYER + j * SIZE + i;
                        Vector4 sum = job.Light[c] * 2f;
                        float weight = 2f;

                        void Add(int from, byte link)
                        {
                            float w = link / 255f;
                            sum += job.Light[from] * w;
                            weight += w;
                        }

                        if (i > 0)
                        {
                            Add(c - 1, job.East[c - 1]);
                        }

                        if (i < SIZE - 1)
                        {
                            Add(c + 1, job.East[c]);
                        }

                        if (j > 0)
                        {
                            Add(c - SIZE, job.South[c - SIZE]);
                        }

                        if (j < SIZE - 1)
                        {
                            Add(c + SIZE, job.South[c]);
                        }

                        Vector4 v = Vector4.Min(sum / weight, Vector4.One);
                        int bi = i + di, bj = j + dj, bk = k + dk;

                        if (ease && bi >= 0 && bj >= 0 && bk >= 0 && bi < SIZE && bj < SIZE && bk < LEVELS)
                        {
                            Vector4 was = before.Eased[bk * LAYER + bj * SIZE + bi];
                            Vector4 change = Vector4.Abs(v - was);
                            most = Math.Max(most, Math.Max(Math.Max(change.X, change.Y), Math.Max(change.Z, change.W)));
                            v = Vector4.Lerp(was, v, EASE);
                        }

                        job.Eased[c] = v;
                        int b = c * 4;
                        job.Values[b] = ToByte(v.X);
                        job.Values[b + 1] = ToByte(v.Y);
                        job.Values[b + 2] = ToByte(v.Z);
                        job.Values[b + 3] = ToByte(v.W);
                        job.Links[b] = job.East[c];
                        job.Links[b + 1] = job.South[c];
                        job.Links[b + 2] = k < LEVELS - 1 && (job.Floors[j * SIZE + i] & (1 << (k + 1))) == 0 ? TileGrid.OPEN : (byte)0;
                    }
                }
            }

            job.Settled = most < 1f / 255f;
        }

        private static byte ToByte(float v) => (byte)(v * 255f + 0.5f);
    }
}
