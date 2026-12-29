// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// What a land tile or static graphic is made of. Footsteps, rain, wetness and light read it.
    /// The names are the keys used in Data/Materials/materials.json.
    /// </summary>
    internal enum TileMaterial : byte
    {
        None = 0,
        Stone,
        Wood,
        Dirt,
        Mud,
        Grass,
        Sand,
        Snow,
        Water,
        Cloth,
        Metal,
        Foliage,
        Thatch,
        Glass,
        Lava
    }

    internal static class MaterialNames
    {
        public const int COUNT = (int)TileMaterial.Lava + 1;

        private static readonly string[] _names =
        {
            "none", "stone", "wood", "dirt", "mud", "grass", "sand", "snow", "water", "cloth", "metal", "foliage", "thatch", "glass", "lava"
        };

        public static string Name(TileMaterial material)
        {
            int i = (int)material;

            return i >= 0 && i < _names.Length ? _names[i] : "none";
        }

        public static bool TryParse(string text, out TileMaterial material)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                string key = text.Trim();

                for (int i = 0; i < _names.Length; i++)
                {
                    if (string.Equals(_names[i], key, StringComparison.OrdinalIgnoreCase))
                    {
                        material = (TileMaterial)i;

                        return true;
                    }
                }
            }

            material = TileMaterial.None;

            return false;
        }
    }
}
