// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Text;
using ClassicUO.Assets;

namespace ClassicUO.Game.Materials
{
    /// <summary>How a graphic's material was decided, for the -tile command and tests.</summary>
    internal enum MaterialSource : byte
    {
        None,
        Override,
        MaterialWord,
        ObjectWord,
        Flag,
        RadarColour
    }

    /// <summary>
    /// The rules of materials.json, compiled: tiledata names are matched word by word, material
    /// words before object words, then tiledata flags, then the graphic's radar colour.
    /// </summary>
    internal sealed class MaterialRules
    {
        /// <summary>Light passing through each material when nothing in the file says otherwise.</summary>
        private static readonly float[] _defaultLight =
        {
            1f,    // none
            0f,    // stone
            0f,    // wood
            0f,    // dirt
            0f,    // mud
            1f,    // grass
            0f,    // sand
            0f,    // snow
            1f,    // water
            0.15f, // cloth
            0f,    // metal
            0.5f,  // foliage
            0f,    // thatch
            0.85f, // glass
            1f     // lava
        };

        private readonly List<(TileMaterial Material, Phrase Phrase)> _materialWords = new List<(TileMaterial, Phrase)>();
        private readonly List<(TileMaterial Material, Phrase Phrase)> _objectWords = new List<(TileMaterial, Phrase)>();
        private readonly List<(float Light, Phrase Phrase)> _openWalls = new List<(float, Phrase)>();
        private readonly float[] _light = (float[])_defaultLight.Clone();

        public MaterialRules(MaterialSettings settings, Action<string> warn = null)
        {
            settings ??= new MaterialSettings();
            FoliageMinHeight = settings.FoliageMinHeight;

            foreach (KeyValuePair<string, MaterialProperties> pair in settings.Materials ?? new Dictionary<string, MaterialProperties>())
            {
                if (MaterialNames.TryParse(pair.Key, out TileMaterial m) && pair.Value != null)
                {
                    _light[(int)m] = Math.Clamp(pair.Value.Light, 0f, 1f);
                }
                else
                {
                    warn?.Invoke($"unknown material '{pair.Key}'");
                }
            }

            AddWords(settings.MaterialWords, _materialWords, warn);
            AddWords(settings.ObjectWords, _objectWords, warn);

            foreach (OpenWallRule rule in settings.OpenWalls ?? new List<OpenWallRule>())
            {
                foreach (string w in rule?.Words ?? new List<string>())
                {
                    if (Phrase.TryParse(w, out Phrase p))
                    {
                        _openWalls.Add((Math.Clamp(rule.Light, 0f, 1f), p));
                    }
                }
            }
        }

        public int FoliageMinHeight { get; }

        /// <summary>Light passing through a wall piece, door or tree made of <paramref name="material"/>, 0..1.</summary>
        public float Light(TileMaterial material) => _light[(int)material];

        /// <summary>The material named by <paramref name="name"/>, by material words then object words.</summary>
        public TileMaterial ByName(string name, out MaterialSource source)
        {
            string[] words = Words(name);

            if (words.Length != 0)
            {
                foreach ((TileMaterial m, Phrase p) in _materialWords)
                {
                    if (p.Matches(words))
                    {
                        source = MaterialSource.MaterialWord;

                        return m;
                    }
                }

                foreach ((TileMaterial m, Phrase p) in _objectWords)
                {
                    if (p.Matches(words))
                    {
                        source = MaterialSource.ObjectWord;

                        return m;
                    }
                }
            }

            source = MaterialSource.None;

            return TileMaterial.None;
        }

        /// <summary>Light through a wall piece named <paramref name="name"/> if an open-wall rule names it.</summary>
        public bool TryOpenWall(string name, out float light)
        {
            string[] words = Words(name);

            foreach ((float l, Phrase p) in _openWalls)
            {
                if (p.Matches(words))
                {
                    light = l;

                    return true;
                }
            }

            light = 0f;

            return false;
        }

        /// <summary>A static's material from its name, then its flags, then its radar colour.</summary>
        public TileMaterial ClassifyStatic(string name, TileFlag flags, ushort radarColour, out MaterialSource source)
        {
            TileMaterial m = ByName(name, out source);

            if (source != MaterialSource.None)
            {
                return m;
            }

            if ((flags & TileFlag.Foliage) != 0)
            {
                source = MaterialSource.Flag;

                return TileMaterial.Foliage;
            }

            if ((flags & TileFlag.Wet) != 0)
            {
                source = MaterialSource.Flag;

                return TileMaterial.Water;
            }

            m = ByRadarColour(radarColour, isLand: false);
            source = m == TileMaterial.None ? MaterialSource.None : MaterialSource.RadarColour;

            return m;
        }

        /// <summary>A land tile's material from its name, then its flags, then its radar colour.</summary>
        public TileMaterial ClassifyLand(string name, TileFlag flags, ushort radarColour, out MaterialSource source)
        {
            TileMaterial m = ByName(name, out source);

            if (source != MaterialSource.None)
            {
                return m;
            }

            if ((flags & TileFlag.Wet) != 0)
            {
                source = MaterialSource.Flag;

                return TileMaterial.Water;
            }

            m = ByRadarColour(radarColour, isLand: true);
            source = m == TileMaterial.None ? MaterialSource.None : MaterialSource.RadarColour;

            return m;
        }

        /// <summary>
        /// A rough guess from a graphic's average colour (radarcol.mul, 5-5-5 bits). Only used when
        /// the name says nothing: it agrees with the names about 94% of the time.
        /// </summary>
        internal static TileMaterial ByRadarColour(ushort colour, bool isLand)
        {
            float r = ((colour >> 10) & 31) * (255f / 31f);
            float g = ((colour >> 5) & 31) * (255f / 31f);
            float b = (colour & 31) * (255f / 31f);
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float lightness = (max + min) * 0.5f;
            float saturation = max - min;

            if (max < 20f)
            {
                return TileMaterial.None; // black: the void between areas
            }

            if (b > r + 25f && b > g)
            {
                return TileMaterial.Water;
            }

            if (lightness > 200f && saturation < 30f)
            {
                return TileMaterial.Snow;
            }

            if (g > r + 10f && g > b + 10f)
            {
                return isLand ? TileMaterial.Grass : TileMaterial.Foliage;
            }

            if (saturation < 25f)
            {
                return TileMaterial.Stone;
            }

            if (r > b + 40f && lightness > 140f)
            {
                return isLand ? TileMaterial.Sand : TileMaterial.Wood;
            }

            if (r > b + 20f)
            {
                return isLand ? TileMaterial.Dirt : TileMaterial.Wood;
            }

            return TileMaterial.None;
        }

        private static void AddWords(List<WordRule> rules, List<(TileMaterial, Phrase)> into, Action<string> warn)
        {
            foreach (WordRule rule in rules ?? new List<WordRule>())
            {
                if (rule == null)
                {
                    continue;
                }

                if (!MaterialNames.TryParse(rule.Material, out TileMaterial m) && !string.Equals(rule.Material?.Trim(), "none", StringComparison.OrdinalIgnoreCase))
                {
                    warn?.Invoke($"unknown material '{rule.Material}' in a word rule");

                    continue;
                }

                foreach (string w in rule.Words ?? new List<string>())
                {
                    if (Phrase.TryParse(w, out Phrase p))
                    {
                        into.Add((m, p));
                    }
                }
            }
        }

        /// <summary>Lower-case words of a tiledata name; anything but letters separates them.</summary>
        internal static string[] Words(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return Array.Empty<string>();
            }

            var words = new List<string>();
            var sb = new StringBuilder();

            foreach (char c in name)
            {
                if (char.IsLetter(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
                else if (sb.Length != 0)
                {
                    words.Add(sb.ToString());
                    sb.Clear();
                }
            }

            if (sb.Length != 0)
            {
                words.Add(sb.ToString());
            }

            return words.ToArray();
        }

        /// <summary>A word or phrase to find in a name. A trailing '*' on the last word matches any ending.</summary>
        internal readonly struct Phrase
        {
            private readonly string[] _words;
            private readonly bool _prefix;

            private Phrase(string[] words, bool prefix)
            {
                _words = words;
                _prefix = prefix;
            }

            public static bool TryParse(string text, out Phrase phrase)
            {
                phrase = default;

                if (string.IsNullOrWhiteSpace(text))
                {
                    return false;
                }

                string t = text.Trim();
                bool prefix = t.EndsWith('*');
                string[] words = Words(prefix ? t.TrimEnd('*') : t);

                if (words.Length == 0)
                {
                    return false;
                }

                phrase = new Phrase(words, prefix);

                return true;
            }

            public bool Matches(string[] name)
            {
                int n = _words.Length;

                for (int start = 0; start + n <= name.Length; start++)
                {
                    bool all = true;

                    for (int k = 0; k < n && all; k++)
                    {
                        bool last = k == n - 1;
                        all = last && _prefix ? name[start + k].StartsWith(_words[k], StringComparison.Ordinal) : name[start + k] == _words[k];
                    }

                    if (all)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}
