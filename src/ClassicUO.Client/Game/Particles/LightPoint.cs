// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Game.Particles
{
    /// <summary>A particle light in world terms: tile x, y, height z, reach on screen in pixels, intensity.</summary>
    public readonly struct LightPoint
    {
        public readonly float X, Y, Z;
        public readonly float RadiusPixels;
        public readonly float Intensity;

        /// <summary>The second, wider pool of a light indoors (its interior illumination).</summary>
        public readonly bool IsInterior;

        /// <summary>The height of a floor or roof over the light that is drawn: it lights only what is lower. float.MaxValue for none.</summary>
        public readonly float Ceiling;

        public LightPoint(float x, float y, float z, float radiusPixels, float intensity, bool isInterior = false, float ceiling = float.MaxValue)
        {
            IsInterior = isInterior;
            Ceiling = ceiling;
            X = x;
            Y = y;
            Z = z;
            RadiusPixels = radiusPixels;
            Intensity = intensity;
        }
    }
}
