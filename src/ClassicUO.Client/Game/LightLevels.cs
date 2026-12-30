// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;

namespace ClassicUO.Game
{
    /// <summary>
    /// The light level the world is drawn at: the server's, or with ClassicUO lighting the custom
    /// level of the Video options.
    /// </summary>
    internal static class LightLevels
    {
        /// <summary>Works the levels out again from what the server last sent, after an option changed.</summary>
        public static void Apply(World world, Profile profile)
        {
            world.Light.Overall = Overall(profile, world.Light.RealOverall);
            world.Light.Personal = Personal(profile, world.Light.RealPersonal);
        }

        /// <summary>The level (0 full light, higher is darker) for the server's <paramref name="real"/>.</summary>
        public static int Overall(Profile profile, int real)
        {
            if (profile == null || !profile.CustomLightLevelOn)
            {
                return real;
            }

            return profile.LightLevelType == 1 ? Math.Min(real, profile.LightLevel) : profile.LightLevel;
        }

        /// <summary>What the character sees by (night sight) for the server's <paramref name="real"/>.</summary>
        public static int Personal(Profile profile, int real) => profile != null && profile.CustomLightLevelOn ? 0 : real;
    }
}
