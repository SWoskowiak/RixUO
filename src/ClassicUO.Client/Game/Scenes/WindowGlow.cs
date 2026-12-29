// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// How strongly a window glows at night: by the light that reaches it from lights inside on
    /// its floor. Each light gives intensity x (1 - distance / reach), its reach being its radius
    /// times a multiple; the sum times a gain, up to a maximum, is the glow, 0 (dark) to 1 (the
    /// classic full glow). Distances are measured on screen, as the lights are drawn. The tuning
    /// is the "windows" section of Data/Lighting/shape-lighting.json.
    /// </summary>
    internal static class WindowGlow
    {
        /// <summary>Glow below this is not drawn.</summary>
        public const float MIN_GLOW = 0.02f;

        /// <summary>A light on the window's floor: from 4 z below its base up to the storey above.</summary>
        public static bool OnFloor(float lightZ, int windowZ)
        {
            return lightZ >= windowZ - 4 && lightZ < windowZ + 20;
        }

        /// <summary>
        /// Light reaching a window (tile <paramref name="x"/>, <paramref name="y"/>, floor
        /// <paramref name="z"/>) from one light; 0 off its floor or out of its reach.
        /// </summary>
        public static float From(in LightPoint light, int x, int y, int z, float reachFactor)
        {
            if (!OnFloor(light.Z, z) || light.RadiusPixels <= 0f || light.Intensity <= 0f)
            {
                return 0f;
            }

            float dx = light.X - x, dy = light.Y - y;
            float sx = (dx - dy) * 22f, sy = (dx + dy) * 22f;
            float reach = light.RadiusPixels * Math.Max(0.01f, reachFactor);
            float d = MathF.Sqrt(sx * sx + sy * sy);

            return d >= reach ? 0f : light.Intensity * (1f - d / reach);
        }

        /// <summary>The glow for the light summed over every light: 0 to <paramref name="max"/> (at most 1).</summary>
        public static float Strength(float light, float gain, float max)
        {
            return Math.Clamp(light * gain, 0f, Math.Clamp(max, 0f, 1f));
        }
    }
}
