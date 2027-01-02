// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text.Json;
using ClassicUO.Game.Particles;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Biomes
{
    /// <summary>
    /// The weather where you are, from the biomes painted in Data/Weather/biomes.json. The file is
    /// read again when it changes, so the biome editor's changes show in the running game.
    /// </summary>
    internal sealed class BiomeWeather
    {
        public const string DIRECTORY_ENV = "RIXUO_WEATHER_DIR";
        public const string FILE_NAME = "biomes.json";

        private const float FILE_CHECK_SECONDS = 1f;

        /// <summary>The painted map is Britannia with the Lost Lands: Felucca and Trammel.</summary>
        private const int LAST_PAINTED_MAP = 1;

        // The corner of the painted maps that holds every dungeon: east of Britannia and north of the Lost Lands.
        private const int DUNGEONS_X = 5120, DUNGEONS_Y = 2304;

        // You stay in an area until you are this many tiles out of it, so walking along a border
        // does not turn the rain on and off.
        private const int BORDER = 4;

        private readonly string _directory;
        private BiomeMap _map;
        private DateTime _fileTime;
        private float _sinceCheck = FILE_CHECK_SECONDS;
        private int _area = BiomeMap.NO_AREA;
        private bool _placed;

        public BiomeWeather(string directory = null)
        {
            _directory = directory ?? ResolveDirectory();
        }

        public static string ResolveDirectory()
        {
            string fromEnv = Environment.GetEnvironmentVariable(DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return Path.GetFullPath(fromEnv);
            }

            // In development the particles' folder points into the repo; its sibling holds the biomes.
            string particles = Environment.GetEnvironmentVariable(ParticleLibrary.DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(particles))
            {
                string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(particles).TrimEnd('\\', '/')) ?? "", "Weather");

                if (Directory.Exists(sibling))
                {
                    return sibling;
                }
            }

            return Path.Combine(AppContext.BaseDirectory, "Data", "Weather");
        }

        /// <summary>Reads the file if it changed. A broken one is reported and the last good one kept.</summary>
        public void Update(float dt)
        {
            _sinceCheck += dt;

            if (_sinceCheck < FILE_CHECK_SECONDS)
            {
                return;
            }

            _sinceCheck = 0f;
            string path = Path.Combine(_directory, FILE_NAME);

            try
            {
                DateTime time = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;

                if (time == _fileTime)
                {
                    return;
                }

                _map = time == default ? null : new BiomeMap(JsonSerializer.Deserialize(File.ReadAllText(path), BiomeJsonContext.Default.BiomeFile));
                _fileTime = time;
                _placed = false;
            }
            catch (IOException ex)
            {
                Log.Warn($"{FILE_NAME}: {ex.Message}"); // being written: tried again at the next check
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                _fileTime = File.GetLastWriteTimeUtc(path);
                Log.Warn($"{FILE_NAME}: {ex.Message}");
            }
        }

        /// <summary>Whether a place is in a dungeon, where there is no sky and no weather of any kind.</summary>
        public static bool IsUnderground(int map, int x, int y) => map >= 0 && map <= LAST_PAINTED_MAP && x >= DUNGEONS_X && y < DUNGEONS_Y;

        /// <summary>The biomes painted on a facet, or null.</summary>
        public BiomeMap On(int map) => map < 0 || map > LAST_PAINTED_MAP ? null : _map;

        /// <summary>
        /// The weather at a place and moment (UTC); <paramref name="kind"/> is null when it is clear.
        /// False where no biomes are painted at all: on other facets, or without the file.
        /// </summary>
        public bool TryGet(int map, int x, int y, DateTime utc, out BiomeWeatherKind? kind)
        {
            kind = null;

            if (On(map) == null)
            {
                _placed = false;

                return false;
            }

            int area = _map.AreaAt(x, y);

            if (!_placed || area != _area && !_map.IsNear(_area, x, y, BORDER))
            {
                _area = area;
                _placed = true;
            }

            kind = _map.WeatherOf(_area, utc);

            return true;
        }

        /// <summary>The same weather as a server would send it: its type and density.</summary>
        public static (WeatherType type, byte count) ToPacket(BiomeWeatherKind kind, int heavyAt)
        {
            byte light = (byte)Math.Clamp(heavyAt - 1, 1, ParticleWeather.MAX_DENSITY);

            return kind switch
            {
                BiomeWeatherKind.RainLight => (WeatherType.WT_RAIN, light),
                BiomeWeatherKind.RainHeavy => (WeatherType.WT_RAIN, ParticleWeather.MAX_DENSITY),
                BiomeWeatherKind.Storm => (WeatherType.WT_STORM_APPROACH, ParticleWeather.MAX_DENSITY),
                BiomeWeatherKind.SnowLight => (WeatherType.WT_SNOW, light),
                _ => (WeatherType.WT_SNOW, ParticleWeather.MAX_DENSITY)
            };
        }
    }
}
