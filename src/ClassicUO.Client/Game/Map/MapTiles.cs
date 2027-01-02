// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.IO;

namespace ClassicUO.Game.Map
{
    /// <summary>
    /// The land and statics of a facet as the map files have them, for work done beside the game. The game's own readers may be
    /// reading somewhere else meanwhile, so it opens the files for itself. One task at a time may use it.
    /// </summary>
    internal sealed class MapTiles : IDisposable
    {
        private const int BLOCK = 8, CELLS = BLOCK * BLOCK;

        // Blocks each way that are kept, a power of two: more than the largest map made from them has.
        private const int KEPT = 32;

        private readonly IndexMap[] _blocks;
        private readonly int _blocksHigh;
        private readonly StaticTiles[] _data;
        private readonly Dictionary<string, UOFile> _files = new Dictionary<string, UOFile>();
        private readonly int[] _keptX = new int[KEPT * KEPT], _keptY = new int[KEPT * KEPT];
        private readonly bool[] _any = new bool[KEPT * KEPT];
        private readonly MapCells[] _cells = new MapCells[KEPT * KEPT * CELLS];
        private StaticsBlock[] _statics = new StaticsBlock[1024];

        private MapTiles(int map, IndexMap[] blocks, int blocksHigh, StaticTiles[] data)
        {
            Index = map;
            _blocks = blocks;
            _blocksHigh = blocksHigh;
            _data = data;
            LandAt = TryGetLand;
            Forget();
        }

        /// <summary>The facet.</summary>
        public int Index { get; }

        /// <summary>As <see cref="Map.LandAt"/>. Always the same one, by which the maps know it is the same land.</summary>
        public MountainSnow.LandAt LandAt { get; }

        /// <summary>
        /// The tiles of a facet: <paramref name="had"/> if those are still of it, or else others, with <paramref name="had"/> put away.
        /// No task may be using that.
        /// </summary>
        public static MapTiles For(int map, UOFileManager files, MapTiles had)
        {
            int of = map;
            files.Maps.SanitizeMapIndex(ref of);
            IndexMap[] blocks = files.Maps.BlockData[of];

            if (had != null && had.Index == map && had._blocks == blocks)
            {
                return had;
            }

            had?.Dispose();

            return new MapTiles(map, blocks, files.Maps.MapBlocksSize[map, 1], files.TileData.StaticData);
        }

        /// <summary>Reads everything from the files again: with each new task, as a server can change them.</summary>
        public void Forget() => Array.Fill(_keptX, int.MinValue);

        private bool TryGetLand(int x, int y, out ushort graphic, out sbyte z)
        {
            graphic = 0;
            z = 0;

            if (x < 0 || y < 0)
            {
                return false;
            }

            int blockX = x / BLOCK, blockY = y / BLOCK, at = blockY % KEPT * KEPT + blockX % KEPT;

            if (_keptX[at] != blockX || _keptY[at] != blockY)
            {
                Keep(at, blockX, blockY);
            }

            if (!_any[at])
            {
                return false;
            }

            ref readonly MapCells cell = ref _cells[at * CELLS + y % BLOCK * BLOCK + x % BLOCK];
            graphic = (ushort)(cell.TileID & 0x3FFF);
            z = cell.Z;

            return true;
        }

        private void Keep(int at, int blockX, int blockY)
        {
            IndexMap block = BlockAt(blockX, blockY);
            _any[at] = block.IsValid() && block.MapFile != null;

            if (_any[at])
            {
                UOFile file = Open(block.MapFile);
                file.Seek((long)block.MapAddress, SeekOrigin.Begin);
                MapBlock land = file.Read<MapBlock>();

                for (int i = 0; i < CELLS; i++)
                {
                    _cells[at * CELLS + i] = land.Cells[i];
                }
            }

            (_keptX[at], _keptY[at]) = (blockX, blockY);
        }

        /// <summary>As <see cref="Map.AddStatics"/>.</summary>
        public void AddStatics(int blockX, int blockY, List<RoadMap.Piece> into)
        {
            if (blockX < 0 || blockY < 0)
            {
                return;
            }

            IndexMap block = BlockAt(blockX, blockY);

            if (!block.IsValid() || block.StaticFile == null || block.StaticAddress == 0 || block.StaticCount == 0)
            {
                return;
            }

            if (_statics.Length < block.StaticCount)
            {
                _statics = new StaticsBlock[block.StaticCount];
            }

            Span<StaticsBlock> statics = _statics.AsSpan(0, (int)block.StaticCount);
            UOFile file = Open(block.StaticFile);
            file.Seek((long)block.StaticAddress, SeekOrigin.Begin);
            file.Read(MemoryMarshal.AsBytes(statics));
            Map.AddPieces(statics, _data, into);
        }

        private IndexMap BlockAt(int blockX, int blockY)
        {
            int block = blockX * _blocksHigh + blockY;

            return block >= _blocks.Length ? IndexMap.Invalid : _blocks[block];
        }

        private UOFile Open(FileReader file)
        {
            if (!_files.TryGetValue(file.FilePath, out UOFile own))
            {
                _files[file.FilePath] = own = new UOFile(file.FilePath);
            }

            return own;
        }

        /// <summary>Closes the files once <paramref name="work"/>, which may be using them, has ended.</summary>
        public void DisposeAfter(Task work)
        {
            if (work == null || work.IsCompleted)
            {
                Dispose();
            }
            else
            {
                work.ContinueWith(_ => Dispose(), TaskScheduler.Default);
            }
        }

        public void Dispose()
        {
            foreach (UOFile file in _files.Values)
            {
                file.Dispose();
            }

            _files.Clear();
        }
    }
}
