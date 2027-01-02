// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// Snow rounds off the peaks of mountains: how far each corner of a block of land sinks or rises under it, and the way the
    /// land then faces. Only how it is drawn. Rock near other land, or with anything on it, stays as it is, and so does all
    /// land that is flat.
    /// </summary>
    internal sealed class SnowRounding
    {
        private const int BLOCK = 8;

        /// <summary>The corners of a block along one side.</summary>
        public const int CORNERS = BLOCK + 1;

        // Corners whose heights are worked out: one more all round, for the way the land faces.
        private const int WIDE = CORNERS + 2;

        // How many tiles around a corner count, for its height and for what else is near.
        private const int REACH = 5;

        // And one more, to tell which tiles are flat.
        private const int MARGIN = REACH + 3, TILES = WIDE + MARGIN * 2;

        // How far (tiles) from what stays a corner starts to give, and where it does so fully: the foot of a mountain is bare, and keeps its shape.
        private const float FROM = 2f, FULL = 4.4f;

        // Of a pack: steps to a z, and what the parts are counted from.
        private const float STEPS = 2f, MIDDLE = 128f, MOST = 127f;

        private readonly ushort[] _graphics = new ushort[TILES * TILES];
        private readonly sbyte[] _heights = new sbyte[TILES * TILES];
        private readonly bool[] _gives = new bool[TILES * TILES];
        private readonly float[] _rounded = new float[WIDE * WIDE];
        private readonly List<RoadMap.Piece> _pieces = new List<RoadMap.Piece>();

        /// <summary>How much of it shows now, 0..1.</summary>
        public static float Amount { get; set; }

        /// <summary>How much shows where the snow lies this deep (0..1).</summary>
        public static float AmountFor(float depth)
        {
            float t = Math.Clamp(depth * 1.6f, 0f, 1f);

            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// For each corner of a block, by rows: <see cref="Pack"/>, 0 where nothing changes. False when nothing does anywhere.
        /// </summary>
        /// <param name="stretches">Whether land of a graphic can be drawn sloped.</param>
        public bool Fill(int blockX, int blockY, MountainSnow.LandAt land, RoadMap.StaticsOf statics, MaterialLibrary library, Func<ushort, bool> stretches, float[] into)
        {
            Array.Clear(into, 0, CORNERS * CORNERS);
            float smooth = library.Rules.MountainSmooth;

            if (smooth <= 0f || !HasRock(blockX * BLOCK, blockY * BLOCK, land, library))
            {
                return false;
            }

            int left = blockX * BLOCK - 1 - MARGIN, top = blockY * BLOCK - 1 - MARGIN;
            Read(left, top, land, statics, library, stretches);

            for (int y = 0; y < WIDE; y++)
            {
                for (int x = 0; x < WIDE; x++)
                {
                    _rounded[y * WIDE + x] = Rounded(x + MARGIN, y + MARGIN, smooth);
                }
            }

            bool any = false;

            for (int y = 0; y < CORNERS; y++)
            {
                for (int x = 0; x < CORNERS; x++)
                {
                    int at = (y + 1) * WIDE + x + 1;

                    if (Moves(at) || Moves(at - 1) || Moves(at + 1) || Moves(at - WIDE) || Moves(at + WIDE))
                    {
                        into[y * CORNERS + x] = Pack(_rounded[at] - HeightOf(at), (_rounded[at + 1] - _rounded[at - 1]) * 0.5f, (_rounded[at + WIDE] - _rounded[at - WIDE]) * 0.5f);
                        any = true;
                    }
                }
            }

            return any;
        }

        /// <summary>
        /// By how much a corner rises (z), and how much the land then does for a tile east and one south, in one number for the
        /// vertex shader (IsometricWorld.fx). Always under 0.
        /// </summary>
        public static float Pack(float rises, float east, float south) => -((Part(rises * STEPS) * 256f + Part(east * STEPS)) * 256f + Part(south * STEPS));

        /// <summary>By how much a corner with this <see cref="Pack"/> rises, in z.</summary>
        public static float Rises(float pack) => pack < 0f ? (MathF.Floor(-pack / 65536f) - MIDDLE) / STEPS : 0f;

        private static float Part(float steps) => MathF.Round(Math.Clamp(steps, -MOST, MOST)) + MIDDLE;

        private static bool HasRock(int x, int y, MountainSnow.LandAt land, MaterialLibrary library)
        {
            for (int j = -1; j < CORNERS; j++)
            {
                for (int i = -1; i < CORNERS; i++)
                {
                    if (land(x + i, y + j, out ushort graphic, out _) && library.KindOfLand(graphic) == LandKind.Mountain)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void Read(int left, int top, MountainSnow.LandAt land, RoadMap.StaticsOf statics, MaterialLibrary library, Func<ushort, bool> stretches)
        {
            for (int y = 0; y < TILES; y++)
            {
                for (int x = 0; x < TILES; x++)
                {
                    int at = y * TILES + x;
                    _gives[at] = land(left + x, top + y, out _graphics[at], out _heights[at])
                        && library.KindOfLand(_graphics[at]) == LandKind.Mountain && stretches(_graphics[at]);
                }
            }

            for (int y = 1; y < TILES - 2; y++)
            {
                for (int x = 1; x < TILES - 2; x++)
                {
                    int at = y * TILES + x;
                    _gives[at] &= !IsFlat(at);
                }
            }

            for (int blockY = top >> 3; blockY * BLOCK < top + TILES; blockY++)
            {
                for (int blockX = left >> 3; blockX * BLOCK < left + TILES; blockX++)
                {
                    _pieces.Clear();
                    statics(blockX, blockY, _pieces);

                    foreach (RoadMap.Piece piece in _pieces)
                    {
                        int x = blockX * BLOCK + piece.X - left, y = blockY * BLOCK + piece.Y - top;

                        if ((uint)x < TILES && (uint)y < TILES)
                        {
                            _gives[y * TILES + x] = false;
                        }
                    }
                }
            }
        }

        // As Land.ApplyStretch has it: with all around it level, it is drawn as it is and not sloped.
        private bool IsFlat(int at)
        {
            int z = _heights[at];

            return _heights[at - TILES] == z && _heights[at - TILES + 1] == z
                && _heights[at - 1] == z && _heights[at + 1] == z && _heights[at + 2] == z
                && _heights[at + TILES - 1] == z && _heights[at + TILES] == z && _heights[at + TILES + 1] == z && _heights[at + TILES + 2] == z
                && _heights[at + TILES * 2] == z && _heights[at + TILES * 2 + 1] == z;
        }

        private float Rounded(int x, int y, float smooth)
        {
            float near = FULL * FULL;

            // A corner is the first of its tile, so half a tile from the middle of it.
            for (int dy = -REACH; dy < REACH; dy++)
            {
                for (int dx = -REACH; dx < REACH; dx++)
                {
                    if (!_gives[(y + dy) * TILES + x + dx])
                    {
                        near = Math.Min(near, (dx + 0.5f) * (dx + 0.5f) + (dy + 0.5f) * (dy + 0.5f));
                    }
                }
            }

            float own = _heights[y * TILES + x], gives = Math.Clamp((MathF.Sqrt(near) - FROM) / (FULL - FROM), 0f, 1f);

            if (gives <= 0f)
            {
                return own;
            }

            float sum = 0f, counted = 0f;

            for (int dy = -REACH; dy <= REACH; dy++)
            {
                for (int dx = -REACH; dx <= REACH; dx++)
                {
                    float counts = MathF.Exp(-(dx * dx + dy * dy) / (2f * smooth * smooth));
                    sum += _heights[(y + dy) * TILES + x + dx] * counts;
                    counted += counts;
                }
            }

            return own + (sum / counted - own) * gives * gives * (3f - 2f * gives);
        }

        private float HeightOf(int corner) => _heights[(corner / WIDE + MARGIN) * TILES + corner % WIDE + MARGIN];

        private bool Moves(int corner) => MathF.Abs(_rounded[corner] - HeightOf(corner)) > 0.01f;
    }
}
