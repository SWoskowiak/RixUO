// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Game.Particles
{
    /// <summary>How the light of a flame is just now; all 0 for other lights.</summary>
    /// <param name="SwayX">How far it is from its place, in tiles.</param>
    /// <param name="SwayY">The same to the south.</param>
    /// <param name="Rim">How its rim wavers: to one side (x, y) and all round (z), as a share of its reach.</param>
    /// <param name="Width">How wide it is, in tiles: its shadows are the softer for it.</param>
    /// <param name="Sways">The farthest it ever is from its place along either axis, in tiles.</param>
    public readonly record struct LightFlame(float SwayX, float SwayY, Microsoft.Xna.Framework.Vector3 Rim, float Width, float Sways);

    /// <summary>A particle light in world terms: tile x, y, height z, reach on screen in pixels, intensity.</summary>
    public readonly struct LightPoint
    {
        public readonly float X, Y, Z;
        public readonly float RadiusPixels;
        public readonly float Intensity;

        /// <summary>The second, wider pool of a light indoors (its interior illumination).</summary>
        public readonly bool IsInterior;

        /// <summary>The height of the floor or roof over the light: it lights only what is lower. float.MaxValue for none.</summary>
        public readonly float Ceiling;

        public readonly LightFlame Flame;

        public LightPoint(float x, float y, float z, float radiusPixels, float intensity, bool isInterior = false, float ceiling = float.MaxValue, LightFlame flame = default)
        {
            Flame = flame;
            IsInterior = isInterior;
            Ceiling = ceiling;
            X = x;
            Y = y;
            Z = z;
            RadiusPixels = radiusPixels;
            Intensity = intensity;
        }

        /// <summary>Whether this is the wider pool of <paramref name="light"/>.</summary>
        public bool IsPoolOf(in LightPoint light) =>
            IsInterior && !light.IsInterior && X == light.X && Y == light.Y && Z == light.Z && Ceiling == light.Ceiling && RadiusPixels >= light.RadiusPixels;
    }
}
