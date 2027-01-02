// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using ClassicUO.Renderer.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Which lamps have a map of where their light gets to (<see cref="LampMapPage"/>), so that not every pixel has to look for walls on
    /// its way to them each frame. A lamp gets one when it has stayed where it is for a while, one lamp a frame, and a new one
    /// when anything near it changes: a door, an item, a floor or roof cut away. Until then, and for lights that move, pixels look for themselves.
    /// </summary>
    internal sealed class LampMaps
    {
        /// <summary>How long a light has to stay where it is, and things around a lamp as they are, in seconds.</summary>
        public const float STILL = 0.5f, SETTLED = 0.1f;

        // Cells a tile, for most lamps and for those that reach too far.
        private const int FINE = 4, COARSE = 2;

        // How much farther than half of a square a lamp may reach and still have fine cells, in tiles: hardly anything is lit there.
        private const float DIM_RIM = 1f;

        // Pixels a tile along the ground (WorldShading.fxh ToFrame).
        private const float TILE_SIDE = 31.1127f;

        // Walls this many tiles outside a square still tell in it: Occlusion.fxh looks along them for their ends.
        private const int MARGIN = 5;

        // How far under the floor a lamp stands on its lowest channel starts, in z.
        private const int UNDER_FLOOR = 2;

        private struct Lamp
        {
            public Vector3 At;
            public float Width, Sway;
            public int Cells;
            public ulong Around;
            public float Still;
            public long Seen;
            public int Base;
            public bool Made;
        }

        private readonly Lamp[] _lamps = new Lamp[LampMapPage.SQUARES];
        private byte[] _lights, _heights, _centres, _openings;
        private int _originX, _originY, _size;
        private ulong _rules;
        private long _frame = 1;
        private float _seconds;
        private int _next;

        /// <summary>How far from a lamp, in tiles, walls have to be known for its map.</summary>
        public static int Reach(float radiusPixels) => LampMapPage.CELLS / 2 / CellsFor(radiusPixels) + MARGIN;

        private static int CellsFor(float radiusPixels) => radiusPixels / TILE_SIDE <= LampMapPage.CELLS / 2 / FINE + DIM_RIM ? FINE : COARSE;

        /// <summary>Starts a frame with the wall grid its lights are stopped by (TileGrid.FillTextures).</summary>
        /// <param name="rules">Anything else the way light goes depends on.</param>
        public void Begin(byte[] lights, byte[] heights, byte[] centres, byte[] openings, int originX, int originY, int size, (float, float) rules, float seconds)
        {
            (_lights, _heights, _centres, _openings) = (lights, heights, centres, openings);
            (_originX, _originY, _size) = (originX, originY, size);
            _rules = ((ulong)BitConverter.SingleToUInt32Bits(rules.Item1) << 32) | BitConverter.SingleToUInt32Bits(rules.Item2);
            _seconds = seconds;
            _next = -1;
            _frame++;
        }

        /// <summary>A light of this frame: its map (<see cref="LightInstance.Map"/>), all 0 when it has none.</summary>
        /// <param name="at">Where it is, without its flame's sway; <paramref name="sway"/>: how far that goes, in tiles.</param>
        public Vector4 Find(Vector3 at, float width, float sway, float radiusPixels, Vector2 gridCentre)
        {
            int cells = CellsFor(radiusPixels);
            Point corner = Corner(at, cells);
            int across = LampMapPage.CELLS / cells + MARGIN * 2;
            int left = corner.X - MARGIN - _originX, top = corner.Y - MARGIN - _originY;

            if (left < 0 || top < 0 || left + across > _size || top + across > _size)
            {
                return default;
            }

            int i = PlaceOf(at, width, sway, cells);

            if (i < 0)
            {
                return default;
            }

            ref Lamp lamp = ref _lamps[i];
            ulong around = Around(left, top, across);

            // Two lights in one place share the map.
            if (lamp.Seen != _frame)
            {
                lamp.Seen = _frame;
                lamp.Still += _seconds;
            }

            if (around != lamp.Around)
            {
                lamp.Around = around;
                lamp.Made = false;
                lamp.Still = Math.Min(lamp.Still, STILL - SETTLED);
            }

            if (!lamp.Made)
            {
                _next = _next < 0 && lamp.Still >= STILL ? i : _next;

                return default;
            }

            return new Vector4((gridCentre.X - corner.X + 0.5f) * cells, (gridCentre.Y - corner.Y + 0.5f) * cells, cells, i * 256 + lamp.Base + 128);
        }

        /// <summary>The lamp to make the map of this frame, if any. It counts as made from then on.</summary>
        /// <param name="floorUnder">The z of the floor under a tile's x, y and z.</param>
        public bool TryMake(Vector2 gridCentre, Func<int, int, int, int> floorUnder, out LampMapPage.Square square)
        {
            square = default;

            if (_next < 0)
            {
                return false;
            }

            ref Lamp lamp = ref _lamps[_next];
            Point corner = Corner(lamp.At, lamp.Cells);
            int floor = floorUnder((int)MathF.Round(lamp.At.X), (int)MathF.Round(lamp.At.Y), (int)MathF.Floor(lamp.At.Z));
            lamp.Base = Math.Clamp(floor - UNDER_FLOOR, -128, 127);
            lamp.Made = true;

            square = new LampMapPage.Square
            (
                _next,
                new Vector4(lamp.At.X - gridCentre.X, lamp.At.Y - gridCentre.Y, lamp.At.Z, lamp.Width),
                new Vector4(corner.X - 0.5f - gridCentre.X, corner.Y - 0.5f - gridCentre.Y, 1f / lamp.Cells, lamp.Base),
                lamp.Sway
            );

            _next = -1;

            return true;
        }

        // The first tile of a lamp's square.
        private static Point Corner(Vector3 at, int cells)
        {
            int half = LampMapPage.CELLS / 2 / cells;

            return new Point((int)MathF.Round(at.X) - half, (int)MathF.Round(at.Y) - half);
        }

        // Its place in the list. A new one takes that of the lamp not seen for longest, or rather of a light that never had a map:
        // those that move are new each frame, and leave the others theirs.
        private int PlaceOf(Vector3 at, float width, float sway, int cells)
        {
            int free = -1;

            for (int i = 0; i < _lamps.Length; i++)
            {
                ref Lamp l = ref _lamps[i];

                if (l.Seen != 0 && l.At == at && l.Width == width && l.Sway == sway && l.Cells == cells)
                {
                    // Gone for a while, it has to be looked at again only if something changed there.
                    return i;
                }

                if (l.Seen < _frame - 1 && (free < 0 || (l.Made, l.Seen).CompareTo((_lamps[free].Made, _lamps[free].Seen)) < 0))
                {
                    free = i;
                }
            }

            if (free >= 0)
            {
                _lamps[free] = new Lamp { At = at, Width = width, Sway = sway, Cells = cells };
            }

            return free;
        }

        // What all walls and things in a part of the grid come to. How far off the nearest is (the lights' fourth byte) says
        // nothing new, and changes with what lies outside.
        private ulong Around(int left, int top, int across)
        {
            const ulong TIMES = 0x9E3779B97F4A7C15;
            ReadOnlySpan<uint> lights = MemoryMarshal.Cast<byte, uint>(_lights), heights = MemoryMarshal.Cast<byte, uint>(_heights);
            ReadOnlySpan<uint> centres = MemoryMarshal.Cast<byte, uint>(_centres), openings = MemoryMarshal.Cast<byte, uint>(_openings);
            ulong sum = _rules;

            for (int y = top; y < top + across; y++)
            {
                int row = y * _size + left;
                ReadOnlySpan<uint> l = lights.Slice(row, across), h = heights.Slice(row, across), c = centres.Slice(row, across), o = openings.Slice(row, across);

                for (int x = 0; x < l.Length; x++)
                {
                    uint open = l[x] & 0xFFFFFF;

                    // Nothing here stops any light: its heights mean nothing.
                    if (open == 0xFFFFFF)
                    {
                        sum += TIMES;

                        continue;
                    }

                    sum = (sum ^ (((ulong)h[x] << 32) | open)) * TIMES;
                    sum = (sum ^ (sum >> 29) ^ (((ulong)o[x] << 32) | c[x])) * TIMES;
                }

                sum ^= sum >> 32;
            }

            return sum;
        }
    }
}
