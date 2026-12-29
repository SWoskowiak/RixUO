// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;

namespace ClassicUO.Game
{
    /// <summary>
    /// Client-side time-of-day preview: maps an hour to a UO light level so the world can be
    /// viewed at any time of day without the server. Used by the Video options slider.
    /// </summary>
    internal static class TimeOfDayLight
    {
        /// <summary>Darkest level reached at night; the RunUO/ServUO default night level.</summary>
        public const int NIGHT_LEVEL = 26;

        /// <summary>Slider resolution: 15-minute steps.</summary>
        public const int STEPS_PER_HOUR = 4;
        public const int MAX_STEP = 24 * STEPS_PER_HOUR - 1;

        private const float DAWN_START = 5f, DAWN_END = 7f;
        private const float DUSK_START = 19f, DUSK_END = 21f;

        /// <summary>UO light level for an hour of the day: 0 is full daylight, higher is darker.</summary>
        public static int LevelAt(float hours)
        {
            float h = Wrap(hours);
            float daylight;

            if (h < DAWN_START || h >= DUSK_END)
            {
                daylight = 0f;
            }
            else if (h < DAWN_END)
            {
                daylight = SmoothStep((h - DAWN_START) / (DAWN_END - DAWN_START));
            }
            else if (h < DUSK_START)
            {
                daylight = 1f;
            }
            else
            {
                daylight = 1f - SmoothStep((h - DUSK_START) / (DUSK_END - DUSK_START));
            }

            return (int)MathF.Round(NIGHT_LEVEL * (1f - daylight));
        }

        public static string Format(float hours)
        {
            float h = Wrap(hours);
            int whole = (int)h;
            int minutes = (int)MathF.Round((h - whole) * 60f);

            if (minutes == 60)
            {
                whole = (whole + 1) % 24;
                minutes = 0;
            }

            return $"{whole:00}:{minutes:00}";
        }

        public static float HoursFromStep(int step) => Math.Clamp(step, 0, MAX_STEP) / (float)STEPS_PER_HOUR;

        public static int StepFromHours(float hours) => Math.Clamp((int)MathF.Round(Wrap(hours) * STEPS_PER_HOUR), 0, MAX_STEP);

        /// <summary>Applies the profile's preview setting to the world (or removes the preview).</summary>
        public static void Apply(World world, Profile profile)
        {
            if (world == null)
            {
                return;
            }

            world.Light.TimeOfDayLevel = profile != null && profile.UseTimeOfDay ? LevelAt(profile.TimeOfDay) : -1;
        }

        private static float Wrap(float hours)
        {
            float h = hours % 24f;

            return h < 0f ? h + 24f : h;
        }

        private static float SmoothStep(float t)
        {
            t = Math.Clamp(t, 0f, 1f);

            return t * t * (3f - 2f * t);
        }
    }
}
