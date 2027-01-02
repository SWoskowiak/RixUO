// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// Data/Materials/materials.json: what each graphic is made of and how much light passes
    /// through it. Reloaded when the file changes.
    /// </summary>
    internal sealed class MaterialSettings
    {
        /// <summary>Per material, keyed by its name ("stone", "glass").</summary>
        public Dictionary<string, MaterialProperties> Materials { get; set; } = new Dictionary<string, MaterialProperties>();

        /// <summary>Words saying what a thing is made of. Checked first, in order; the first match wins.</summary>
        public List<WordRule> MaterialWords { get; set; } = new List<WordRule>();

        /// <summary>Words saying what kind of thing it is. Checked when no material word matched.</summary>
        public List<WordRule> ObjectWords { get; set; } = new List<WordRule>();

        /// <summary>Wall pieces that let some light through whatever they are made of (lattices, fences).</summary>
        public List<OpenWallRule> OpenWalls { get; set; } = new List<OpenWallRule>();

        /// <summary>Stone floors laid smooth, by words of their names: wet, the edges of their slabs shine less than cobbles do.</summary>
        public List<string> PavingWords { get; set; } = new List<string>
        {
            "tile", "tiles", "floortile", "marble", "flagstone*", "paver*", "slate", "sandstone", "sand stone", "brick*"
        };

        /// <summary>Trees, by words of their names: snow lies on their leaves, not on their trunks and branches.</summary>
        public List<string> TreeWords { get; set; } = new List<string>
        {
            "tree", "trees", "pine", "palm", "yucca", "sapling*", "trunk*", "stump*", "branch*"
        };

        /// <summary>Things with only a little snow on them however much falls, by words of their names.</summary>
        public List<string> LittleSnowWords { get; set; } = new List<string> { "fallen log", "sunken log" };

        /// <summary>Words in the names of street lamps: of metal, they have caps of snow on top.</summary>
        public List<string> StreetLampWords { get; set; } = new List<string> { "lamp post" };

        /// <summary>Words in the names of stairs: patches of snow lie on them, however much falls, for their steps to be seen.</summary>
        public List<string> StairWords { get; set; } = new List<string> { "stair", "stairs", "step", "steps", "ramp" };

        /// <summary>Words in the names of things no snow lies on.</summary>
        public List<string> NoSnowWords { get; set; } = new List<string> { "lily", "lilies", "lilypad*", "lilly pad*" };

        /// <summary>More things no snow lies on, as graphics and ranges: the symbols of the eight virtues, stone buttresses and the bubbles in swamps.</summary>
        public List<string> NoSnowGraphics { get; set; } = new List<string> { "0x149F-0x14D6", "0x150A-0x1511", "0x00D2-0x00D3", "0x320D-0x324A" };

        /// <summary>Words in the names of stone things only dusted with snow, as furniture is; other stones are snowed under.</summary>
        public List<string> StoneFurnitureWords { get; set; } = new List<string> { "fountain*", "bench*", "table*", "chair*", "stool*", "throne*", "altar*", "pedestal*" };

        /// <summary>Walls, doors and trees stop the light of lamps and effects (per pixel, on the GPU).</summary>
        public bool WallsStopLight { get; set; } = true;

        /// <summary>Share of a light that still arrives behind trees, furniture or windows (light bouncing around), 0..1: softens shadows on dark nights. Solid walls stop all of it.</summary>
        public float ShadowFill { get; set; } = 0.25f;

        /// <summary>How wide a light is, in tiles: the edges of the shadows walls cast soften by as much. 0 is hard.</summary>
        public float ShadowSoftness { get; set; } = 0.6f;

        /// <summary>Trees and bushes at least this tall stop some light; lower plants none.</summary>
        public int FoliageMinHeight { get; set; } = 8;

        /// <summary>How long heavy rain takes to soak what it falls on, in seconds.</summary>
        public float SoakSeconds { get; set; } = 16f;

        /// <summary>How long heavy snow takes to cover everything, in seconds.</summary>
        public float SnowSettleSeconds { get; set; } = 40f;

        /// <summary>How long all of that takes to melt once it has stopped, in seconds.</summary>
        public float SnowMeltSeconds { get; set; } = 60f;

        /// <summary>What is warm enough for no snow to stay around it. None lies on any of it, warm or not.</summary>
        public List<WarmRule> Warm { get; set; } = new List<WarmRule>
        {
            new WarmRule { Tiles = 3f, Words = new List<string> { "small forge" } },
            new WarmRule { Tiles = 4f, Words = new List<string> { "forge and bellows" } },
            new WarmRule { Tiles = 4f, Words = new List<string> { "forge" } },
            new WarmRule { Tiles = 2.5f, Words = new List<string> { "campfire", "fire pit" } },
            new WarmRule { Tiles = 1.5f, Words = new List<string> { "brazier", "embers", "field of fire" } },
            new WarmRule { Tiles = 2.5f, Lit = true, Words = new List<string> { "fireplace", "hearth", "oven", "stove" } },
            new WarmRule { Tiles = 0.6f, Lit = true, Above = true, Words = new List<string> { "wall torch" } },
            new WarmRule { Tiles = 0f, Words = new List<string> { "chimney", "door", "gate", "portcullis", "wall sconce", "torch holder", "wall carving", "wall cracks", "wall painting", "wall map", "sinkhole", "cave" } }
        };

        /// <summary>Where only a little snow lies on mountains, for the rock to be seen and mined.</summary>
        public MountainRule Mountains { get; set; } = new MountainRule();

        /// <summary>Statues: little snow lies on them, and more on their backs than their faces.</summary>
        public StatueRule Statues { get; set; } = new StatueRule();

        /// <summary>Where no snow lies on hills, for the edges of the land to be seen.</summary>
        public HillRule Hills { get; set; } = new HillRule();

        /// <summary>Roads people walk the snow thin on.</summary>
        public RoadRule Roads { get; set; } = new RoadRule();

        /// <summary>Fixes for single statics, keyed "0x0E77" or "0x0E77-0x0E7A".</summary>
        public Dictionary<string, MaterialOverride> Statics { get; set; } = new Dictionary<string, MaterialOverride>();

        /// <summary>Fixes for single land tiles, keyed like <see cref="Statics"/>.</summary>
        public Dictionary<string, MaterialOverride> Land { get; set; } = new Dictionary<string, MaterialOverride>();
    }

    internal sealed class MaterialProperties
    {
        /// <summary>Light passing through a wall piece, door or tree made of it: 0 none, 1 all.</summary>
        public float Light { get; set; }

        /// <summary>How it looks wet (see <see cref="WetLook"/>), and in how many seconds it dries; null for what the client has.</summary>
        public float? WetDarken { get; set; }
        public float? WetShine { get; set; }
        public float? WetSharp { get; set; }
        public float? DrySeconds { get; set; }

        /// <summary>"hard" or "soft" underfoot; null for what the client has.</summary>
        public string Ground { get; set; }
    }

    internal sealed class WordRule
    {
        public string Material { get; set; }

        /// <summary>Whole words or phrases of the tiledata name; "barrel*" matches any word starting "barrel".</summary>
        public List<string> Words { get; set; } = new List<string>();
    }

    internal sealed class OpenWallRule
    {
        public float Light { get; set; } = 0.5f;

        public List<string> Words { get; set; } = new List<string>();
    }

    internal sealed class MountainRule
    {
        /// <summary>Land that is mountain, by words of its name.</summary>
        public List<string> Words { get; set; } = new List<string> { "rock" };

        /// <summary>Land drawn half rock, half something else, as graphics and ranges: with rock beside it, it is the edge of a mountain.</summary>
        public List<string> Edges { get; set; } = new List<string>
        {
            "0x00DC-0x00E3", "0x00EC-0x00F3", "0x00FC-0x0103", "0x010C-0x010F", "0x0114-0x0117", "0x011E-0x0121", "0x0126-0x0129",
            "0x0141-0x0144", "0x0231-0x0243", "0x06D2-0x06D9", "0x06F3-0x06FA", "0x0709-0x070C", "0x0715-0x071C", "0x0727-0x072A", "0x0733-0x073A",
            "0x0745-0x0748", "0x0751-0x0758", "0x07BD-0x07D4"
        };

        /// <summary>The mouths of caves and dungeons, as graphics and ranges: rock round a black hole, the hole, and cave floors. No snow lies on them.</summary>
        public List<string> Openings { get; set; } = new List<string>
        {
            "0x01AE", "0x01D3-0x01DB", "0x0244", "0x0245-0x026D", "0x07EC-0x07F1", "0x0834-0x0839", "0x30E7-0x310A"
        };

        /// <summary>This many tiles in from where the rock starts, on any side, mountains stay bare of snow but for a few flecks: they are mined there.</summary>
        public float Foot { get; set; } = 2f;

        /// <summary>How far up the slope where a mountain begins the snow on the ground beside it reaches, as a share of the way: 0.2 for a fifth.</summary>
        public float Climb { get; set; } = 0.2f;

        /// <summary>Up to this high over their foot (z) mountains stay bare of snow.</summary>
        public float Bare { get; set; } = 14f;

        /// <summary>From this high over it on they are white all over.</summary>
        public float White { get; set; } = 48f;

        /// <summary>How far (tiles) snow rounds off their peaks as it gets deeper; 0 for not at all.</summary>
        public float Smooth { get; set; } = 1f;
    }

    internal sealed class StatueRule
    {
        /// <summary>By words of their names.</summary>
        public List<string> Words { get; set; } = new List<string> { "statue", "statues", "bust" };

        /// <summary>Those that look to the left and to the right on screen, as graphics and ranges: these are statues whatever their names.</summary>
        public List<string> LookLeft { get; set; } = new List<string>
        {
            "0x139A", "0x1226", "0x139C", "0x129F-0x12A4", "0x12AE-0x12B0", "0x12D6-0x12D7", "0x12D9", "0x2A9F-0x2AA0",
            "0x2D0E", "0x2D11", "0x2D13", "0x306C-0x306E", "0x35F8", "0x35FD", "0x364B"
        };

        public List<string> LookRight { get; set; } = new List<string>
        {
            "0x1224", "0x139B", "0x207C", "0x1227", "0x139E-0x13A3", "0x12D8", "0x2D0F", "0x2D10",
            "0x2D12", "0x3074-0x3076", "0x35F9", "0x35FC", "0x369B"
        };
    }

    internal sealed class HillRule
    {
        /// <summary>Land drawn as the face of a bank or dune, as graphics and ranges.</summary>
        public List<string> Faces { get; set; } = new List<string>
        {
            "0x001A-0x0032", "0x0044-0x004B", "0x008D-0x00A7", "0x01B9-0x01D1",
            "0x02E5-0x030A", "0x0777-0x0791", "0x098C-0x09BF"
        };

        /// <summary>At this angle and steeper, in degrees, no snow lies on their earth or sand.</summary>
        public float Steep { get; set; } = 27f;
    }

    internal sealed class RoadRule
    {
        /// <summary>Land that is a dirt road with its edges, as graphics and ranges: worn bare in the middle.</summary>
        public List<string> Dirt { get; set; } = new List<string>
        {
            "0x0071-0x008C", "0x014C-0x014F", "0x0169-0x0174", "0x01DC-0x01E7", "0x01EC-0x01EF", "0x0272-0x0275",
            "0x027E-0x0281", "0x02D0-0x02D7", "0x030B-0x031F", "0x032C-0x032F", "0x033D-0x0340", "0x0345-0x034C",
            "0x0355-0x0358", "0x0367-0x036E", "0x0377-0x037A", "0x038D-0x0390", "0x0395-0x039C", "0x03A5-0x03A8",
            "0x0547-0x054E", "0x0553-0x0556", "0x0597-0x059E", "0x0623-0x063A"
        };

        /// <summary>Land that is a cobbled street with its edges: the snow on it is packed thin.</summary>
        public List<string> Cobbles { get; set; } = new List<string> { "0x03E9-0x0405", "0x0685-0x0688", "0x068D-0x0694", "0x069D-0x06A0" };

        /// <summary>Statics that are the wooden deck of a bridge or a dock: packed thin as on cobbles, where nothing is over them.</summary>
        public List<string> Planks { get; set; } = new List<string> { "0x04A1-0x04E1", "0x07C9-0x07D0" };
    }

    internal sealed class WarmRule
    {
        /// <summary>How many tiles around it snow melts, less and less further out.</summary>
        public float Tiles { get; set; } = 2f;

        /// <summary>Only those that shine (by their tiledata flag) are warm: the others are out.</summary>
        public bool Lit { get; set; }

        /// <summary>It melts only on what is over it, such as the edge of a roof, and not on the ground under it.</summary>
        public bool Above { get; set; }

        public List<string> Words { get; set; } = new List<string>();
    }

    internal sealed class MaterialOverride
    {
        public string Material { get; set; }

        /// <summary>
        /// What to call it, on screen and for the words of the rules, in place of its name in the client's files; null
        /// keeps that. Statics only. The server is told nothing of it.
        /// </summary>
        public string Name { get; set; }

        /// <summary>Light passing through it; null keeps what the rules give.</summary>
        public float? Light { get; set; }

        /// <summary>"edge" (a wall on its tile's front edge), "centre" (blocks its whole tile), "none"; null keeps what the art gives.</summary>
        public string Block { get; set; }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(MaterialSettings))]
    internal sealed partial class MaterialsJsonContext : JsonSerializerContext
    {
    }
}
