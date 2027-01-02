// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Materials
{
    internal enum LandKind : byte
    {
        Other,
        Mountain,

        /// <summary>Half rock, half something else: where a mountain ends.</summary>
        MountainEdge,

        /// <summary>The mouth of a cave or dungeon: a black hole, or rock round one.</summary>
        Opening
    }

    /// <summary>
    /// How snow lies on the land: on mountains by how high up they are (<see cref="RockMap"/>), with little at their foot, where people
    /// mine and have to tell one piece of rock from the next. None lies on the mouths of caves, and none on the faces of banks
    /// and dunes, or the edges of the land are lost under it.
    /// </summary>
    internal static class MountainSnow
    {
        // One z is 4 pixels up, one tile 31.1 along the ground (WorldShading.fxh).
        private const double Z_TILES = 4 / 31.1;

        /// <summary>A tile of the map; false past its edge.</summary>
        public delegate bool LandAt(int x, int y, out ushort graphic, out sbyte z);

        public static SnowHold At(int x, int y, LandAt land, MaterialLibrary library)
        {
            if (!land(x, y, out ushort graphic, out sbyte z))
            {
                return SnowHold.Deep;
            }

            LandKind kind = library.KindOfLand(graphic);

            if (kind == LandKind.Other)
            {
                return OnHill(x, y, z, graphic, land, library);
            }

            return kind == LandKind.Opening ? SnowHold.None : SnowHold.Little;
        }

        private static SnowHold OnHill(int x, int y, sbyte z, ushort graphic, LandAt land, MaterialLibrary library)
        {
            // The shader takes these materials for a face (WorldLight.fx IsHillFace).
            return library.Rules.IsFace(graphic)
                && library.Land(graphic) is (TileMaterial.Dirt or TileMaterial.Mud or TileMaterial.Grass or TileMaterial.Sand)
                && Steepness(x, y, z, land) >= library.Rules.HillSteep
                    ? SnowHold.Face
                    : SnowHold.Deep;
        }

        /// <summary>How steep a tile is at its steepest corner, in degrees.</summary>
        internal static double Steepness(int x, int y, sbyte top, LandAt land)
        {
            if (!land(x + 1, y, out _, out sbyte right) || !land(x, y + 1, out _, out sbyte left) || !land(x + 1, y + 1, out _, out sbyte bottom))
            {
                return 0;
            }

            int east = Math.Max(Math.Abs(right - top), Math.Abs(bottom - left));
            int south = Math.Max(Math.Abs(left - top), Math.Abs(bottom - right));

            return Math.Atan(Math.Sqrt(east * east + south * south) * Z_TILES) * 180 / Math.PI;
        }
    }
}
