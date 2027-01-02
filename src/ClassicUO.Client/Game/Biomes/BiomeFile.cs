// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Biomes
{
    // Data/Weather/biomes.json, as the biome editor (tools/biome-editor) writes it.

    internal sealed class BiomeFile
    {
        public long Seed { get; set; }

        /// <summary>When the rolls begin (UTC). Everybody counts from here.</summary>
        public string Start { get; set; }

        /// <summary>Minutes between rolls.</summary>
        public double RollMinutes { get; set; } = 1;

        public BiomeMapFile Map { get; set; }
        public List<BiomeRules> Biomes { get; set; }
    }

    internal sealed class BiomeMapFile
    {
        /// <summary>Tiles along one side of a square.</summary>
        public int Cell { get; set; } = 64;

        public int Width { get; set; }
        public int Height { get; set; }

        /// <summary>One character per square: a biome's key, or "." for no weather.</summary>
        public List<string> Rows { get; set; }

        /// <summary>Tiles along one side of a square of <see cref="Waters"/>, which can be smaller than the map's. 0 or left out: as large.</summary>
        public int WaterCell { get; set; }

        /// <summary>
        /// What the water in each square is, where that is not left to its size: "P" a pond, "L" a lake, "C" a coast, "O" the
        /// ocean, "0" to "7" a river that flows north, northeast and so on clockwise, "." for none of them. The end of a row can be missing, for none there, and so can the whole of it.
        /// </summary>
        public List<string> Waters { get; set; }
    }

    internal sealed class BiomeRules
    {
        public string Id { get; set; }

        /// <summary>The character that stands for this biome in the map's rows.</summary>
        public string Key { get; set; }

        /// <summary>Minutes it stays clear before weather can start.</summary>
        public double MinClear { get; set; }

        /// <summary>Once that has passed: chance in % on every roll that weather starts.</summary>
        public double WeatherChance { get; set; }

        /// <summary>Minutes weather lasts before it can clear up.</summary>
        public double MinWeather { get; set; }

        /// <summary>Once that has passed: chance in % on every roll that it clears up.</summary>
        public double ClearChance { get; set; }

        /// <summary>How likely each kind is when weather starts, relative to each other.</summary>
        public Dictionary<string, double> Weather { get; set; }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(BiomeFile))]
    internal sealed partial class BiomeJsonContext : JsonSerializerContext
    {
    }
}
