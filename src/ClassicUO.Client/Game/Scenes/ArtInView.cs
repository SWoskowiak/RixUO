// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// What of the view a thing's art covers. It stands on its tile and goes up from there, a tree by several tiles, and to
    /// both sides: it is seen before its tile is.
    /// </summary>
    internal static class ArtInView
    {
        // Pixels past the sides of the view where tiles are looked through for art that reaches in.
        public const int SIDE = 512;

        // Pixels below the view where a tile is still known. Trees are no taller than that.
        public const int BELOW = 512;

        /// <param name="x">Where the thing's tile is drawn, as <see cref="GameObjects.GameObject.RealScreenPosition"/>.</param>
        /// <param name="shadow">How far its shadow may fall from it, any way.</param>
        public static bool Touches(int x, int y, int width, int height, int shadow, Vector2 min, Vector2 max)
        {
            int left = x + 22 - (width >> 1), bottom = y + 44;

            return left - shadow <= max.X && left + width + shadow >= min.X && bottom - height - shadow <= max.Y && bottom + shadow >= min.Y + 44;
        }

        /// <summary>
        /// How many tiles from the middle of the view, along either axis, things may stand whose art is seen.
        /// </summary>
        /// <param name="width">Of the view, in pixels of the world.</param>
        public static int Tiles(float width, float height) => (int)MathF.Ceiling(((width + height) / 2f + BELOW) / 44f);
    }
}