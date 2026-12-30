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
            "tree", "trees", "palm", "yucca", "sapling*", "trunk*", "stump*", "branch*"
        };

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
            new WarmRule { Tiles = 0.6f, Lit = true, Words = new List<string> { "wall torch" } },
            new WarmRule { Tiles = 0f, Words = new List<string> { "chimney", "door", "gate", "portcullis", "wall sconce", "torch holder", "wall carving", "wall cracks", "wall painting", "wall map", "sinkhole", "cave" } }
        };

        /// <summary>Where only a little snow lies on mountains, for the rock to be seen and mined.</summary>
        public MountainRule Mountains { get; set; } = new MountainRule();

        /// <summary>Where no snow lies on hills, for the edges of the land to be seen.</summary>
        public HillRule Hills { get; set; } = new HillRule();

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
            "0x0141-0x0144", "0x06D2-0x06D9", "0x06F3-0x06FA", "0x0709-0x070C", "0x0715-0x071C", "0x0727-0x072A", "0x0733-0x073A",
            "0x0745-0x0748", "0x0751-0x0758"
        };

        /// <summary>The mouths of caves and dungeons, as graphics and ranges: rock round a black hole, the hole, and cave floors. No snow lies on them.</summary>
        public List<string> Openings { get; set; } = new List<string>
        {
            "0x01AE", "0x01D3-0x01DB", "0x0244", "0x0245-0x026D", "0x07EC-0x07F1", "0x0834-0x0839", "0x30E7-0x310A"
        };

        /// <summary>How many tiles in from other land a little snow lies at most.</summary>
        public int FootTiles { get; set; } = 2;

        /// <summary>At this angle and steeper, in degrees, a little lies at most, wherever on the mountain it is.</summary>
        public float Steep { get; set; } = 65f;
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
        public float Steep { get; set; } = 15f;
    }

    internal sealed class WarmRule
    {
        /// <summary>How many tiles around it snow melts, less and less further out.</summary>
        public float Tiles { get; set; } = 2f;

        /// <summary>Only those that shine (by their tiledata flag) are warm: the others are out.</summary>
        public bool Lit { get; set; }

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
