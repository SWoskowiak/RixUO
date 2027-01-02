// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Particles;
using ClassicUO.Game.Water;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Materials
{
    /// <summary>How a static stops light.</summary>
    internal enum LightBlock : byte
    {
        None,

        /// <summary>A wall, door or window on a front edge of its tile (see <see cref="WallEdge"/>).</summary>
        Edge,

        /// <summary>Its whole tile, like a tree.</summary>
        Centre
    }

    /// <summary>What a static is made of and how it treats light.</summary>
    internal readonly struct StaticMaterial
    {
        public readonly TileMaterial Material;
        public readonly MaterialSource Source;
        public readonly LightBlock Block;
        public readonly WallEdge Edge;

        /// <summary>Light passing through it where it blocks, 0..1.</summary>
        public readonly float Light;

        /// <summary>
        /// The edges a wall-like piece's art fills at some height, though not enough of them to be a
        /// wall there (<see cref="Edge"/>): an arch stands on its edge by its lintel. None for others.
        /// </summary>
        public readonly WallEdge ArtEdge;

        /// <summary>A plant or hanging with no height in tiledata whose art stands up from its tile (see <see cref="WallPlacement.Rising"/>).</summary>
        public readonly bool Stands;

        /// <summary>A wall piece that is a post or a column (<see cref="WallPlacement.IsPost"/>).</summary>
        public readonly bool Post;

        /// <summary>Stone laid smooth, where it is a floor (<see cref="MaterialRules.IsPaving"/>).</summary>
        public readonly bool Paving;

        /// <summary>A piece of stairs (<see cref="MaterialRules.IsStair"/>).</summary>
        public readonly bool Stair;

        /// <summary>How many tiles around it no snow stays: a fire's (<see cref="MaterialRules.Warmth"/>).</summary>
        public readonly float Warmth;

        /// <summary>No snow stays only on what is over it, not on the ground under it.</summary>
        public readonly bool WarmsAbove;

        /// <summary>How snow lies on it, as far as what it is decides: none on the wood of trees (<see cref="MaterialRules.TreeSnow"/>) and on things with a fire.</summary>
        public readonly SnowHold Snow;

        /// <summary>A tree drawn in one piece with its trunk: snow lies on what is green of it only.</summary>
        public readonly bool Trunk;

        /// <summary>For a low wall piece on the back half of its tile, the edge it runs along as if it stood in front (<see cref="WallPlacement.BackEdge"/>); None for all else.</summary>
        public readonly WallEdge Back;

        /// <summary>A statue, with a snow of its own; and which way it looks on screen: 1 right, -1 left, 0 neither.</summary>
        public readonly bool Statue;
        public readonly sbyte Looks;

        /// <summary>A piece of a fountain.</summary>
        public readonly bool Fountain;

        /// <summary>A window's opening, in z over its foot (see <see cref="WallPlacement.Opening"/>); both 0 for anything else.</summary>
        public readonly byte Sill, Head;

        public StaticMaterial(TileMaterial material, MaterialSource source, LightBlock block, WallEdge edge, float light, WallEdge artEdge = WallEdge.None, bool stands = false, int sill = 0, int head = 0, bool paving = false, float warmth = 0f, SnowHold snow = SnowHold.Deep, bool post = false, bool stair = false, bool warmsAbove = false, bool statue = false, int looks = 0, bool fountain = false, WallEdge back = WallEdge.None, bool trunk = false)
        {
            Trunk = trunk;
            Back = back;
            Statue = statue;
            Looks = (sbyte)looks;
            Fountain = fountain;
            Stair = stair;
            Post = post;
            Snow = snow;
            Warmth = warmth;
            WarmsAbove = warmsAbove;
            Paving = paving;
            Sill = (byte)sill;
            Head = (byte)head;
            Material = material;
            Source = source;
            Block = block;
            Edge = edge;
            Light = light;
            ArtEdge = artEdge;
            Stands = stands;
        }
    }

    /// <summary>Where the library reads tiledata, radar colours and art; tests supply their own.</summary>
    internal interface ITileArtData
    {
        bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height);

        /// <summary>The share of a static's art that is green, 0..1.</summary>
        float Greenness(ushort graphic);

        bool TryGetLand(ushort graphic, out string name, out TileFlag flags);

        /// <summary>radarcol.mul entry: land graphics first, statics from 0x4000.</summary>
        ushort RadarColour(int index);

        /// <summary>The static's art as an opacity mask, row by row.</summary>
        bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height);
    }

    /// <summary>
    /// Materials and light blocking for every land and static graphic, from the rules in
    /// Data/Materials/materials.json. Each graphic is worked out the first time it is asked for
    /// and kept until the file changes; <see cref="Version"/> then moves on so caches built on
    /// it know to start again.
    /// </summary>
    internal sealed class MaterialLibrary
    {
        public const string DIRECTORY_ENV = "RIXUO_MATERIALS_DIR";
        public const string FILE_NAME = "materials.json";

        private const float SETTINGS_CHECK_SECONDS = 1f;
        private const int STATICS = 0x10000;
        private const int LANDS = 0x4000;

        // A window piece at least this tall in tiledata is a storey's wall with a window in it.
        private const int WINDOW_WALL = 16;

        // The tallest pieces of a wall's top, its battlements.
        internal const int LOW_PIECE = 10;

        // Things up to this tall in tiledata may be lying flat. Of a plant's art little need rise over its
        // tile for it to be standing; of other things (furs and spills lap over it) nearly all.
        private const int STANDS_UNDER = 2;
        private const float PLANT_RISES = 0.02f;
        private const float THING_RISES = 0.75f;

        public static MaterialLibrary Instance { get; } = new MaterialLibrary();

        private readonly string _directory;
        private readonly ITileArtData _data;
        private MaterialRules _rules = new MaterialRules(null);
        private Dictionary<ushort, MaterialOverride> _staticOverrides = new Dictionary<ushort, MaterialOverride>();
        private Dictionary<ushort, MaterialOverride> _landOverrides = new Dictionary<ushort, MaterialOverride>();
        private readonly StaticMaterial[] _statics = new StaticMaterial[STATICS];
        private readonly bool[] _staticKnown = new bool[STATICS];
        private readonly Dictionary<ushort, Footing> _footings = new Dictionary<ushort, Footing>();
        private readonly TileMaterial[] _land = new TileMaterial[LANDS];
        private readonly MaterialSource[] _landSource = new MaterialSource[LANDS];
        private readonly bool[] _landPaving = new bool[LANDS];
        private readonly LandKind[] _landKind = new LandKind[LANDS];
        private readonly bool[] _landKnown = new bool[LANDS];
        private DateTime _settingsTime;
        private float _sinceCheck = SETTINGS_CHECK_SECONDS;

        public MaterialLibrary(string directory = null, ITileArtData data = null)
        {
            _directory = directory ?? ResolveDirectory();
            _data = data ?? new ClientTileArtData();
        }

        /// <summary>Changes whenever the rules change, so anything cached from them is rebuilt.</summary>
        public int Version { get; private set; }

        public MaterialRules Rules => _rules;

        /// <summary>The settings in use.</summary>
        public MaterialSettings Settings { get; private set; } = new MaterialSettings();

        public static string ResolveDirectory()
        {
            string fromEnv = Environment.GetEnvironmentVariable(DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return Path.GetFullPath(fromEnv);
            }

            // In development the particles' folder points into the repo; its sibling holds materials.
            string particles = Environment.GetEnvironmentVariable(ParticleLibrary.DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(particles))
            {
                string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(particles).TrimEnd('\\', '/')) ?? "", "Materials");

                if (Directory.Exists(sibling))
                {
                    return sibling;
                }
            }

            return Path.Combine(AppContext.BaseDirectory, "Data", "Materials");
        }

        /// <summary>Loads the rules the first time and reloads them when the file changes.</summary>
        public void Update(float dt)
        {
            _sinceCheck += dt;

            if (_sinceCheck < SETTINGS_CHECK_SECONDS)
            {
                return;
            }

            _sinceCheck = 0f;
            string path = Path.Combine(_directory, FILE_NAME);
            DateTime time = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;

            if (time == _settingsTime)
            {
                return;
            }

            _settingsTime = time;

            if (time == default)
            {
                Apply(new MaterialSettings());

                return;
            }

            try
            {
                MaterialSettings settings = JsonSerializer.Deserialize(File.ReadAllText(path), MaterialsJsonContext.Default.MaterialSettings);
                Apply(settings ?? new MaterialSettings());
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                Log.Warn($"materials: could not read {path}: {ex.Message}");
            }
        }

        /// <summary>Uses <paramref name="settings"/> from now on.</summary>
        public void Apply(MaterialSettings settings)
        {
            settings ??= new MaterialSettings();
            Settings = settings;
            _rules = new MaterialRules(settings, w => Log.Warn($"materials: {w}"));
            _staticOverrides = ParseOverrides(settings.Statics, "statics");
            _landOverrides = ParseOverrides(settings.Land, "land");
            Array.Clear(_staticKnown);
            _footings.Clear();
            Array.Clear(_landKnown);
            Version++;
        }

        public TileMaterial Land(ushort graphic) => Land(graphic, out _);

        public TileMaterial Land(ushort graphic, out MaterialSource source)
        {
            graphic &= LANDS - 1;

            if (!_landKnown[graphic])
            {
                _land[graphic] = ResolveLand(graphic, out _landSource[graphic], out _landPaving[graphic]);
                _landKind[graphic] = _rules.KindOfLand(graphic, _data.TryGetLand(graphic, out string name, out TileFlag _) ? name : null);
                _landKnown[graphic] = true;
            }

            source = _landSource[graphic];

            return _land[graphic];
        }

        private int _allLandKnown = -1;

        /// <summary>
        /// Works out every land tile now rather than when it is first asked for. Work done beside the game may only ask for land, and after this.
        /// </summary>
        public void KnowLand()
        {
            if (_allLandKnown == Version)
            {
                return;
            }

            _allLandKnown = Version;

            for (int i = 0; i < LANDS; i++)
            {
                Land((ushort)i, out _);
            }
        }

        /// <summary>The land tile's material as the renderer is told it (<see cref="WorldAnchor.Material"/>): paving is told apart.</summary>
        public byte LandSurface(ushort graphic)
        {
            TileMaterial m = Land(graphic, out _);

            return _landPaving[graphic & (LANDS - 1)] ? WorldAnchor.PAVING : (byte)m;
        }

        public LandKind KindOfLand(ushort graphic)
        {
            Land(graphic, out _);

            return _landKind[graphic & (LANDS - 1)];
        }

        public ref readonly StaticMaterial Static(ushort graphic)
        {
            if (!_staticKnown[graphic])
            {
                _statics[graphic] = ResolveStatic(graphic);
                _staticKnown[graphic] = true;
            }

            return ref _statics[graphic];
        }

        /// <summary>The ground that a static of stone or wood stands on, for the water that runs past it. None for plants, scenery and anything else.</summary>
        public Footing FootingOf(ushort graphic)
        {
            if (_footings.TryGetValue(graphic, out Footing footing))
            {
                return footing;
            }

            if (Static(graphic).Material is TileMaterial.Stone or TileMaterial.Wood && _data.TryGetStatic(graphic, out string name, out TileFlag flags, out byte height)
                && (flags & (TileFlag.Background | TileFlag.Foliage)) == 0 && (flags & (TileFlag.Wall | TileFlag.Impassable | TileFlag.Surface)) != 0
                && name?.Contains("nodraw", StringComparison.OrdinalIgnoreCase) != true && _data.TryGetOpacity(graphic, out bool[] opaque, out int width, out int rows))
            {
                footing = Footing.Of(opaque, width, rows, height);
            }

            return _footings[graphic] = footing;
        }

        /// <summary>The name <see cref="Settings"/> give a static in place of its own; null for none.</summary>
        public string NameOf(ushort graphic) =>
            _staticOverrides.TryGetValue(graphic, out MaterialOverride o) && !string.IsNullOrWhiteSpace(o.Name) ? o.Name : null;

        private TileMaterial ResolveLand(ushort graphic, out MaterialSource source, out bool paving)
        {
            TileMaterial m = TileMaterial.None;
            source = MaterialSource.None;

            if (_data.TryGetLand(graphic, out string name, out TileFlag flags))
            {
                m = _rules.ClassifyLand(name, flags, _data.RadarColour(graphic), out source);
            }

            if (_landOverrides.TryGetValue(graphic, out MaterialOverride o) && MaterialNames.TryParse(o.Material, out TileMaterial forced))
            {
                m = forced;
                source = MaterialSource.Override;
            }

            paving = _rules.IsPaving(name, m);

            return m;
        }

        private StaticMaterial ResolveStatic(ushort graphic)
        {
            if (!_data.TryGetStatic(graphic, out string name, out TileFlag flags, out byte height))
            {
                return default;
            }

            name = NameOf(graphic) ?? name;
            TileMaterial material = _rules.ClassifyStatic(name, flags, _data.RadarColour(LANDS + graphic), out MaterialSource source);
            _staticOverrides.TryGetValue(graphic, out MaterialOverride o);

            if (o != null && MaterialNames.TryParse(o.Material, out TileMaterial forced))
            {
                material = forced;
                source = MaterialSource.Override;
            }

            // How it stops light: wall pieces by the edge their art stands on, trees and bushes
            // across their whole tile, nothing else.
            LightBlock block = LightBlock.None;
            WallEdge edge = WallEdge.None;
            bool wallLike = (flags & (TileFlag.Wall | TileFlag.Door | TileFlag.Window)) != 0;
            WallEdge artEdge = WallEdge.None;
            bool post = false;
            WallEdge back = WallEdge.None;

            if (wallLike || string.Equals(o?.Block, "edge", StringComparison.OrdinalIgnoreCase))
            {
                if (_data.TryGetOpacity(graphic, out bool[] opaque, out int w, out int h))
                {
                    edge = WallPlacement.Classify(opaque, w, h, height);
                    artEdge = WallPlacement.ArtEdge(opaque, w, h, height);
                    back = height <= LOW_PIECE && material == TileMaterial.Stone && (flags & (TileFlag.Wall | TileFlag.Door | TileFlag.Window)) == TileFlag.Wall ? WallPlacement.BackEdge(opaque, w, h, height) : WallEdge.None;
                    post = (flags & (TileFlag.Wall | TileFlag.Door | TileFlag.Window)) == TileFlag.Wall && WallPlacement.IsPost(opaque, w, h);
                }

                block = edge != WallEdge.None ? LightBlock.Edge : LightBlock.None;
            }
            else if (material == TileMaterial.Foliage && height >= _rules.FoliageMinHeight)
            {
                block = LightBlock.Centre;
            }

            // A foundation's blocks to stand on, some drawn just like its walls: seen from in front they are
            // walls, though they stop no light. As ground, their faces would be rained and snowed on.
            if (!wallLike && height > 2 && (flags & (TileFlag.Surface | TileFlag.Roof)) == TileFlag.Surface && MaterialRules.IsWallByName(name)
                && _data.TryGetOpacity(graphic, out bool[] face, out int faceWidth, out int faceHeight))
            {
                artEdge = WallPlacement.Classify(face, faceWidth, faceHeight, height);
            }

            if (o?.Block != null)
            {
                if (string.Equals(o.Block, "none", StringComparison.OrdinalIgnoreCase))
                {
                    block = LightBlock.None;
                }
                else if (string.Equals(o.Block, "centre", StringComparison.OrdinalIgnoreCase) || string.Equals(o.Block, "center", StringComparison.OrdinalIgnoreCase))
                {
                    block = LightBlock.Centre;
                }
            }

            float light = 1f;

            if (block == LightBlock.Edge)
            {
                if (_rules.TryOpenWall(name, out float open))
                {
                    light = open;
                }
                else if ((flags & TileFlag.Window) != 0)
                {
                    light = _rules.Light(TileMaterial.Glass);
                }
                else
                {
                    // A wall stops light unless a rule says otherwise, even one named after a
                    // material that lets light through ("jungle wall" reads as grass).
                    light = _rules.Light(material);
                    light = light >= 1f ? 0f : light;
                }
            }
            else if (block == LightBlock.Centre)
            {
                light = _rules.Light(material);
            }

            if (o?.Light != null)
            {
                light = Math.Clamp(o.Light.Value, 0f, 1f);
            }

            // An override saying it stops nothing, or stops its whole tile, is not on an edge.
            if (block != LightBlock.Edge && o?.Block != null)
            {
                artEdge = WallEdge.None;
            }

            // A window in a wall lets light through its opening, not under its sill. Doors with a
            // window, and low pieces, are left as they are.
            (int sill, int head) = (0, 0);

            bool window = (flags & TileFlag.Window) != 0 || material == TileMaterial.Glass && source == MaterialSource.ObjectWord;

            if (block == LightBlock.Edge && window && (flags & TileFlag.Door) == 0 && height >= WINDOW_WALL && light > 0f && light < 1f
                && _data.TryGetOpacity(graphic, out bool[] wall, out int wallWidth, out int wallHeight))
            {
                (sill, head) = WallPlacement.Opening(wall, wallWidth, wallHeight, height);
            }

            // Flowers and such are scenery (background) without a height.
            bool stands = height <= STANDS_UNDER && (flags & (TileFlag.Background | TileFlag.Wall | TileFlag.Roof)) == TileFlag.Background
                && _data.TryGetOpacity(graphic, out bool[] art, out int artWidth, out int artHeight)
                && WallPlacement.Rising(art, artWidth, artHeight) > (material == TileMaterial.Foliage ? PLANT_RISES : THING_RISES);

            float warmth = _rules.Warmth(name, flags, out bool fire, out bool above);
            bool trunk = false;
            SnowHold snow = fire || _rules.KeepsNoSnow(graphic, name) ? SnowHold.None : _rules.IsTree(name, material) || material == TileMaterial.Foliage && MaterialRules.IsTreeLeaves(name, flags)
                ? MaterialRules.TreeSnow(name, flags, _data.Greenness(graphic), out trunk)
                : material == TileMaterial.Wood && _rules.KeepsLittleSnow(name) || material == TileMaterial.Metal && _rules.IsStreetLamp(name) ? SnowHold.Little
                : material == TileMaterial.Stone && _rules.IsStoneFurniture(name) ? SnowHold.Dusting : SnowHold.Deep;

            return new StaticMaterial(material, source, block, edge, light, artEdge, stands, sill, head, _rules.IsPaving(name, material), warmth, snow, post, _rules.IsStair(name, flags), above,
                _rules.IsStatue(graphic, name, out int looks), looks, material == TileMaterial.Stone && name != null && name.Contains("fountain", StringComparison.OrdinalIgnoreCase), back, trunk);
        }

        private static Dictionary<ushort, MaterialOverride> ParseOverrides(Dictionary<string, MaterialOverride> entries, string section)
        {
            var result = new Dictionary<ushort, MaterialOverride>();

            if (entries == null)
            {
                return result;
            }

            foreach (KeyValuePair<string, MaterialOverride> pair in entries)
            {
                if (pair.Value == null)
                {
                    continue;
                }

                if (pair.Value.Material != null && !MaterialNames.TryParse(pair.Value.Material, out _))
                {
                    Log.Warn($"materials: unknown material '{pair.Value.Material}' for {section} {pair.Key}");
                }

                var entry = new ShapeEntry { Graphics = new List<string> { pair.Key } };
                bool any = false;

                foreach (ushort g in entry.EnumerateGraphics())
                {
                    result[g] = pair.Value;
                    any = true;
                }

                if (!any)
                {
                    Log.Warn($"materials: '{pair.Key}' in {section} is not a graphic or range");
                }
            }

            return result;
        }

        /// <summary>Tiledata, radar colours and art of the loaded client files.</summary>
        internal sealed class ClientTileArtData : ITileArtData
        {
            public bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height)
            {
                StaticTiles[] data = Client.Game?.UO?.FileManager?.TileData?.StaticData;

                if (data == null || graphic >= data.Length)
                {
                    name = null;
                    flags = 0;
                    height = 0;

                    return false;
                }

                ref StaticTiles t = ref data[graphic];
                name = t.Name;
                flags = t.Flags;
                height = t.Height;

                return true;
            }

            public bool TryGetLand(ushort graphic, out string name, out TileFlag flags)
            {
                LandTiles[] data = Client.Game?.UO?.FileManager?.TileData?.LandData;

                if (data == null || graphic >= data.Length)
                {
                    name = null;
                    flags = 0;

                    return false;
                }

                name = data[graphic].Name;
                flags = data[graphic].Flags;

                return true;
            }

            public ushort RadarColour(int index)
            {
                return Client.Game?.UO?.FileManager?.Hues?.GetRadarColorData(index) ?? 0;
            }

            public float Greenness(ushort graphic)
            {
                if (Client.Game?.UO?.FileManager?.Arts == null)
                {
                    return 0f;
                }

                int all = 0, green = 0;

                foreach (uint pixel in Client.Game.UO.FileManager.Arts.GetArt((uint)graphic + 0x4000).Pixels)
                {
                    if (pixel == 0)
                    {
                        continue;
                    }

                    uint r = pixel & 0xFF, g = (pixel >> 8) & 0xFF, b = (pixel >> 16) & 0xFF;
                    all++;
                    green += g > r && g >= b ? 1 : 0;
                }

                return all == 0 ? 0f : green / (float)all;
            }

            public bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height)
            {
                opaque = null;
                width = height = 0;

                if (Client.Game?.UO?.FileManager?.Arts == null)
                {
                    return false;
                }

                var art = Client.Game.UO.FileManager.Arts.GetArt((uint)graphic + 0x4000);

                if (art.Pixels.IsEmpty || art.Width <= 0 || art.Height <= 0)
                {
                    return false;
                }

                width = art.Width;
                height = art.Height;
                opaque = new bool[width * height];

                for (int i = 0; i < opaque.Length; i++)
                {
                    opaque[i] = art.Pixels[i] != 0;
                }

                return true;
            }
        }
    }
}
