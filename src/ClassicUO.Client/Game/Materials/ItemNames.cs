// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// What things are called on screen: by the names in Data/Materials/materials.json where it has one for their
    /// graphic. Only what is shown changes: nothing the server or a plugin reads goes by these names.
    /// </summary>
    internal static class ItemNames
    {
        // The texts (clilocs) naming each graphic start here.
        private const int NAMES = 1020000;

        /// <summary>
        /// What to show for <paramref name="text"/>, which the server says a thing of <paramref name="graphic"/> is
        /// called: our name for it if that is only the usual one, and not a name it was given.
        /// </summary>
        public static string Shown(ushort graphic, string text)
        {
            string name = MaterialLibrary.Instance.NameOf(graphic);

            if (name == null)
            {
                return text;
            }

            var files = Client.Game.UO.FileManager;

            return Rename(name, text, files.TileData.StaticData[graphic].Name, files.Clilocs.GetString(NAMES + graphic));
        }

        /// <summary><paramref name="name"/> in place of <paramref name="text"/> when that is one of the <paramref name="usual"/> names, in any case.</summary>
        internal static string Rename(string name, string text, params string[] usual)
        {
            string said = text?.Trim();

            return !string.IsNullOrEmpty(said) && Array.Exists(usual, u => string.Equals(u?.Trim(), said, StringComparison.OrdinalIgnoreCase)) ? name : text;
        }
    }
}
