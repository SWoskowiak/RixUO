// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using ClassicUO.Assets;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer;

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

        /// <summary>How each material looks wet when nothing in the file says otherwise. What isn't there stays as it is.</summary>
        private static readonly WetLook[] _defaultWet = new WetLook[MaterialNames.COUNT];

        static MaterialRules()
        {
            Array.Fill(_defaultWet, new WetLook(0f, 0f, 0f, 12f));
            _defaultWet[(int)TileMaterial.Stone] = new WetLook(0.2f, 0.85f, 0.6f, 18f);
            _defaultWet[(int)TileMaterial.Wood] = new WetLook(0.22f, 0.95f, 0.5f, 30f);
            _defaultWet[(int)TileMaterial.Dirt] = new WetLook(0.26f, 0.4f, 0.35f, 42f);
            _defaultWet[(int)TileMaterial.Mud] = new WetLook(0.22f, 0.9f, 0.5f, 60f);
            _defaultWet[(int)TileMaterial.Grass] = new WetLook(0.12f, 0.55f, 0.5f, 30f);
            _defaultWet[(int)TileMaterial.Sand] = new WetLook(0.24f, 0.2f, 0.2f, 24f);
            _defaultWet[(int)TileMaterial.Cloth] = new WetLook(0.2f, 0.1f, 0f, 48f);
            _defaultWet[(int)TileMaterial.Metal] = new WetLook(0.05f, 1f, 0.9f, 12f);
            _defaultWet[(int)TileMaterial.Foliage] = new WetLook(0.06f, 0.4f, 0.6f, 20f);
            _defaultWet[(int)TileMaterial.Thatch] = new WetLook(0.18f, 0.25f, 0.2f, 48f);
            _defaultWet[(int)TileMaterial.Glass] = new WetLook(0.03f, 1f, 0.9f, 12f);
        }

        private readonly List<(TileMaterial Material, Phrase Phrase)> _materialWords = new List<(TileMaterial, Phrase)>();
        private readonly List<(TileMaterial Material, Phrase Phrase)> _objectWords = new List<(TileMaterial, Phrase)>();
        private readonly List<(float Light, Phrase Phrase)> _openWalls = new List<(float, Phrase)>();
        private readonly List<(float Tiles, bool Lit, bool Above, Phrase Phrase)> _warm = new List<(float, bool, bool, Phrase)>();
        private readonly List<Phrase> _paving = new List<Phrase>();
        private readonly List<Phrase> _trees = new List<Phrase>();
        private readonly List<Phrase> _littleSnow = new List<Phrase>();
        private readonly List<Phrase> _streetLamps = new List<Phrase>();
        private readonly List<Phrase> _stairs = new List<Phrase>();
        private readonly List<Phrase> _noSnow = new List<Phrase>();
        private readonly HashSet<ushort> _noSnowGraphics;
        private readonly HashSet<ushort> _looksLeft, _looksRight;
        private readonly List<Phrase> _statues = new List<Phrase>();
        private readonly List<Phrase> _stoneFurniture = new List<Phrase>();
        private readonly List<Phrase> _mountains = new List<Phrase>();
        private readonly HashSet<ushort> _mountainEdges;
        private readonly HashSet<ushort> _faces;
        private readonly HashSet<ushort> _dirtRoads;
        private readonly HashSet<ushort> _cobbles;
        private readonly HashSet<ushort> _planks;
        private readonly HashSet<ushort> _openings;
        private readonly float[] _light = (float[])_defaultLight.Clone();
        private readonly WetLook[] _wet = (WetLook[])_defaultWet.Clone();

        // What gives underfoot. Water does not count: a foot in it splashes as on the hardest stone.
        private readonly HashSet<TileMaterial> _soft = new HashSet<TileMaterial>
        {
            TileMaterial.Dirt, TileMaterial.Mud, TileMaterial.Grass, TileMaterial.Sand, TileMaterial.Snow, TileMaterial.Cloth, TileMaterial.Foliage, TileMaterial.Thatch
        };

        public MaterialRules(MaterialSettings settings, Action<string> warn = null)
        {
            settings ??= new MaterialSettings();
            FoliageMinHeight = settings.FoliageMinHeight;
            SoakSeconds = Math.Max(0.1f, settings.SoakSeconds);
            SnowSettleSeconds = Math.Max(0.1f, settings.SnowSettleSeconds);
            SnowMeltSeconds = Math.Max(0.1f, settings.SnowMeltSeconds);

            foreach (KeyValuePair<string, MaterialProperties> pair in settings.Materials ?? new Dictionary<string, MaterialProperties>())
            {
                if (MaterialNames.TryParse(pair.Key, out TileMaterial m) && pair.Value != null)
                {
                    MaterialProperties p = pair.Value;
                    WetLook wet = _wet[(int)m];
                    _light[(int)m] = Math.Clamp(p.Light, 0f, 1f);
                    _wet[(int)m] = new WetLook
                    (
                        Math.Clamp(p.WetDarken ?? wet.Darken, 0f, 1f),
                        Math.Clamp(p.WetShine ?? wet.Shine, 0f, 1f),
                        Math.Clamp(p.WetSharp ?? wet.Sharp, 0f, 1f),
                        Math.Max(0.1f, p.DrySeconds ?? wet.Dry)
                    );

                    switch (p.Ground?.Trim().ToLowerInvariant())
                    {
                        case null: break;
                        case "soft": _soft.Add(m); break;
                        case "hard": _soft.Remove(m); break;
                        default: warn?.Invoke($"ground of '{pair.Key}' is neither hard nor soft: '{p.Ground}'"); break;
                    }
                }
                else
                {
                    warn?.Invoke($"unknown material '{pair.Key}'");
                }
            }

            foreach (TileMaterial soft in _soft)
            {
                SoftBits |= 1u << (int)soft;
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

            foreach (WarmRule rule in settings.Warm ?? new List<WarmRule>())
            {
                foreach (string w in rule?.Words ?? new List<string>())
                {
                    if (Phrase.TryParse(w, out Phrase p))
                    {
                        _warm.Add((Math.Clamp(rule.Tiles, 0f, 12f), rule.Lit, rule.Above, p));
                    }
                }
            }

            AddPhrases(settings.PavingWords, _paving);
            AddPhrases(settings.TreeWords, _trees);
            AddPhrases(settings.LittleSnowWords, _littleSnow);
            AddPhrases(settings.StreetLampWords, _streetLamps);
            AddPhrases(settings.StairWords, _stairs);
            AddPhrases(settings.NoSnowWords, _noSnow);
            _noSnowGraphics = Graphics(settings.NoSnowGraphics);
            AddPhrases(settings.StoneFurnitureWords, _stoneFurniture);

            StatueRule statues = settings.Statues ?? new StatueRule();
            AddPhrases(statues.Words, _statues);
            _looksLeft = Graphics(statues.LookLeft);
            _looksRight = Graphics(statues.LookRight);

            MountainRule mountains = settings.Mountains ?? new MountainRule();
            AddPhrases(mountains.Words, _mountains);
            _mountainEdges = Graphics(mountains.Edges);
            _openings = Graphics(mountains.Openings);
            MountainFoot = Math.Clamp(mountains.Foot, 0f, 12f);
            MountainClimb = Math.Clamp(mountains.Climb, 0f, 1f);
            MountainBare = Math.Clamp(mountains.Bare, 0f, 255f);
            MountainWhite = Math.Clamp(mountains.White, MountainBare, 255f);
            MountainSmooth = Math.Clamp(mountains.Smooth, 0f, 2f);

            HillRule hills = settings.Hills ?? new HillRule();
            _faces = Graphics(hills.Faces);
            HillSteep = Math.Clamp(hills.Steep, 0f, 90f);

            RoadRule roads = settings.Roads ?? new RoadRule();
            _dirtRoads = Graphics(roads.Dirt);
            _cobbles = Graphics(roads.Cobbles);
            _planks = Graphics(roads.Planks);
        }

        public int FoliageMinHeight { get; }

        /// <summary>How many tiles in from where its rock starts a mountain is bare of snow, however high.</summary>
        public float MountainFoot { get; }

        /// <summary>How far up the slope where a mountain begins the snow on the ground beside it reaches, 0..1.</summary>
        public float MountainClimb { get; }

        /// <summary>How high over its foot (z) a mountain stays bare of snow, and from where on it is white.</summary>
        public float MountainBare { get; }
        public float MountainWhite { get; }

        /// <summary>How far (tiles) snow rounds off its peaks (<see cref="SnowRounding"/>).</summary>
        public float MountainSmooth { get; }

        /// <summary>From which angle on (degrees) the face of a hill is bare of snow.</summary>
        public float HillSteep { get; }

        /// <summary>Whether land is drawn as the face of a bank or dune.</summary>
        public bool IsFace(ushort graphic) => _faces.Contains(graphic);

        /// <summary>Whether land is a road, or its edge; <paramref name="cobbled"/>: of cobbles, not dirt.</summary>
        public bool IsRoad(ushort graphic, out bool cobbled) => (cobbled = _cobbles.Contains(graphic)) || _dirtRoads.Contains(graphic);

        /// <summary>Whether a static is the wooden deck of a bridge or a dock.</summary>
        public bool IsPlank(ushort graphic) => _planks.Contains(graphic);

        private static HashSet<ushort> Graphics(List<string> ranges) =>
            new HashSet<ushort>(new ShapeEntry { Graphics = ranges ?? new List<string>() }.EnumerateGraphics());

        /// <summary>Whether land is mountain, drawn half rock and half something else, or the mouth of a cave.</summary>
        public LandKind KindOfLand(ushort graphic, string name) =>
            _openings.Contains(graphic) ? LandKind.Opening : AnyMatches(_mountains, name) ? LandKind.Mountain : _mountainEdges.Contains(graphic) ? LandKind.MountainEdge : LandKind.Other;

        /// <summary>Whether a floor of <paramref name="material"/> named <paramref name="name"/> is stone laid smooth.</summary>
        public bool IsPaving(string name, TileMaterial material)
        {
            return material == TileMaterial.Stone && AnyMatches(_paving, name);
        }

        /// <summary>Whether a thing of <paramref name="material"/> named <paramref name="name"/> is a tree or a piece of one.</summary>
        public bool IsTree(string name, TileMaterial material) => material == TileMaterial.Foliage && AnyMatches(_trees, name);

        /// <summary>Whether only a little snow lies on a thing named <paramref name="name"/>, however much falls.</summary>
        public bool KeepsLittleSnow(string name) => AnyMatches(_littleSnow, name);

        /// <summary>Whether a thing of metal named <paramref name="name"/> is a street lamp, with snow on top.</summary>
        public bool IsStreetLamp(string name) => AnyMatches(_streetLamps, name);

        /// <summary>Whether a thing named <paramref name="name"/> is a piece of stairs one walks up.</summary>
        public bool IsStair(string name, TileFlag flags) => (flags & TileFlag.Bridge) != 0 && AnyMatches(_stairs, name);

        /// <summary>Whether no snow lies on the static <paramref name="graphic"/>, named <paramref name="name"/>.</summary>
        public bool KeepsNoSnow(ushort graphic, string name) => _noSnowGraphics.Contains(graphic) || AnyMatches(_noSnow, name);

        /// <summary>Whether a stone thing named <paramref name="name"/> is only dusted with snow, as furniture is.</summary>
        public bool IsStoneFurniture(string name) => AnyMatches(_stoneFurniture, name);

        /// <summary>Whether a static is a statue; <paramref name="looks"/>: which way on screen, 1 right, -1 left, 0 neither.</summary>
        public bool IsStatue(ushort graphic, string name, out int looks)
        {
            looks = _looksLeft.Contains(graphic) ? -1 : _looksRight.Contains(graphic) ? 1 : 0;

            return looks != 0 || AnyMatches(_statues, name);
        }

        // With less than this share of its art green, a piece of a tree has no green leaves. The client's
        // bare trunks have 3% at most, trees drawn in one piece with their leaves 50% and more.
        private const float GREEN_LEAVES = 0.25f;

        /// <summary>
        /// How snow lies on a piece of a tree, by the share of its art that is green. Most trees are two
        /// pieces, a bare trunk and, told by their flag, the leaves; others are one, and have snow on what is
        /// green of them only (<paramref name="trunk"/>). Evergreens are covered more than others.
        /// </summary>
        public static SnowHold TreeSnow(string name, TileFlag flags, float green, out bool trunk)
        {
            bool leaves = (flags & TileFlag.Foliage) != 0;
            bool evergreen = LeafFall.IsEvergreen(name, flags | TileFlag.Foliage);
            // The leaves of some have a limb among them. Without green: red, pink or grey leaves; or no leaves.
            trunk = green >= GREEN_LEAVES && !(leaves && (evergreen || IsLeaves(name)));

            return !leaves && green < GREEN_LEAVES ? SnowHold.None : evergreen ? SnowHold.Evergreen : SnowHold.Leaves;
        }

        /// <summary>Whether a thing with these flags named <paramref name="name"/> is the leaves of a tree, a piece of their own.</summary>
        public static bool IsTreeLeaves(string name, TileFlag flags) => (flags & TileFlag.Foliage) != 0 && (IsLeaves(name) || LeafFall.IsEvergreen(name, flags));

        private static bool IsLeaves(string name) => name != null && name.Contains("leaves", StringComparison.OrdinalIgnoreCase);

        /// <summary>How long heavy rain takes to soak what it falls on, in seconds.</summary>
        public float SoakSeconds { get; }

        /// <summary>How long heavy snow takes to cover everything, and that to melt, in seconds.</summary>
        public float SnowSettleSeconds { get; }
        public float SnowMeltSeconds { get; }

        /// <summary>
        /// How many tiles around a thing named <paramref name="name"/> no snow stays; 0 for most.
        /// <paramref name="fire"/>: it is one of the things with a fire, lit or not, that none lies on.
        /// <paramref name="above"/>: it melts only over it.
        /// </summary>
        public float Warmth(string name, TileFlag flags, out bool fire, out bool above)
        {
            string[] words = Words(name);

            foreach ((float tiles, bool lit, bool over, Phrase p) in _warm)
            {
                if (p.Matches(words))
                {
                    fire = true;
                    above = over;

                    return lit && (flags & TileFlag.LightSource) == 0 ? 0f : tiles;
                }
            }

            fire = above = false;

            return 0f;
        }

        /// <summary>What water does to things of <paramref name="material"/>.</summary>
        public WetLook Wet(TileMaterial material) => _wet[(int)material];

        /// <summary>Whether ground of <paramref name="material"/> gives underfoot, as grass does and stone doesn't.</summary>
        public bool IsSoft(TileMaterial material) => _soft.Contains(material);

        /// <summary>The same as a bit for each material, by its number.</summary>
        public uint SoftBits { get; }

        /// <summary>Light passing through a wall piece, door or tree made of <paramref name="material"/>, 0..1.</summary>
        public float Light(TileMaterial material) => _light[(int)material];

        // Thousands of graphics share a few names (all land, 42), and there are hundreds of words to try each with.
        private readonly ConcurrentDictionary<string, (TileMaterial Material, MaterialSource Source)> _byName = new ConcurrentDictionary<string, (TileMaterial, MaterialSource)>();

        /// <summary>The material named by <paramref name="name"/>, by material words then object words.</summary>
        public TileMaterial ByName(string name, out MaterialSource source)
        {
            if (!_byName.TryGetValue(name ?? "", out (TileMaterial Material, MaterialSource Source) known))
            {
                known.Material = FindByName(name, out known.Source);
                _byName[name ?? ""] = known;
            }

            source = known.Source;

            return known.Material;
        }

        private TileMaterial FindByName(string name, out MaterialSource source)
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

        private static readonly Phrase _wall = Phrase.TryParse("wall", out Phrase p) ? p : default;

        /// <summary>Whether a thing is called a wall.</summary>
        public static bool IsWallByName(string name) => _wall.Matches(Words(name));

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

        private static bool AnyMatches(List<Phrase> phrases, string name)
        {
            string[] words = Words(name);

            foreach (Phrase p in phrases)
            {
                if (p.Matches(words))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddPhrases(List<string> words, List<Phrase> into)
        {
            foreach (string w in words ?? new List<string>())
            {
                if (Phrase.TryParse(w, out Phrase p))
                {
                    into.Add(p);
                }
            }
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
