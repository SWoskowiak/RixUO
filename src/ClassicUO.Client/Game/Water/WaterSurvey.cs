// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassicUO.Assets;
using ClassicUO.Game.Materials;
using ClassicUO.IO;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// Finds the bodies of water of a facet in the map files, once, beside the game. Where that fails all water is like a lake.
    /// </summary>
    internal sealed class WaterSurvey
    {
        // Water drawn as a static, over land that lies deeper.
        private const ushort FIRST_WATER = 0x1796, LAST_WATER = 0x17B2;

        private const int BLOCK = 8;

        private readonly Dictionary<int, Task<WaterBodies>> _maps = new Dictionary<int, Task<WaterBodies>>();

        /// <summary>Whether this static is water to the brim of its tile.</summary>
        public static bool IsWater(ushort graphic) => graphic is >= FIRST_WATER and <= LAST_WATER;

        /// <summary>The waters of a facet. False as long as they are not known; null if they could not be read.</summary>
        public bool TryGet(int map, MapLoader maps, MaterialLibrary library, out WaterBodies bodies)
        {
            bodies = null;

            if (!_maps.TryGetValue(map, out Task<WaterBodies> task))
            {
                IndexMap[] blocks = maps.BlockData[map];

                if (blocks == null)
                {
                    return true;
                }

                int width = maps.MapBlocksSize[map, 0], height = maps.MapBlocksSize[map, 1];
                var land = new bool[0x4000];

                for (int i = 0; i < land.Length; i++)
                {
                    land[i] = library.Land((ushort)i) == TileMaterial.Water;
                }

                _maps[map] = task = Task.Run(() => Survey(blocks, width, height, land));
            }

            if (task.IsCompletedSuccessfully)
            {
                bodies = task.Result;
            }

            return task.IsCompleted;
        }

        private static WaterBodies Survey(IndexMap[] blocks, int blocksWide, int blocksHigh, bool[] land)
        {
            // The game's own readers may be reading somewhere else meanwhile: these are for this alone.
            var files = new Dictionary<string, UOFile>();

            UOFile Open(FileReader file)
            {
                if (!files.TryGetValue(file.FilePath, out UOFile own))
                {
                    files[file.FilePath] = own = new UOFile(file.FilePath);
                }

                return own;
            }

            try
            {
                int width = blocksWide * BLOCK, height = blocksHigh * BLOCK;
                var water = new bool[width * height];
                var statics = new StaticsBlock[1024];

                for (int i = 0; i < blocks.Length; i++)
                {
                    IndexMap block = blocks[i];
                    int corner = i % blocksHigh * BLOCK * width + i / blocksHigh * BLOCK;

                    if (block.MapFile == null || !block.IsValid())
                    {
                        continue;
                    }

                    UOFile map = Open(block.MapFile);
                    map.Seek((long)block.MapAddress, SeekOrigin.Begin);
                    MapBlock cells = map.Read<MapBlock>();

                    for (int c = 0; c < BLOCK * BLOCK; c++)
                    {
                        water[corner + c / BLOCK * width + c % BLOCK] = land[cells.Cells[c].TileID & 0x3FFF];
                    }

                    if (block.StaticFile == null || block.StaticCount == 0)
                    {
                        continue;
                    }

                    UOFile file = Open(block.StaticFile);
                    Span<StaticsBlock> pieces = statics.AsSpan(0, (int)Math.Min(block.StaticCount, statics.Length));
                    file.Seek((long)block.StaticAddress, SeekOrigin.Begin);
                    file.Read(MemoryMarshal.AsBytes(pieces));

                    foreach (ref readonly StaticsBlock s in pieces)
                    {
                        if (IsWater(s.Color) && s.X < BLOCK && s.Y < BLOCK)
                        {
                            water[corner + s.Y * width + s.X] = true;
                        }
                    }
                }

                return WaterBodies.Find(water, width, height);
            }
            catch (Exception ex)
            {
                Log.Warn($"the waters of the map could not be read: {ex.Message}");

                throw;
            }
            finally
            {
                foreach (UOFile file in files.Values)
                {
                    file.Dispose();
                }
            }
        }
    }
}
