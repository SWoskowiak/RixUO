// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Tells the art atlas how each graphic is shaped (<see cref="SpriteRelief"/>): things listed in
    /// shape-lighting.json by their shape, other things standing on their own as round, and walls,
    /// floors and roofs as surfaces.
    /// </summary>
    internal static class ArtRelief
    {
        private const TileFlag SURFACES = TileFlag.Wall | TileFlag.Door | TileFlag.Window | TileFlag.Roof | TileFlag.Surface | TileFlag.Background | TileFlag.Wet;

        // Which way the plane a sprite stands in faces (IsometricWorld.fx WorldNormal): upright things
        // toward the viewer and up.
        private const float UPRIGHT = 0.70710678f;

        // A face turned this far from its plane or further is as steep as is held.
        private const float LEAST_FACING = 0.15f;

        public static bool Of(uint graphic, ReadOnlySpan<uint> pixels, int width, int height, Span<Vector2> slopes, out ReliefKind kind)
        {
            StaticTiles[] tiles = Client.Game?.UO?.FileManager?.TileData?.StaticData;
            kind = ReliefKind.Surface;

            if (tiles == null || graphic >= tiles.Length)
            {
                return false;
            }

            ref StaticTiles data = ref tiles[graphic];

            if (ShapeLighting.Instance.NormalsOf((ushort)graphic, pixels, width, height, data.Height, out ShapeNormals.Result normals, out _))
            {
                FromNormals(normals.Pixels, width * height, slopes);

                return true;
            }

            StairShape stairs = StairShape.Of((ushort)graphic);

            if (stairs.Height > 0)
            {
                FromNormals(stairs.Normals(pixels, width, height), width * height, slopes);

                return true;
            }

            if ((data.Flags & SURFACES) == 0)
            {
                kind = ReliefKind.Round;
            }

            return false;
        }

        /// <summary>The slopes that turn the plane a sprite stands in to each of <paramref name="normals"/> (packed as ShapeNormals does).</summary>
        internal static void FromNormals(uint[] normals, int count, Span<Vector2> slopes)
        {
            for (int i = 0; i < count; i++)
            {
                uint p = normals[i];
                slopes[i] = Vector2.Zero;

                if (p >> 24 == 0)
                {
                    continue;
                }

                float x = (p & 0xFF) / 127.5f - 1f, y = ((p >> 8) & 0xFF) / 127.5f - 1f, z = ((p >> 16) & 0xFF) / 127.5f - 1f;

                float k = UPRIGHT / Math.Max(y, LEAST_FACING);
                slopes[i] = new Vector2(x * k, z * k - UPRIGHT);
            }
        }
    }
}
