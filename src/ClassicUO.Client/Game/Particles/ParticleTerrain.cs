// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Water;

namespace ClassicUO.Game.Particles
{
    /// <summary>What particles can collide with. Kept as an interface so tests can use a flat floor.</summary>
    internal interface IParticleTerrain
    {
        /// <summary>Highest surface top on the tile that is at or below <paramref name="maxZ"/>; <see cref="NO_GROUND"/> if none.</summary>
        float GetGroundZ(int x, int y, float maxZ);

        /// <summary>True if a wall or other blocking static on the tile spans height <paramref name="z"/>.</summary>
        bool IsBlocked(int x, int y, float z);

        /// <summary>How high the water on the tile is; <see cref="ParticleTerrainConstants.NO_GROUND"/> where there is none.</summary>
        float GetWaterZ(int x, int y) => ParticleTerrainConstants.NO_GROUND;

        /// <summary>
        /// Like <see cref="GetGroundZ(int, int, float)"/>, and says whether the scene currently hides
        /// that surface (a roof or upper floor while the player is indoors). Particles above a
        /// hidden surface would float in the cut-away part of a building, so they are removed.
        /// </summary>
        float GetGroundZ(int x, int y, float maxZ, out bool hidden)
        {
            hidden = false;

            return GetGroundZ(x, y, maxZ);
        }
    }

    internal static class ParticleTerrainConstants
    {
        public const float NO_GROUND = -1000f;
    }

    internal sealed class FlatParticleTerrain : IParticleTerrain
    {
        public float Z;

        public float GetGroundZ(int x, int y, float maxZ) => Z <= maxZ ? Z : ParticleTerrainConstants.NO_GROUND;

        public bool IsBlocked(int x, int y, float z) => false;
    }

    /// <summary>
    /// Reads surfaces and walls from the loaded map, cached per tile in a small direct-mapped
    /// table so thousands of particles cost one array lookup each. Entries expire so doors,
    /// house customisation and map changes are picked up without explicit invalidation.
    /// </summary>
    internal sealed class WorldParticleTerrain : IParticleTerrain
    {
        private const int GRID = 128; // power of two
        private const int MASK = GRID - 1;
        private const int MAX_SURFACES = 6;
        private const int MAX_BLOCKS = 4;
        private const uint TTL_MS = 750;

        private readonly World _world;
        private readonly int[] _cellX = new int[GRID * GRID];
        private readonly int[] _cellY = new int[GRID * GRID];
        private readonly uint[] _cellTime = new uint[GRID * GRID];
        private readonly byte[] _surfaceCount = new byte[GRID * GRID];
        private readonly sbyte[] _surfaces = new sbyte[GRID * GRID * MAX_SURFACES];
        private readonly sbyte[] _surfaceBase = new sbyte[GRID * GRID * MAX_SURFACES];
        private readonly byte[] _surfaceKind = new byte[GRID * GRID * MAX_SURFACES];
        private readonly byte[] _blockCount = new byte[GRID * GRID];
        private readonly short[] _blockMin = new short[GRID * GRID * MAX_BLOCKS];
        private readonly short[] _blockMax = new short[GRID * GRID * MAX_BLOCKS];
        private readonly float[] _water = new float[GRID * GRID];
        private int _mapIndex = -1;

        private const byte KIND_LAND = 0, KIND_STATIC = 1, KIND_ROOF = 2;

        // What the scene hides right now (GameScene's _maxZ, _maxGroundZ and _noDrawRoofs).
        private int _hideFromZ = int.MaxValue, _hideLandOverZ = int.MaxValue;
        private bool _hideRoofs;

        public WorldParticleTerrain(World world)
        {
            _world = world;
            Invalidate();
        }

        public void Invalidate()
        {
            Array.Fill(_cellX, int.MinValue);
        }

        /// <summary>
        /// Mirrors the scene's roof hiding: statics whose z is at or above <paramref name="hideFromZ"/>,
        /// and roofs when <paramref name="hideRoofs"/> is set, are not drawn; nor is land over
        /// <paramref name="hideLandOverZ"/>, with the player in a cellar or a cave under it.
        /// </summary>
        public void SetHiddenSurfaces(int hideFromZ, bool hideRoofs, int hideLandOverZ)
        {
            _hideLandOverZ = hideLandOverZ;
            _hideFromZ = hideFromZ;
            _hideRoofs = hideRoofs;
        }

        public float GetGroundZ(int x, int y, float maxZ, out bool hidden)
        {
            hidden = false;
            int cell = Lookup(x, y);

            if (cell < 0)
            {
                return ParticleTerrainConstants.NO_GROUND;
            }

            float best = ParticleTerrainConstants.NO_GROUND;
            int bestIndex = -1;
            int baseIndex = cell * MAX_SURFACES;

            for (int i = 0, n = _surfaceCount[cell]; i < n; i++)
            {
                float top = _surfaces[baseIndex + i];

                if (top <= maxZ && top > best)
                {
                    best = top;
                    bestIndex = baseIndex + i;
                }
            }

            if (bestIndex >= 0)
            {
                byte kind = _surfaceKind[bestIndex];
                hidden = kind == KIND_LAND
                    ? _surfaceBase[bestIndex] > _hideLandOverZ
                    : _surfaceBase[bestIndex] >= _hideFromZ || (_hideRoofs && kind == KIND_ROOF);
            }

            return best;
        }

        public float GetGroundZ(int x, int y, float maxZ) => GetGroundZ(x, y, maxZ, out _);

        public float GetWaterZ(int x, int y)
        {
            int cell = Lookup(x, y);

            return cell < 0 ? ParticleTerrainConstants.NO_GROUND : _water[cell];
        }

        public bool IsBlocked(int x, int y, float z)
        {
            int cell = Lookup(x, y);

            if (cell < 0)
            {
                return false;
            }

            int baseIndex = cell * MAX_BLOCKS;

            for (int i = 0, n = _blockCount[cell]; i < n; i++)
            {
                if (z >= _blockMin[baseIndex + i] && z < _blockMax[baseIndex + i])
                {
                    return true;
                }
            }

            return false;
        }

        private int Lookup(int x, int y)
        {
            if (x < 0 || y < 0)
            {
                return -1;
            }

            if (_world.Map == null)
            {
                return -1;
            }

            if (_world.MapIndex != _mapIndex)
            {
                _mapIndex = _world.MapIndex;
                Invalidate();
            }

            int cell = ((y & MASK) << 7) | (x & MASK);

            if (_cellX[cell] != x || _cellY[cell] != y || Time.Ticks - _cellTime[cell] > TTL_MS)
            {
                Build(cell, x, y);
            }

            return cell;
        }

        private void Build(int cell, int x, int y)
        {
            _cellX[cell] = x;
            _cellY[cell] = y;
            _cellTime[cell] = Time.Ticks;

            int surfaces = 0;
            int blocks = 0;
            float water = ParticleTerrainConstants.NO_GROUND;
            int sBase = cell * MAX_SURFACES;
            int bBase = cell * MAX_BLOCKS;

            GameObject head = _world.Map.GetTile(x, y, false);

            for (GameObject o = head; o != null; o = o.TNext)
            {
                if (o.IsDestroyed)
                {
                    continue;
                }

                switch (o)
                {
                    case Land land:
                        sbyte landZ = land.IsStretched ? land.AverageZ : land.Z;
                        AddSurface(ref surfaces, sBase, landZ, land.Z, KIND_LAND);

                        if (MaterialLibrary.Instance.Land(land.Graphic) == TileMaterial.Water)
                        {
                            water = Math.Max(water, landZ);
                        }

                        break;

                    case Static s:
                        water = WaterSurvey.IsWater(s.Graphic) ? Math.Max(water, s.Z) : water;
                        AddStatic(ref s.ItemData, s.Z, ref surfaces, sBase, ref blocks, bBase);

                        break;

                    case Multi m:
                        AddStatic(ref m.ItemData, m.Z, ref surfaces, sBase, ref blocks, bBase);

                        break;

                    case Item item when item.OnGround && !item.IsMulti:
                        AddStatic(ref item.ItemData, item.Z, ref surfaces, sBase, ref blocks, bBase);

                        break;
                }
            }

            _water[cell] = water;
            _surfaceCount[cell] = (byte)surfaces;
            _blockCount[cell] = (byte)blocks;
        }

        private void AddStatic(ref StaticTiles data, sbyte z, ref int surfaces, int sBase, ref int blocks, int bBase)
        {
            int height = data.IsBridge ? data.Height / 2 : data.Height;

            if (data.IsSurface || data.IsRoof)
            {
                AddSurface(ref surfaces, sBase, Math.Clamp(z + height, sbyte.MinValue, sbyte.MaxValue), z, data.IsRoof ? KIND_ROOF : KIND_STATIC);
            }
            else if (data.IsImpassable && data.Height > 0 && blocks < MAX_BLOCKS)
            {
                _blockMin[bBase + blocks] = z;
                _blockMax[bBase + blocks] = (short)(z + data.Height);
                blocks++;
            }
        }

        private void AddSurface(ref int count, int baseIndex, int top, sbyte baseZ, byte kind)
        {
            if (count < MAX_SURFACES)
            {
                SetSurface(baseIndex + count++, top, baseZ, kind);

                return;
            }

            // Keep the highest surfaces: replace the lowest one if this is above it.
            int lowest = 0;

            for (int i = 1; i < MAX_SURFACES; i++)
            {
                if (_surfaces[baseIndex + i] < _surfaces[baseIndex + lowest])
                {
                    lowest = i;
                }
            }

            if (top > _surfaces[baseIndex + lowest])
            {
                SetSurface(baseIndex + lowest, top, baseZ, kind);
            }
        }

        private void SetSurface(int index, int top, sbyte baseZ, byte kind)
        {
            _surfaces[index] = (sbyte)top;
            _surfaceBase[index] = baseZ;
            _surfaceKind[index] = kind;
        }
    }
}
