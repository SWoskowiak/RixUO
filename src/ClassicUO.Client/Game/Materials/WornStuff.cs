// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Materials
{
    /// <summary>What the things people wear are made of, for how rain shows on them: cloth soaks it up, metal shines.</summary>
    internal static class WornStuff
    {
        // By graphic, each looked at once: 0 for not yet.
        private static readonly byte[] _known = new byte[ushort.MaxValue + 1];

        /// <summary>What an item worn on <paramref name="layer"/> is made of, by the name the files give it.</summary>
        public static BodyStuff Of(ushort graphic, Layer layer, string name)
        {
            if (layer is Layer.Hair or Layer.Beard or Layer.Face)
            {
                return BodyStuff.Skin;
            }

            ref byte known = ref _known[graphic];

            if (known == 0)
            {
                known = IsMetal(name) ? (byte)2 : (byte)1;
            }

            bool metal = known == 2;

            return layer switch
            {
                Layer.Helmet => metal ? BodyStuff.MetalHat : BodyStuff.ClothHat,
                Layer.OneHanded or Layer.TwoHanded => metal ? BodyStuff.Metal : BodyStuff.Skin, // neither soaks
                _ => metal ? BodyStuff.Metal : BodyStuff.Cloth
            };
        }

        /// <summary>Whether something of this name is plate, chain or ring mail, a helmet or a shield of metal.</summary>
        public static bool IsMetal(string name)
        {
            if (string.IsNullOrEmpty(name) || Has("bone") || Has("wooden") || Has("woodland"))
            {
                return false;
            }

            return Has("plate") || Has("mail") || Has("helm") || Has("bascinet") || Has("kabuto") || Has("shield") || Has("buckler");

            bool Has(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
        }
    }
}
