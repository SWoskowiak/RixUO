// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// The light the sky gives the whole world: the hour's by day, pale moonlight over what is left of
    /// it at night, and less of either under rain (snow takes none). Tuned in the "world" section of
    /// shape-lighting.json.
    /// </summary>
    internal static class SkyAmbient
    {
        /// <summary>How fast clouds gather or clear, in <see cref="WeatherCover"/> steps a second.</summary>
        private const float COVER_SPEED = 0.4f;

        /// <summary>The range of the options' strength of sun and moon.</summary>
        public const float MIN_STRENGTH = 0.1f, MAX_STRENGTH = 2f;

        /// <summary>At less than this strength lamps are lit by day too: it is as dark as dusk.</summary>
        public const float LAMPS_BELOW = 0.75f;

        /// <summary>
        /// How strong the options make the light of the sky: 1 as the hour has it. Day and night have a
        /// strength each, and dawn and dusk (<paramref name="daylight"/> between 0 and 1) go from one to the other.
        /// </summary>
        public static float Strength(Profile profile, float daylight)
        {
            if (profile == null || !profile.DynamicLighting)
            {
                return 1f;
            }

            return MathHelper.Lerp(InRange(profile.NighttimeIllumination), InRange(profile.DaytimeIllumination), Math.Clamp(daylight, 0f, 1f));
        }

        private static float InRange(float strength) => float.IsFinite(strength) ? Math.Clamp(strength, MIN_STRENGTH, MAX_STRENGTH) : 1f;

        /// <summary>Moves <paramref name="cover"/> (0 clear, 1 light, 2 heavy, or between) toward the weather there is now.</summary>
        public static float Ease(float cover, WeatherCover weather, float seconds)
        {
            float step = Math.Max(0f, seconds) * COVER_SPEED;

            return cover + Math.Clamp((float)weather - cover, -step, step);
        }

        /// <summary>Share of the light that rain keeps off, by its own amounts for day and night. <paramref name="cover"/> is of rain alone.</summary>
        public static float Cut(WorldLightSettings s, float daylight, float cover)
        {
            if (!s.WeatherLight)
            {
                return 0f;
            }

            return Math.Clamp(MathHelper.Lerp(By(cover, s.MoonCutLight, s.MoonCutHeavy), By(cover, s.SunCutLight, s.SunCutHeavy), daylight), 0f, 1f);
        }

        private static float By(float cover, float light, float heavy) => cover <= 1f ? light * Math.Max(0f, cover) : MathHelper.Lerp(light, heavy, Math.Min(1f, cover - 1f));

        /// <summary>How much fainter weather makes the shadows of the sun and moon: clouds spread their light, which falls from all over the sky.</summary>
        public static float ShadowCut(WorldLightSettings s, float cover) => s.WeatherLight ? Math.Clamp(By(cover, s.ShadowCutLight, s.ShadowCutHeavy), 0f, 1f) : 0f;

        // How much wider the soft edge of a shadow gets as it fades out under clouds.
        private const float CLOUD_BLUR = 2.5f;

        /// <summary>How soft the edges of those shadows are, in pixels of the shadow map: more under clouds.</summary>
        public static float ShadowSoftness(WorldLightSettings s, float cover) => Math.Clamp(s.SunSoftness, 0f, 4f) * (1f + CLOUD_BLUR * ShadowCut(s, cover));

        /// <summary>
        /// The light everywhere while it is not full day. <paramref name="level"/> is the hour's own (1 full
        /// day), <paramref name="daylight"/> 0 at night to 1 by day. <paramref name="personal"/>, what the
        /// character sees by (night sight), is no light of the sky: weather takes none of it,
        /// and neither does <paramref name="strength"/>, the options' for sun and moon.
        /// </summary>
        public static Vector3 At(WorldLightSettings s, float level, float personal, float daylight, float cover, float strength = 1f)
        {
            float night = s.Moonlight ? 1f - Math.Clamp(daylight, 0f, 1f) : 0f;
            Vector3 colour = Vector3.Lerp(Vector3.One, new Vector3(s.MoonRed, s.MoonGreen, s.MoonBlue), night);
            Vector3 sky = colour * (Math.Max(0f, level) + Math.Max(0f, s.MoonLevel) * night) * (1f - Cut(s, daylight, cover)) * strength;

            return Vector3.Max(sky, new Vector3(Math.Max(0f, personal)));
        }

        /// <summary>
        /// The light everywhere when the world is drawn fully lit: by day, or by night sight, of which
        /// weather takes nothing (<paramref name="daylight"/> 0). A day turned down by
        /// <paramref name="strength"/> is no darker than what the character sees by, <paramref name="personal"/>.
        /// </summary>
        public static Vector3 FullDay(WorldLightSettings s, float daylight, float cover, float strength = 1f, float personal = 0f)
        {
            daylight = Math.Clamp(daylight, 0f, 1f);
            float level = 1f - Cut(s, 1f, cover) * daylight;

            return new Vector3(Math.Max(level * MathHelper.Lerp(1f, strength, daylight), Math.Min(level, personal)));
        }
    }
}
