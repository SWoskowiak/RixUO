// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How the land around the player truly lies, tile by tile, for the snow on it (WorldLight.fx BareLand). The normals of
    /// the land drawn run together from tile to tile, for the light, and do not tell where a bank begins.
    /// It begins where <see cref="RoadMap"/> does and is as large.
    /// </summary>
    internal sealed class LandMap
    {
        private const int SIZE = RoadMap.SIZE;

        // A tile needs to know those beside it, and they whether a bank is beside them.
        private const int AROUND = 2;
        private const int WIDE = SIZE + AROUND * 2;

        // Next to a bank any ground this steep (degrees) is part of it, whatever is drawn on it.
        private const double STEEP = 58;

        // How much a tile's own slope counts against that of each of the eight around it.
        private const float OWN = 3f;

        // Drawn under water that is a static, and nowhere else.
        private const ushort FIRST_SEABED = 0x004C, LAST_SEABED = 0x006F;

        private enum Lies : byte
        {
            /// <summary>Water, mountains and caves: snow lies there by other rules, or not at all.</summary>
            Other,
            Ground,
            SteepGround,
            Bank
        }

        // What each tile is, how much less snow its slope holds (0..1), and its z from -128; and those there were before.
        private Lies[] _lies = new Lies[WIDE * WIDE], _liesBefore = new Lies[WIDE * WIDE];
        private float[] _slopes = new float[WIDE * WIDE], _slopesBefore = new float[WIDE * WIDE];
        private byte[] _heights = new byte[WIDE * WIDE], _heightsBefore = new byte[WIDE * WIDE];

        // What they were read from, and where they began.
        private MountainSnow.LandAt _land;
        private MaterialRules _rules;
        private Point _corner;

        /// <summary>
        /// For each tile, red: 255 for a bank, on which no snow lies; green: how much less of it the slope there holds, run
        /// together with the ground around but not with banks; blue: the z of its corner, from -128; alpha: 255 where snow
        /// lies by this map.
        /// </summary>
        public Color[] Tiles { get; } = new Color[SIZE * SIZE];

        /// <summary>Makes the map that begins at <paramref name="corner"/>. Of the same land it reads only the tiles it did not have.</summary>
        public void Fill(Point corner, MountainSnow.LandAt land, MaterialLibrary library)
        {
            Read(corner, land, library);

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int at = (y + AROUND) * WIDE + x + AROUND;
                    Tiles[y * SIZE + x] = new Color(IsBank(at) ? (byte)255 : (byte)0, SlopeAround(at), _heights[at], _lies[at] != Lies.Other ? (byte)255 : (byte)0);
                }
            }
        }

        private void Read(Point corner, MountainSnow.LandAt land, MaterialLibrary library)
        {
            bool same = _land == land && _rules == library.Rules;
            int movedX = corner.X - _corner.X, movedY = corner.Y - _corner.Y;
            (_land, _rules, _corner) = (land, library.Rules, corner);
            (_lies, _liesBefore) = (_liesBefore, _lies);
            (_slopes, _slopesBefore) = (_slopesBefore, _slopes);
            (_heights, _heightsBefore) = (_heightsBefore, _heights);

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
                        _lies[at] = _liesBefore[before];
                        _slopes[at] = _slopesBefore[before];
                        _heights[at] = _heightsBefore[before];

                        continue;
                    }

                    ReadTile(at, corner.X + x - AROUND, corner.Y + y - AROUND, land, library);
                }
            }
        }

        private void ReadTile(int at, int x, int y, MountainSnow.LandAt land, MaterialLibrary library)
        {
            if (!land(x, y, out ushort graphic, out sbyte z))
            {
                (_lies[at], _slopes[at], _heights[at]) = (Lies.Other, 0f, 0);

                return;
            }

            SnowHold hold = MountainSnow.At(x, y, land, library);
            TileMaterial material = library.Land(graphic);

            // Where a mountain ends its tiles are half ground, which lies as that beside them does.
            LandKind kind = library.KindOfLand(graphic);
            bool ground = (hold == SnowHold.Deep && kind == LandKind.Other || kind == LandKind.MountainEdge)
                && graphic is (< FIRST_SEABED or > LAST_SEABED)
                && material is not (TileMaterial.None or TileMaterial.Water or TileMaterial.Lava);
            double steep = MountainSnow.Steepness(x, y, z, land);

            _lies[at] = hold == SnowHold.Face ? Lies.Bank : !ground ? Lies.Other : steep >= STEEP ? Lies.SteepGround : Lies.Ground;
            _heights[at] = (byte)(z + 128);

            // As WorldLight.fx SlopeHolds.
            _slopes[at] = 1f - Math.Clamp(((float)Math.Cos(steep * Math.PI / 180) - 0.55f) * 3f, 0f, 1f);
        }

        private bool IsBank(int at) =>
            _lies[at] == Lies.Bank || _lies[at] == Lies.SteepGround
            && (_lies[at - 1] == Lies.Bank || _lies[at + 1] == Lies.Bank || _lies[at - WIDE] == Lies.Bank || _lies[at + WIDE] == Lies.Bank);

        // Flat ground at the edge of a bank is as flat as any.
        private byte SlopeAround(int at)
        {
            float sum = 0f, count = 0f;

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int there = at + dy * WIDE + dx;

                    if (_lies[there] != Lies.Other && !IsBank(there))
                    {
                        float counts = there == at ? OWN : 1f;
                        sum += _slopes[there] * counts;
                        count += counts;
                    }
                }
            }

            return count > 0f ? (byte)MathF.Round(sum / count * 255f) : (byte)0;
        }
    }
}
