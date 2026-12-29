// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Text.Json.Serialization;

namespace ClassicUO.Game.Audio
{
    /// <summary>Tuning for the rain ambience, read from Data/Sounds/rain-ambience.json (reloaded while it plays).</summary>
    internal sealed class RainAmbienceSettings
    {
        /// <summary>The recording, relative to the sounds folder: 16-bit stereo MP3.</summary>
        public string File { get; set; } = "rain-ambience.mp3";

        /// <summary>Makeup gain for the recording, which is quiet (peaks at about -14.7 dBFS); about 5 is the most before it clips.</summary>
        public float Gain { get; set; } = 1.75f;

        /// <summary>Loudness of the lightest rain, 0..1.</summary>
        public float LightVolume { get; set; } = 0.3f;

        /// <summary>Loudness of the heaviest rain and of storms, 0..1.</summary>
        public float HeavyVolume { get; set; } = 0.8f;

        /// <summary>Loudness indoors, as a share of the outdoor loudness.</summary>
        public float IndoorVolume { get; set; } = 0.75f;

        /// <summary>Indoors the rain is low-passed at this frequency: lower is more muffled.</summary>
        public float IndoorCutoffHz { get; set; } = 1500f;

        /// <summary>Time to go between the outdoor and the indoor sound.</summary>
        public float IndoorSeconds { get; set; } = 0.35f;

        /// <summary>Fade in when rain starts.</summary>
        public float FadeInSeconds { get; set; } = 3f;

        /// <summary>Fade out when rain stops.</summary>
        public float FadeOutSeconds { get; set; } = 4f;

        /// <summary>Time to settle at a new loudness when the rain gets lighter or heavier.</summary>
        public float LevelSeconds { get; set; } = 2f;

        /// <summary>Crossfade where the recording loops.</summary>
        public float LoopCrossfadeSeconds { get; set; } = 3f;

        /// <summary>Loudness for an amount of rain, 0..1 (see <see cref="RainAmount"/>): none at 0, light to heavy above.</summary>
        public float VolumeFor(float amount)
        {
            if (amount <= 0f)
            {
                return 0f;
            }

            float t = Math.Clamp(amount, 0f, 1f);

            return Math.Max(0f, LightVolume + (HeavyVolume - LightVolume) * t);
        }
    }

    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(RainAmbienceSettings))]
    internal sealed partial class AudioJsonContext : JsonSerializerContext
    {
    }
}
