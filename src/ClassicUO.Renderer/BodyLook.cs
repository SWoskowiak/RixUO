// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    /// <summary>What a picture of a character, or of something worn, is of (IsometricWorld.fx knows them by these numbers).</summary>
    public enum BodyStuff
    {
        /// <summary>Skin, hair and what is held.</summary>
        Skin,

        /// <summary>An animal: it has a back for snow to lie on, lower than shoulders are.</summary>
        Beast,

        /// <summary>Rain soaks into this from the hem up.</summary>
        Cloth,

        /// <summary>Snow lies all over what is worn on the head.</summary>
        ClothHat,

        /// <summary>Rain makes this shine all over.</summary>
        Metal,
        MetalHat,

        /// <summary>A corpse: snow gathers all over what of it faces up.</summary>
        Lying
    }

    /// <summary>
    /// The snow and the wet on a character (<see cref="UltimaBatcher2D.SetBody"/>). Everything is in pixels of the art.
    /// </summary>
    public readonly struct BodyLook
    {
        // Only characters have so little in Normal.Z; the shader tells them by that.
        private const int CODES = 1000;

        /// <param name="snow">How much snow lies on it, 0..1.</param>
        /// <param name="wet">How wet it is, 0..1.</param>
        /// <param name="feet">Where it stands, in draw space.</param>
        /// <param name="head">The top of its head from there: to the right, and up.</param>
        /// <param name="top">And the top of the picture drawn: of its body, or of something worn.</param>
        /// <param name="facing">Which way it looks, 0..7 as the game counts: its flecks turn with it, and its face stays clear.</param>
        /// <param name="stuff">What the picture is of.</param>
        /// <param name="rides">Whether it sits on a mount: its clothes end higher up.</param>
        /// <param name="seed">Which flecks of snow it has, 0..7.</param>
        /// <param name="flecks">How many of them are left, 0..1: they melt before the rest of the snow.</param>
        public BodyLook(float snow, float wet, Vector2 feet, Point head, int top, int facing, BodyStuff stuff, bool rides, int seed, float flecks = 1f)
        {
            Feet = feet;
            Shown = snow > 0.01f || wet > 0.01f;

            // Whole numbers a float holds exactly (IsometricWorld.fx takes them apart).
            Code = -(CODES + Part(snow) + 64 * Part(wet) + 4096 * Math.Clamp(head.Y, 1, 255) + 1048576 * (facing & 7));
            Look = 1 + Math.Clamp(top, 0, 511) + 512 * (int)stuff + 4096 * (Math.Clamp(head.X, -16, 15) + 16) + 131072 * ((seed & 7) + 8 * (int)MathF.Round((1f - Math.Clamp(flecks, 0f, 1f)) * 7f)) + (rides ? 8388608 : 0);
        }

        private static int Part(float of) => (int)MathF.Round(Math.Clamp(of, 0f, 1f) * 63f);

        public readonly Vector2 Feet;
        public readonly float Code, Look;
        public readonly bool Shown;
    }
}
