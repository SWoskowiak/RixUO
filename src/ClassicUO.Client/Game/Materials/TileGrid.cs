// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Materials
{
    /// <summary>One thing on a tile, as the grid needs it.</summary>
    internal struct TilePiece
    {
        public bool IsLand;
        public sbyte Z;

        /// <summary>For land that is drawn: its lowest corner, plus <see cref="LAND_LOW"/>; 0 for other pieces and for holes in it.</summary>
        public short LandLow;

        /// <summary>Added to <see cref="LandLow"/>, which is never 0 then.</summary>
        public const short LAND_LOW = 1000;

        /// <summary>Height in z (tiledata), 0 for land.</summary>
        public byte Height;

        public TileMaterial Material;
        public LightBlock Block;
        public WallEdge Edge;

        /// <summary>Light passing through it where it blocks, 0..1.</summary>
        public float Light;

        /// <summary>A window's opening, in z over its foot; both 0 for what is alike all over.</summary>
        public byte Sill, Head;

        /// <summary>Something to stand on: land, a floor, a flat rug.</summary>
        public bool IsSurface;

        public bool IsRoof;

        /// <summary>A storey's floor: flat, part of the map or a house (not land, a roof or furniture).</summary>
        public bool IsFloor;

        /// <summary>A light hung on a wall (a sconce, a wall torch, a fireplace): it shines from the wall's front.</summary>
        public bool WallLight;

        /// <summary>A door: it stops light only while shut, standing in line with the wall.</summary>
        public bool IsDoor;

        /// <summary>A post or a column: it stops light only along a wall going on from it.</summary>
        public bool IsPost;

        /// <summary>Something that shines, on a wall or not.</summary>
        public bool IsLamp;

        /// <summary>The front edges a wall, or a block drawn like one, stands on: a lamp can stand on top of it.</summary>
        public WallEdge Ledge;

        /// <summary>How tall that is, in z: a block's whole height, though one steps up only half of it.</summary>
        public byte LedgeHeight;
    }

    /// <summary>Lists what is on a tile; the world in the game, a table in tests.</summary>
    internal interface ITilePieceSource
    {
        /// <summary>Changes when everything must be rebuilt (new rules, another map).</summary>
        int Version { get; }

        void Collect(int x, int y, List<TilePiece> into);
    }

    /// <summary>
    /// What each tile holds, as far as light, footsteps and weather care: walls on its front edges
    /// (east, between x and x + 1; south, between y and y + 1) and the light they let through,
    /// anything blocking its whole tile (trees), and the surfaces one can stand on with their
    /// materials. Tiles are read from the world when first asked for and kept in a small
    /// direct-mapped cache; entries expire so doors opening and houses changing are picked up.
    ///
    /// World positions here put tile centres on whole numbers, as the screen does: tile (x, y)
    /// covers x - 0.5 .. x + 0.5.
    /// </summary>
    internal sealed class TileGrid
    {
        public const int GRID = 128; // power of two
        private const int MASK = GRID - 1;
        private const int MAX_SURFACES = 8;
        private const uint TTL_MS = 500;

        /// <summary>Light value meaning nothing is in the way.</summary>
        public const byte OPEN = 255;

        /// <summary>Most tile edges a ray crosses; lights reach about 8 tiles each way.</summary>
        public const int MAX_STEPS = 32;

        /// <summary>How far under a wall's top something must be for the wall to shade it, in z.</summary>
        public const float TOP_TOLERANCE = 0.5f;

        private readonly ITilePieceSource _source;
        private readonly Func<uint> _clock;
        private readonly List<TilePiece> _pieces = new List<TilePiece>();
        private readonly List<TilePiece> _neighbours = new List<TilePiece>();

        private readonly int[] _cellX = new int[GRID * GRID];
        private readonly int[] _cellY = new int[GRID * GRID];
        private readonly uint[] _cellTime = new uint[GRID * GRID];
        private readonly byte[] _east = new byte[GRID * GRID];
        private readonly byte[] _south = new byte[GRID * GRID];
        private readonly byte[] _centre = new byte[GRID * GRID];

        // For FillTextures: how many tiles off the nearest is that stops light.
        private byte[] _away = Array.Empty<byte>();

        // The z each front edge stops light over. The two together, with posts that stop none, are
        // where a light on the tile hangs on a wall (LightOrigin).
        private readonly sbyte[] _eastMin = new sbyte[GRID * GRID];
        private readonly sbyte[] _eastMax = new sbyte[GRID * GRID];
        private readonly sbyte[] _southMin = new sbyte[GRID * GRID];
        private readonly sbyte[] _southMax = new sbyte[GRID * GRID];

        // Windows: where the lowest opening of each front edge starts, how tall it is with the storeys
        // that repeat it (PackOpening, 0 for none), and the light it lets through. Around the
        // openings such an edge is solid wall.
        private readonly sbyte[] _eastSill = new sbyte[GRID * GRID];
        private readonly sbyte[] _southSill = new sbyte[GRID * GRID];
        private readonly byte[] _eastOpening = new byte[GRID * GRID];
        private readonly byte[] _southOpening = new byte[GRID * GRID];
        private readonly byte[] _eastGlass = new byte[GRID * GRID];
        private readonly byte[] _southGlass = new byte[GRID * GRID];
        private readonly List<EdgePiece> _eastPieces = new List<EdgePiece>();
        private readonly List<EdgePiece> _southPieces = new List<EdgePiece>();

        /// <summary>A storey's height in z: windows over one another repeat this far apart (Occlusion.fxh STOREY).</summary>
        public const int STOREY = 20;

        /// <summary>How tall a lamp shines, with what it lights up close by (the hand and chest of whoever carries it), in z: how soft a sill's shadow is.</summary>
        private const float LAMP_HEIGHT = 8f;

        private const int OPENING_TALL = 32, MOST_STOREYS = 8;

        private readonly record struct EdgePiece(int Low, int Top, int Sill, int Head, float Light);
        private readonly sbyte[] _edgeMin = new sbyte[GRID * GRID];
        private readonly sbyte[] _edgeMax = new sbyte[GRID * GRID];
        private readonly sbyte[] _centreMin = new sbyte[GRID * GRID];
        private readonly sbyte[] _centreMax = new sbyte[GRID * GRID];
        private readonly bool[] _wallLight = new bool[GRID * GRID];

        // The front edges holding a wall (not a door) a light can hang on: 1 south, 2 east.
        private readonly byte[] _mount = new byte[GRID * GRID];
        private const byte MOUNT_SOUTH = 1, MOUNT_EAST = 2;

        // The front edges with a wall a lamp stands on top of (LightOrigin), and the z of that top.
        private readonly byte[] _ledge = new byte[GRID * GRID];
        private readonly sbyte[] _ledgeTop = new sbyte[GRID * GRID];

        // How far a lamp's foot may be under or over the top of the wall it stands on, how far its flame
        // over that, in z, and where on the wall it shines from: just in front of its face.
        private const int LEDGE_SLACK = 2, LEDGE_FLAME = 20;
        private const float LEDGE_FRONT = 0.6f;

        // How much nearer one front edge a light must be, in tiles, to hang on that one alone.
        private const float MOUNT_SIDE = 0.2f;
        private readonly byte[] _surfaceCount = new byte[GRID * GRID];
        private readonly sbyte[] _surfaceBase = new sbyte[GRID * GRID * MAX_SURFACES];
        private readonly sbyte[] _surfaceTop = new sbyte[GRID * GRID * MAX_SURFACES];
        private readonly TileMaterial[] _surfaceMaterial = new TileMaterial[GRID * GRID * MAX_SURFACES];
        private readonly bool[] _surfaceRoof = new bool[GRID * GRID * MAX_SURFACES];

        // House floors (flat surfaces, not land or roofs) per tile: a light on one keeps to its
        // storey (see HouseFloorUnder).
        public const int MAX_FLOORS = 4;

        /// <summary>The most <see cref="Covers"/> there are.</summary>
        public const int MAX_COVERS = MAX_FLOORS + MAX_SURFACES + 2;
        public const int FLOOR_HEIGHT = 2;

        // A light lights nothing this far or more below the house floor it stands on: a storey, by
        // height alone. Steps and ground at a raised floor's edge are less (Occlusion.fxh STOREY_DROP).
        public const float STOREY_DROP = 15f;

        // Surfaces no further apart than this (z) are a foundation's blocks and the floor on them.
        private const int FOUNDATION_STEP = 7;
        private readonly byte[] _floorCount = new byte[GRID * GRID];

        // The land where it is the ceiling of a cellar, NO_CEILING where it is none.
        private readonly sbyte[] _landCeiling = new sbyte[GRID * GRID];
        private const sbyte NO_CEILING = sbyte.MaxValue;

        // How far (z) under the land something has to lie for a cellar.
        private const int CELLAR = 10;
        private readonly sbyte[] _floors = new sbyte[GRID * GRID * MAX_FLOORS];
        private int _version = int.MinValue;

        public TileGrid(ITilePieceSource source, Func<uint> clock = null)
        {
            _source = source;
            _clock = clock ?? (() => Time.Ticks);
            Invalidate();
        }

        /// <summary>Told of each tile that is forgotten (see <see cref="Touch"/>), which may not hold its new things yet.</summary>
        public Action<int, int> Touched { get; set; }

        public void Invalidate()
        {
            Array.Fill(_cellX, int.MinValue);
        }

        /// <summary>Forgets tile (x, y), so it is read again when next asked for: something on it changed (a door opened).</summary>
        public void Touch(int x, int y)
        {
            Touched?.Invoke(x, y);
            int cell = ((y & MASK) << 7) | (x & MASK);

            if (_cellX[cell] == x && _cellY[cell] == y)
            {
                _cellX[cell] = int.MinValue;
            }
        }

        /// <summary>The wall on tile (x, y)'s east edge: light through it (255 = open) and the z it spans.</summary>
        public void EastEdge(int x, int y, out byte light, out int zMin, out int zMax)
        {
            int c = Lookup(x, y);
            light = _east[c];
            zMin = _eastMin[c];
            zMax = _eastMax[c];
        }

        /// <summary>The wall on tile (x, y)'s south edge: light through it (255 = open) and the z it spans.</summary>
        public void SouthEdge(int x, int y, out byte light, out int zMin, out int zMax)
        {
            int c = Lookup(x, y);
            light = _south[c];
            zMin = _southMin[c];
            zMax = _southMax[c];
        }

        /// <summary>The window in tile (x, y)'s east or else south edge: the z its lowest opening starts and ends at, and the light through it. False for none.</summary>
        public bool Window(int x, int y, bool east, out int sill, out int head, out byte light)
        {
            int c = Lookup(x, y);
            byte opening = east ? _eastOpening[c] : _southOpening[c];
            sill = east ? _eastSill[c] : _southSill[c];
            head = sill + opening % OPENING_TALL;
            light = east ? _eastGlass[c] : _southGlass[c];

            return opening != 0;
        }

        /// <summary>The heights of the house floors and roofs over tile (x, y), and of the land over a cellar, into <paramref name="into"/>; how many.</summary>
        public int Covers(int x, int y, Span<int> into)
        {
            int c = Lookup(x, y);
            int n = 0;

            for (int i = 0; i < _floorCount[c] && n < into.Length; i++)
            {
                into[n++] = _floors[c * MAX_FLOORS + i];
            }

            for (int i = 0; i < _surfaceCount[c] && n < into.Length; i++)
            {
                int s = c * MAX_SURFACES + i;

                if (_surfaceRoof[s])
                {
                    into[n++] = _surfaceBase[s];
                }
            }

            if (n < into.Length && _landCeiling[c] != NO_CEILING)
            {
                into[n++] = _landCeiling[c];
            }

            if (n < into.Length && MissingRoof(x, y, out int z))
            {
                into[n++] = z;
            }

            return n;
        }

        // The widest hole in a roof that is taken for a mistake of the map, and how far over a floor (z) roofs begin.
        private const int ROOF_GAP = 2, UNDER_ROOF = 10;

        /// <summary>
        /// Whether the roof of a house has a small hole over tile (x, y), as some on the map do: a built floor under it, and roof
        /// on all four sides with no more than <see cref="ROOF_GAP"/> tiles without between them. <paramref name="z"/>: how
        /// high the lowest of those is. Neither snow nor the light of the sky comes in there.
        /// </summary>
        private bool MissingRoof(int x, int y, out int z)
        {
            z = int.MaxValue;
            int c = Lookup(x, y);

            int from = int.MaxValue;

            // The land itself is the floor of many a house. Grass or earth is a yard's.
            for (int i = 0, n = _surfaceCount[c]; i < n; i++)
            {
                int s = c * MAX_SURFACES + i;

                if (!_surfaceRoof[s] && _surfaceMaterial[s] is (TileMaterial.Wood or TileMaterial.Stone or TileMaterial.Cloth))
                {
                    from = Math.Min(from, _surfaceBase[s] + UNDER_ROOF);
                }
            }

            return from != int.MaxValue && !RoofFrom(x, y, from, ref z) && Between(1, 0, ref z) && Between(0, 1, ref z);

            bool Between(int dx, int dy, ref int low)
            {
                int apart = 0;

                for (int side = -1; side <= 1; side += 2)
                {
                    int far = 1;

                    while (far <= ROOF_GAP && !RoofFrom(x + dx * side * far, y + dy * side * far, from, ref low))
                    {
                        far++;
                    }

                    apart += far;
                }

                return apart <= ROOF_GAP + 1;
            }
        }

        /// <summary>Whether tile (x, y) has a roof at z <paramref name="from"/> or higher; <paramref name="low"/> goes down to the lowest.</summary>
        private bool RoofFrom(int x, int y, int from, ref int low)
        {
            int c = Lookup(x, y);
            bool any = false;

            for (int i = 0, n = _surfaceCount[c]; i < n; i++)
            {
                int s = c * MAX_SURFACES + i;

                if (_surfaceRoof[s] && _surfaceBase[s] >= from)
                {
                    low = Math.Min(low, _surfaceBase[s]);
                    any = true;
                }
            }

            return any;
        }

        /// <summary>What blocks tile (x, y) as a whole: light through it (255 = open) and the z it spans.</summary>
        public void Centre(int x, int y, out byte light, out int zMin, out int zMax)
        {
            int c = Lookup(x, y);
            light = _centre[c];
            zMin = _centreMin[c];
            zMax = _centreMax[c];
        }

        /// <summary>The material of the highest surface at most a step above <paramref name="z"/> on tile (x, y).</summary>
        public TileMaterial SurfaceMaterial(int x, int y, int z)
        {
            int c = Lookup(x, y);
            int best = -1;
            int bestTop = int.MinValue;

            for (int i = 0, n = _surfaceCount[c]; i < n; i++)
            {
                int s = c * MAX_SURFACES + i;

                if (!_surfaceRoof[s] && _surfaceTop[s] <= z + 2 && _surfaceTop[s] > bestTop)
                {
                    bestTop = _surfaceTop[s];
                    best = s;
                }
            }

            return best < 0 ? TileMaterial.None : _surfaceMaterial[best];
        }

        /// <summary>True if a floor or roof covers tile (x, y) from 10 to 60 z above <paramref name="z"/>.</summary>
        public bool HasCover(int x, int y, int z)
        {
            int c = Lookup(x, y);

            for (int i = 0, n = _surfaceCount[c]; i < n; i++)
            {
                int s = c * MAX_SURFACES + i;
                int at = _surfaceRoof[s] ? _surfaceBase[s] : _surfaceTop[s];

                if (at >= z + 10 && at <= z + 60)
                {
                    return true;
                }
            }

            return MissingRoof(x, y, out int missing) && missing >= z + 10 && missing <= z + 60;
        }

        /// <summary>
        /// Moves a light that hangs on a wall (a sconce, a wall torch, a fireplace) to the front of
        /// the wall on its own tile, so it lights the room the wall faces rather than the one behind.
        /// Free-standing lights (no wall light on the tile) stay where they are. On a piece with two
        /// faces (a fireplace) a light nearer one of them is on that one; in the middle, on its corner.
        /// A lamp standing on top of a low wall is put over that wall's line, where it is seen to stand:
        /// from the middle of the tile, behind the wall, it would leave the stones under it dark.
        /// <paramref name="onWall"/> is false for a light known not to hang on a wall.
        /// </summary>
        public void LightOrigin(int tileX, int tileY, float z, ref float x, ref float y, bool onWall = true)
        {
            int c = Lookup(tileX, tileY);

            if (!onWall || !_wallLight[c] || z < _edgeMin[c] || z > _edgeMax[c])
            {
                if (_ledge[c] != 0 && z >= _ledgeTop[c] - LEDGE_SLACK && z <= _ledgeTop[c] + LEDGE_FLAME)
                {
                    x = (_ledge[c] & MOUNT_EAST) != 0 ? Math.Max(x, tileX + LEDGE_FRONT) : x;
                    y = (_ledge[c] & MOUNT_SOUTH) != 0 ? Math.Max(y, tileY + LEDGE_FRONT) : y;
                }

                return;
            }

            // Only walls: a torch never hangs on a door, even one swung open onto its tile.
            int mount = _mount[c];
            float side = x - tileX - (y - tileY);

            if (mount == (MOUNT_SOUTH | MOUNT_EAST) && MathF.Abs(side) > MOUNT_SIDE)
            {
                mount = side < 0f ? MOUNT_SOUTH : MOUNT_EAST;
            }

            if ((mount & MOUNT_SOUTH) != 0)
            {
                y = Math.Max(y, tileY + 0.75f);
            }

            if ((mount & MOUNT_EAST) != 0)
            {
                x = Math.Max(x, tileX + 0.75f);
            }
        }

        /// <summary>
        /// Share of light from (x0, y0, z0) reaching (x1, y1, z1), 0..1: each wall crossed at a
        /// height it spans, and each blocked tile passed through, lets through its share. The
        /// light shader does the same walk on the textures <see cref="FillTextures"/> writes.
        /// </summary>
        public float Transmission(float x0, float y0, float z0, float x1, float y1, float z1) => Transmission(x0, y0, z0, x1, y1, z1, null);

        /// <summary>
        /// <see cref="Transmission(float, float, float, float, float, float)"/> to a window as a whole, for its glow: the
        /// height light meets windows at does not count.
        /// </summary>
        public float TransmissionToWindow(float x0, float y0, float z0, float x1, float y1, float z1) => Transmission(x0, y0, z0, x1, y1, z1, null, false);

        /// <summary>One thing a light walk passed that dimmed it (see <see cref="Transmission"/>).</summary>
        public readonly record struct Crossing(int X, int Y, string Part, float Height, int ZMin, int ZMax, byte Light);

        /// <summary><see cref="Transmission"/>, listing in <paramref name="crossings"/> each wall and tile that dimmed the light.</summary>
        public float Transmission(float x0, float y0, float z0, float x1, float y1, float z1, List<Crossing> crossings, bool sills = true)
        {
            // A light keeps to its storey: nothing a storey or more under its floor (by height alone).
            float floor = HouseFloorUnder((int)MathF.Floor(x0 + 0.5f), (int)MathF.Floor(y0 + 0.5f), z0);

            if (floor != float.MinValue && z1 < floor - STOREY_DROP)
            {
                crossings?.Add(new Crossing((int)MathF.Floor(x0 + 0.5f), (int)MathF.Floor(y0 + 0.5f), "storey below the floor", z1, (int)floor, (int)floor, 0));

                return 0f;
            }

            // Shift by half a tile so tile k covers k .. k + 1.
            float ax = x0 + 0.5f, ay = y0 + 0.5f, bx = x1 + 0.5f, by = y1 + 0.5f;
            int cx = (int)MathF.Floor(ax), cy = (int)MathF.Floor(ay);
            int ex = (int)MathF.Floor(bx), ey = (int)MathF.Floor(by);
            float dx = bx - ax, dy = by - ay;
            int stepX = dx > 0f ? 1 : -1;
            int stepY = dy > 0f ? 1 : -1;
            float tDeltaX = dx != 0f ? 1f / MathF.Abs(dx) : float.MaxValue;
            float tDeltaY = dy != 0f ? 1f / MathF.Abs(dy) : float.MaxValue;
            float tMaxX = dx > 0f ? (cx + 1 - ax) / dx : dx < 0f ? (ax - cx) / -dx : float.MaxValue;
            float tMaxY = dy > 0f ? (cy + 1 - ay) / dy : dy < 0f ? (ay - cy) / -dy : float.MaxValue;
            float light = 1f;

            for (int i = 0; i < MAX_STEPS; i++)
            {
                if (cx == ex && cy == ey)
                {
                    break;
                }

                float t;

                if (tMaxX < tMaxY)
                {
                    t = tMaxX;
                    float h = z0 + (z1 - z0) * t;
                    int c = Lookup(stepX > 0 ? cx : cx - 1, cy);

                    if (h >= _eastMin[c] && h <= _eastMax[c] && Below(z1, _eastMax[c]))
                    {
                        byte through = Through(_east[c], _eastGlass[c], _eastSill[c], _eastOpening[c], h, t, sills);
                        light *= through / 255f;

                        if (through != OPEN)
                        {
                            crossings?.Add(new Crossing(stepX > 0 ? cx : cx - 1, cy, _eastOpening[c] != 0 ? $"window (from z {_eastSill[c]}) on the east edge" : "east edge", h, _eastMin[c], _eastMax[c], through));
                        }
                    }

                    cx += stepX;
                    tMaxX += tDeltaX;
                }
                else
                {
                    t = tMaxY;
                    float h = z0 + (z1 - z0) * t;
                    int c = Lookup(cx, stepY > 0 ? cy : cy - 1);

                    if (h >= _southMin[c] && h <= _southMax[c] && Below(z1, _southMax[c]))
                    {
                        byte through = Through(_south[c], _southGlass[c], _southSill[c], _southOpening[c], h, t, sills);
                        light *= through / 255f;

                        if (through != OPEN)
                        {
                            crossings?.Add(new Crossing(cx, stepY > 0 ? cy : cy - 1, _southOpening[c] != 0 ? $"window (from z {_southSill[c]}) on the south edge" : "south edge", h, _southMin[c], _southMax[c], through));
                        }
                    }

                    cy += stepY;
                    tMaxY += tDeltaY;
                }

                {
                    float h = z0 + (z1 - z0) * t;
                    int c = Lookup(cx, cy);

                    if (_centre[c] != OPEN && h >= _centreMin[c] && h <= _centreMax[c] && Below(z1, _centreMax[c]))
                    {
                        float through = 1f - (1f - _centre[c] / 255f) * TreeCover(cx + 0.5f - ax, cy + 0.5f - ay, dx, dy);
                        light *= through;

                        if (through < 0.99f)
                        {
                            crossings?.Add(new Crossing(cx, cy, "tile", h, _centreMin[c], _centreMax[c], (byte)(through * 255f)));
                        }
                    }
                }

                if (light < 0.004f)
                {
                    return 0f;
                }
            }

            return light;
        }

        /// <summary>
        /// How much of a tree's shade falls where a walk ends that goes (dx, dy) from its start past the tree, whose tile's middle is at
        /// (treeX, treeY) from there (Occlusion.fxh TreeCover): round and soft, and starting behind its trunk.
        /// </summary>
        private static float TreeCover(float treeX, float treeY, float dx, float dy)
        {
            float far = MathF.Max(MathF.Sqrt(dx * dx + dy * dy), 0.0001f), along = (treeX * dx + treeY * dy) / far, near = Math.Clamp(along, 0f, far) / far;
            float offX = treeX - dx * near, offY = treeY - dy * near;

            return (1f - Smooth(0.08f, 0.5f, MathF.Sqrt(offX * offX + offY * offY))) * Smooth(0f, 0.7f, far - along);
        }

        private static float Smooth(float from, float to, float value)
        {
            float t = Math.Clamp((value - from) / (to - from), 0f, 1f);

            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Light through an edge crossed at height <paramref name="h"/>, <paramref name="t"/> of the way from the
        /// lamp: a window's glass in its opening, wall under and over it, softly between (Occlusion.fxh Opened).
        /// Without <paramref name="sills"/> all of the window is glass.
        /// </summary>
        private static byte Through(byte wall, byte glass, int sill, byte opening, float h, float t, bool sills)
        {
            if (opening == 0)
            {
                return wall;
            }

            return sills ? ToByte(glass / 255f * Opened(sill, opening, h, LAMP_HEIGHT * (1f - t))) : glass;
        }

        /// <summary>Share of a lamp <paramref name="lamp"/> z tall seen through an opening by a ray crossing at <paramref name="h"/>.</summary>
        internal static float Opened(int sill, byte opening, float h, float lamp)
        {
            int tall = opening % OPENING_TALL, above = opening / OPENING_TALL;
            float w = Math.Max(1f, lamp);

            // Over the storey's opening the walk is nearest to: they repeat every storey.
            float over = h - sill;
            over -= STOREY * Math.Clamp(MathF.Floor((over - tall * 0.5f) / STOREY + 0.5f), 0f, above);

            return Math.Clamp((Math.Min(over + w * 0.5f, tall) - Math.Max(over - w * 0.5f, 0f)) / w, 0f, 1f);
        }

        /// <summary>
        /// The openings of an edge from its pieces: the lowest window's and those straight over it a
        /// storey apart. False when it has none, or when something else stands at a window's height.
        /// </summary>
        private static bool FindOpening(List<EdgePiece> pieces, out int sill, out byte packed, out float glass)
        {
            sill = int.MaxValue;
            packed = 0;
            glass = 1f;
            int head = int.MaxValue;

            foreach (EdgePiece p in pieces)
            {
                if (p.Head != 0)
                {
                    sill = Math.Min(sill, p.Sill);
                    glass = Math.Min(glass, p.Light);
                }
            }

            if (sill == int.MaxValue)
            {
                return false;
            }

            foreach (EdgePiece p in pieces)
            {
                if (p.Head != 0)
                {
                    head = p.Sill - sill < STOREY / 2 ? Math.Min(head, p.Head) : head;

                    continue;
                }

                foreach (EdgePiece window in pieces)
                {
                    if (p.Light > 0f || window.Head != 0 && p.Low < window.Top - 1 && p.Top > window.Low + 1)
                    {
                        return false;
                    }
                }
            }

            int storeys = 0;

            for (bool more = true; more && storeys < MOST_STOREYS - 1;)
            {
                more = false;

                foreach (EdgePiece p in pieces)
                {
                    more |= p.Head != 0 && Math.Abs(p.Sill - sill - STOREY * (storeys + 1)) <= 2;
                }

                storeys += more ? 1 : 0;
            }

            if (head - sill < 2)
            {
                return false;
            }

            packed = (byte)(Math.Min(head - sill, OPENING_TALL - 1) + OPENING_TALL * storeys);

            return true;
        }

        /// <summary>
        /// Writes the tiles from (<paramref name="originX"/>, <paramref name="originY"/>), <paramref name="size"/>
        /// a side, into three RGBA textures for the light shader: <paramref name="lights"/> gets
        /// (east, south, centre, 255), <paramref name="heights"/> (east z min, east z max, south z
        /// min, south z max) and <paramref name="centres"/> (tile z min, tile z max, 0, 0), each z
        /// plus 128. <paramref name="openings"/> gets each edge's window (east sill z plus 128, east opening, south
        /// sill, south opening; an opening is its height plus 32 for each storey repeating it, 0 for
        /// none), <paramref name="lights"/> then its glass. Only tiles inside
        /// [<paramref name="minX"/>, <paramref name="maxX"/>] x [<paramref name="minY"/>, <paramref name="maxY"/>]
        /// are read; the rest are written open. What is at <paramref name="cut"/> or higher is not drawn
        /// and stops nothing: walls end there.
        /// </summary>
        public void FillTextures(int originX, int originY, int size, byte[] lights, byte[] heights, byte[] centres, byte[] openings, int minX, int minY, int maxX, int maxY, int cut = int.MaxValue)
        {
            // An edge or tile cut down to nothing spans no z (its least is over its most).
            byte Most(sbyte z) => (byte)(Math.Min((int)z, cut) + 128);

            if (_away.Length != size * size)
            {
                _away = new byte[size * size];
            }

            for (int j = 0; j < size; j++)
            {
                int y = originY + j;

                for (int i = 0; i < size; i++)
                {
                    int x = originX + i;
                    int o = (j * size + i) * 4;

                    if (x < minX || x > maxX || y < minY || y > maxY)
                    {
                        lights[o] = lights[o + 1] = lights[o + 2] = lights[o + 3] = OPEN;
                        heights[o] = 255;
                        heights[o + 1] = 0;
                        heights[o + 2] = 255;
                        heights[o + 3] = 0;
                        centres[o] = 255;
                        centres[o + 1] = 0;
                        openings[o] = openings[o + 1] = openings[o + 2] = openings[o + 3] = 0;
                        _away[o >> 2] = 255;

                        continue;
                    }

                    int c = Lookup(x, y);
                    lights[o] = _eastOpening[c] != 0 ? _eastGlass[c] : _east[c];
                    lights[o + 1] = _southOpening[c] != 0 ? _southGlass[c] : _south[c];
                    lights[o + 2] = _centre[c];
                    lights[o + 3] = OPEN;
                    heights[o] = (byte)(_eastMin[c] + 128);
                    heights[o + 1] = Most(_eastMax[c]);
                    heights[o + 2] = (byte)(_southMin[c] + 128);
                    heights[o + 3] = Most(_southMax[c]);
                    centres[o] = (byte)(_centreMin[c] + 128);
                    centres[o + 1] = Most(_centreMax[c]);
                    openings[o] = (byte)(_eastSill[c] + 128);
                    openings[o + 1] = _eastOpening[c];
                    openings[o + 2] = (byte)(_southSill[c] + 128);
                    openings[o + 3] = _southOpening[c];

                    // What is cut away altogether stops nothing.
                    if (heights[o] > heights[o + 1])
                    {
                        lights[o] = OPEN;
                    }

                    if (heights[o + 2] > heights[o + 3])
                    {
                        lights[o + 1] = OPEN;
                    }

                    if (centres[o] > centres[o + 1])
                    {
                        lights[o + 2] = OPEN;
                    }

                    _away[o >> 2] = (lights[o] & lights[o + 1] & lights[o + 2]) == OPEN ? (byte)255 : (byte)0;
                }
            }

            // How far off the nearest is that stops any light: the walk through them passes over all in between at once.
            Nearest.Fill(_away, size);

            for (int i = 0; i < _away.Length; i++)
            {
                lights[i * 4 + 3] = _away[i];
            }
        }

        private bool HasFloor(int cell, int count, float z)
        {
            for (int i = 0; i < count; i++)
            {
                if (MathF.Abs(_floors[cell * MAX_FLOORS + i] - z) <= 1f)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The height of the house floor (not land) under world (x, y, z) on tile (x, y), or
        /// float.MinValue for none (WorldAnchor.NO_FLOOR). A light there lights nothing a storey or
        /// more below it (STOREY_DROP).
        /// </summary>
        public float HouseFloorUnder(int x, int y, float z)
        {
            int c = Lookup(x, y);
            float under = float.MinValue;

            for (int i = 0; i < _floorCount[c]; i++)
            {
                float f = _floors[c * MAX_FLOORS + i];

                if (f <= z + TOP_TOLERANCE)
                {
                    under = Math.Max(under, f);
                }
            }

            return under;
        }

        /// <summary>
        /// The ceiling of a light under a floor or roof at <paramref name="cover"/> (float.MaxValue for none) that is not drawn,
        /// with the player under it too: what is seen of its own storey, whose walls it lights to their tops, but not what is
        /// higher outside, like the tops of trees. <paramref name="floor"/> is what it stands on.
        /// </summary>
        public static float HiddenCeiling(float cover, float floor) => cover == float.MaxValue ? cover : MathF.Floor(Math.Max(cover, floor + STOREY)) + ClassicUO.Renderer.WorldAnchor.HIDDEN;

        /// <summary>The height of the lowest house floor over z on tile (x, y), or float.MaxValue for none.</summary>
        public float HouseFloorOver(int x, int y, float z)
        {
            int c = Lookup(x, y);
            float over = float.MaxValue;

            for (int i = 0; i < _floorCount[c]; i++)
            {
                float f = _floors[c * MAX_FLOORS + i];

                if (f > z)
                {
                    over = Math.Min(over, f);
                }
            }

            return over;
        }

        /// <summary>The height of the land on tile (x, y) where it is the ceiling of a cellar z lies in, or float.MaxValue for none.</summary>
        public float LandOver(int x, int y, float z)
        {
            sbyte land = _landCeiling[Lookup(x, y)];

            return land != NO_CEILING && land > z ? land : float.MaxValue;
        }

        /// <summary>The height of the lowest roof piece over z on tile (x, y), or float.MaxValue for none.</summary>
        public float RoofOver(int x, int y, float z)
        {
            int c = Lookup(x, y);
            float over = float.MaxValue;

            for (int s = c * MAX_SURFACES, end = s + _surfaceCount[c]; s < end; s++)
            {
                if (_surfaceRoof[s] && _surfaceBase[s] > z)
                {
                    over = Math.Min(over, _surfaceBase[s]);
                }
            }

            return over;
        }

        private int Lookup(int x, int y)
        {
            int version = _source.Version;

            if (version != _version)
            {
                _version = version;
                Invalidate();
            }

            int cell = ((y & MASK) << 7) | (x & MASK);

            if (_cellX[cell] != x || _cellY[cell] != y || _clock() - _cellTime[cell] > TTL_MS)
            {
                Build(cell, x, y);
            }

            return cell;
        }

        private void Build(int cell, int x, int y)
        {
            _cellX[cell] = x;
            _cellY[cell] = y;
            _cellTime[cell] = _clock();

            float east = 1f, south = 1f, centre = 1f;
            int edgeMin = sbyte.MaxValue, edgeMax = sbyte.MinValue;
            int eastMin = sbyte.MaxValue, eastMax = sbyte.MinValue;
            int southMin = sbyte.MaxValue, southMax = sbyte.MinValue;
            int centreMin = sbyte.MaxValue, centreMax = sbyte.MinValue;
            int surfaces = 0, floors = 0;
            bool wallLight = false;
            byte mount = 0;

            _pieces.Clear();
            _eastPieces.Clear();
            _southPieces.Clear();

            if (x >= 0 && y >= 0)
            {
                _source.Collect(x, y, _pieces);
            }

            int lipTop = LipTop(out int lowestFloor);

            // Only a floor near the land is the ground floor, with a foundation under it. One a
            // storey up (the slate over an archway) has open space under it, which its walls leave open.
            bool groundFloor = lowestFloor != int.MaxValue && !RaisedOffLand(lowestFloor);
            int land = int.MaxValue, lowest = int.MaxValue;

            foreach (TilePiece p in _pieces)
            {
                int top = Math.Clamp(p.Z + p.Height, sbyte.MinValue, sbyte.MaxValue);
                wallLight |= p.WallLight;

                // An open door stands out from the wall: it lets light by (see LinedUp). A
                // foundation's lip under an open floor (LipTop) stops nothing above that floor.
                if (p.Block == LightBlock.Edge && top > lipTop && (!p.IsDoor || LinedUp(x, y, p)))
                {
                    if (!p.IsDoor)
                    {
                        mount |= (byte)((p.Edge == WallEdge.South || p.Edge == WallEdge.Corner ? MOUNT_SOUTH : 0)
                            | (p.Edge == WallEdge.East || p.Edge == WallEdge.Corner ? MOUNT_EAST : 0));
                    }

                    // A corner post stops light only along a wall that goes on from it: where two
                    // walls meet, or at a wall's end. Standing alone (a column) it lets light by.
                    bool post = (p.Edge == WallEdge.Corner || p.IsPost) && !p.IsDoor;
                    bool eastStops = p.Edge is WallEdge.East or WallEdge.Corner && (!post || OnLine(x, y, p, false));
                    bool southStops = p.Edge is WallEdge.South or WallEdge.Corner && (!post || OnLine(x, y, p, true));

                    // A wall standing on the house's ground floor has the foundation under it: light
                    // from inside does not slip under its foot to what lies lower outside (steps, grass).
                    int foot = (eastStops || southStops) && groundFloor && p.Z <= lowestFloor + 1 && top > lowestFloor ? sbyte.MinValue : p.Z;

                    var piece = new EdgePiece(p.Z, top, p.Head == 0 ? 0 : p.Z + p.Sill, p.Head == 0 ? 0 : p.Z + p.Head, p.Light);

                    // Each edge by its own walls: a fence on one is no taller for a wall on the other.
                    if (eastStops)
                    {
                        east = Math.Min(east, p.Light);
                        eastMin = Math.Min(eastMin, foot);
                        eastMax = Math.Max(eastMax, top);
                        _eastPieces.Add(piece);
                    }

                    if (southStops)
                    {
                        south = Math.Min(south, p.Light);
                        southMin = Math.Min(southMin, foot);
                        southMax = Math.Max(southMax, top);
                        _southPieces.Add(piece);
                    }

                    // These also hold a post's lamp on it (LightOrigin).
                    edgeMin = Math.Min(edgeMin, foot);
                    edgeMax = Math.Max(edgeMax, top);
                }
                else if (p.Block == LightBlock.Centre)
                {
                    centre = Math.Min(centre, p.Light);
                    centreMin = Math.Min(centreMin, p.Z);
                    centreMax = Math.Max(centreMax, top);
                }

                if (p.LandLow != 0)
                {
                    land = p.LandLow - TilePiece.LAND_LOW;
                }
                else if (!p.IsLand)
                {
                    lowest = Math.Min(lowest, p.Z);
                }

                // A roof always counts, over however many blocks are stacked under it: without it the sky would be open there.
                if (p.IsRoof || p.IsSurface && surfaces < MAX_SURFACES)
                {
                    int s = cell * MAX_SURFACES + (surfaces < MAX_SURFACES ? surfaces++ : MAX_SURFACES - 1);
                    _surfaceBase[s] = p.Z;
                    _surfaceTop[s] = (sbyte)top;
                    _surfaceMaterial[s] = p.Material;
                    _surfaceRoof[s] = p.IsRoof;
                }

                if (p.IsFloor && !p.IsLand && floors < MAX_FLOORS && !HasFloor(cell, floors, p.Z))
                {
                    _floors[cell * MAX_FLOORS + floors++] = p.Z;
                }
            }

            _floorCount[cell] = (byte)floors;
            _landCeiling[cell] = land != int.MaxValue && lowest <= land - CELLAR ? (sbyte)land : NO_CEILING;

            _east[cell] = ToByte(east);
            _south[cell] = ToByte(south);
            _centre[cell] = ToByte(centre);
            SetOpening(cell, _eastPieces, _eastSill, _eastOpening, _eastGlass);
            SetOpening(cell, _southPieces, _southSill, _southOpening, _southGlass);
            _eastMin[cell] = (sbyte)eastMin;
            _eastMax[cell] = (sbyte)eastMax;
            _southMin[cell] = (sbyte)southMin;
            _southMax[cell] = (sbyte)southMax;
            _edgeMin[cell] = (sbyte)edgeMin;
            _edgeMax[cell] = (sbyte)edgeMax;
            _centreMin[cell] = (sbyte)centreMin;
            _centreMax[cell] = (sbyte)centreMax;
            _surfaceCount[cell] = (byte)surfaces;
            _wallLight[cell] = wallLight;
            _mount[cell] = mount;
            _ledge[cell] = Ledge(out _ledgeTop[cell]);
        }

        /// <summary>
        /// The front edges (MOUNT_SOUTH, MOUNT_EAST) of the highest walls of the tile being built (in _pieces)
        /// when a lamp stands on them, and their <paramref name="top"/>; 0 for none, or when a floor lies there.
        /// </summary>
        private byte Ledge(out sbyte top)
        {
            int high = int.MinValue;
            byte edges = 0;
            top = 0;

            foreach (TilePiece p in _pieces)
            {
                if (p.Ledge != WallEdge.None)
                {
                    high = Math.Max(high, p.Z + p.LedgeHeight);
                }
            }

            if (high == int.MinValue)
            {
                return 0;
            }

            bool lamp = false;

            foreach (TilePiece p in _pieces)
            {
                // Such blocks count as floors too, being low and to stand on.
                if (p.IsFloor && p.Ledge == WallEdge.None && p.Z >= high - LEDGE_SLACK)
                {
                    return 0;
                }

                lamp |= p.IsLamp && !p.WallLight && Math.Abs(p.Z - high) <= LEDGE_SLACK;

                if (p.Ledge != WallEdge.None && p.Z + p.LedgeHeight == high)
                {
                    edges |= (byte)((p.Ledge != WallEdge.East ? MOUNT_SOUTH : 0) | (p.Ledge != WallEdge.South ? MOUNT_EAST : 0));
                }
            }

            if (!lamp)
            {
                return 0;
            }

            top = (sbyte)Math.Clamp(high, sbyte.MinValue, sbyte.MaxValue);

            return edges;
        }

        /// <summary>
        /// Whether a wall stands on the line of either front edge of tile (x, y) beside it, somewhere from z
        /// up to <paramref name="top"/>: a post there is part of it, without one it stands free.
        /// </summary>
        public bool WallBeside(int x, int y, int z, int top)
        {
            bool Stands(int c, byte[] light, sbyte[] low, sbyte[] high) => light[c] != OPEN && low[c] < top && high[c] > z;

            return Stands(Lookup(x - 1, y), _south, _southMin, _southMax) || Stands(Lookup(x + 1, y), _south, _southMin, _southMax)
                || Stands(Lookup(x, y - 1), _east, _eastMin, _eastMax) || Stands(Lookup(x, y + 1), _east, _eastMin, _eastMax);
        }

        private static void SetOpening(int cell, List<EdgePiece> pieces, sbyte[] sills, byte[] openings, byte[] glasses)
        {
            bool any = FindOpening(pieces, out int sill, out byte packed, out float glass);
            sills[cell] = any ? (sbyte)Math.Clamp(sill, sbyte.MinValue, sbyte.MaxValue) : (sbyte)0;
            openings[cell] = packed;
            glasses[cell] = any ? ToByte(glass) : OPEN;
        }

        /// <summary>
        /// The top of a foundation's lip on the tile being built (in _pieces), or sbyte.MinValue for
        /// none: the tile's lowest floor (not land or roof) when no wall stands up from it, an open
        /// side such as a patio's. The pieces wholly under it face the floor's edge and stop no light
        /// reaching what is on it; left in, they would join a wall high above (the floor over the
        /// patio) into one solid edge across the open side. Only the lowest floor: a wall under a
        /// higher floor stands on a lower one. <paramref name="lowest"/> is that floor, over the blocks of
        /// the foundation under it, int.MaxValue for none.
        /// </summary>
        private int LipTop(out int lowest)
        {
            lowest = int.MaxValue;

            foreach (TilePiece floor in _pieces)
            {
                if (floor.IsFloor && !floor.IsLand)
                {
                    lowest = Math.Min(lowest, floor.Z);
                }
            }

            if (lowest == int.MaxValue)
            {
                return sbyte.MinValue;
            }

            // Foundation blocks are flagged as surfaces too: the floor is what lies on top of them.
            for (bool higher = true; higher;)
            {
                higher = false;

                foreach (TilePiece floor in _pieces)
                {
                    if (floor.IsFloor && !floor.IsLand && floor.Z > lowest && floor.Z <= lowest + FOUNDATION_STEP)
                    {
                        lowest = floor.Z;
                        higher = true;
                    }
                }
            }

            foreach (TilePiece p in _pieces)
            {
                if (p.Block == LightBlock.Edge && p.Z <= lowest && p.Z + p.Height > lowest)
                {
                    return sbyte.MinValue;
                }
            }

            return lowest;
        }

        /// <summary>Whether <paramref name="floor"/> lies a storey or more over the tile's land (in _pieces).</summary>
        private bool RaisedOffLand(int floor)
        {
            foreach (TilePiece p in _pieces)
            {
                if (p.IsLand && floor - p.Z >= STOREY_DROP)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether what the light reaches for (at z) is lower than a wall's or tree's top: only then
        /// can it shade it. A floor resting on the walls, or a tall thing's part above them, gets
        /// the light over the top.
        /// </summary>
        private static bool Below(float z, int top) => z < top - TOP_TOLERANCE;

        /// <summary>Whether something on an edge of tile (x, y), like a shut door, is in line with a wall or another door beside it.</summary>
        public bool IsInLine(int x, int y, sbyte z, byte height, WallEdge edge) =>
            LinedUp(x, y, new TilePiece { Z = z, Height = height, Edge = edge });

        private bool LinedUp(int x, int y, in TilePiece door) => WallLines.LinedUp(_source, _neighbours, x, y, door);

        private bool OnLine(int x, int y, in TilePiece piece, bool south) => WallLines.OnLine(_source, _neighbours, x, y, piece, south);

        private static byte ToByte(float light) => (byte)Math.Clamp((int)MathF.Round(light * 255f), 0, 255);
    }
}
