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

        /// <summary>Walls, doors and trees stop the light of lamps and effects (per pixel, on the GPU).</summary>
        public bool WallsStopLight { get; set; } = true;

        /// <summary>Share of a light that still arrives behind trees, furniture or windows (light bouncing around), 0..1: softens shadows on dark nights. Solid walls stop all of it.</summary>
        public float ShadowFill { get; set; } = 0.25f;

        /// <summary>How wide a light is, in tiles: the edges of the shadows walls cast soften by as much. 0 is hard.</summary>
        public float ShadowSoftness { get; set; } = 0.6f;

        /// <summary>Trees and bushes at least this tall stop some light; lower plants none.</summary>
        public int FoliageMinHeight { get; set; } = 8;

        /// <summary>Fixes for single statics, keyed "0x0E77" or "0x0E77-0x0E7A".</summary>
        public Dictionary<string, MaterialOverride> Statics { get; set; } = new Dictionary<string, MaterialOverride>();

        /// <summary>Fixes for single land tiles, keyed like <see cref="Statics"/>.</summary>
        public Dictionary<string, MaterialOverride> Land { get; set; } = new Dictionary<string, MaterialOverride>();
    }

    internal sealed class MaterialProperties
    {
        /// <summary>Light passing through a wall piece, door or tree made of it: 0 none, 1 all.</summary>
        public float Light { get; set; }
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

    internal sealed class MaterialOverride
    {
        public string Material { get; set; }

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
