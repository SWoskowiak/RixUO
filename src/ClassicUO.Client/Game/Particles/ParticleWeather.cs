// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.Biomes;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// The weather picked in the RixUO Graphics options. Stored in the profile as an int. 0 used to be the
    /// server's: profiles from then get the biomes, the default now, and keep a weather they had fixed.
    /// </summary>
    internal enum WeatherPreview
    {
        /// <summary>That of the biomes painted on the map (see ClassicUO.Game.Biomes).</summary>
        Biomes,
        None,
        RainLight,
        RainHeavy,
        SnowLight,
        SnowHeavy,

        /// <summary>Whatever the server sends.</summary>
        Server,

        /// <summary>The server's, with ClassicUO's lines and flakes (WeatherSystem, not a choice of the preview's own).</summary>
        Classic
    }

    /// <summary>How much the weather closes the sky.</summary>
    internal enum WeatherCover
    {
        None,
        Light,
        Heavy
    }

    /// <summary>
    /// Shows the weather with particle effects. Picks an effect from the editor's preview, the
    /// options' fixed weather or the weather of the server or the biomes, and keeps it running attached to the player.
    /// While it shows something the legacy line/flake weather is hidden; if the effect files
    /// are missing (or particles are off) the legacy weather draws as before.
    /// </summary>
    internal sealed class ParticleWeather
    {
        public const string RAIN_LIGHT = "weather_rain_light";
        public const string RAIN_HEAVY = "weather_rain_heavy";
        public const string SNOW_LIGHT = "weather_snow_light";
        public const string SNOW_HEAVY = "weather_snow_heavy";

        /// <summary>Highest density the server sends (the classic client's limit).</summary>
        public const int MAX_DENSITY = 70;

        private readonly ParticleSystem _particles;

        // The effects running: more than one where the weathers of two biomes meet.
        private readonly List<Falling> _falling = new List<Falling>();
        private WeatherBlend _blend;

        private sealed class Falling
        {
            public string Effect;
            public ParticleHandle Handle;
            public bool Wanted;

            // How much of it falls in each area of the blend, as a share of the most in any.
            public readonly float[] Share = new float[WeatherBlend.MOST];
            public Func<float, float, float> Where;
        }

        public ParticleWeather(ParticleSystem particles)
        {
            _particles = particles;
        }

        /// <summary>What the profile's weather options ask for.</summary>
        public static WeatherPreview Choice(Profile profile)
        {
            if (profile == null)
            {
                return WeatherPreview.Server;
            }

            return profile.RixUOWeatherOn ? (WeatherPreview)Math.Clamp(profile.WeatherPreview, 0, (int)WeatherPreview.Server) : WeatherPreview.Classic;
        }

        /// <summary>Effect played by the particle editor's ▶ Play; overrides everything until cleared.</summary>
        public string EditorEffect { get; set; }

        /// <summary>The effect currently showing the weather, the first of them if there are more, or null.</summary>
        public string Playing => _falling.Count > 0 ? _falling[0].Effect : null;

        /// <summary>
        /// Picks the effect to show. Returns null for no particle weather; <paramref name="hideLegacy"/>
        /// says whether the legacy weather should be hidden too (it is when particles take over, or
        /// when the preview asks for no weather). <paramref name="intensity"/> scales the effect's
        /// emission: the server's density for server weather, 1 for previews.
        /// </summary>
        public string Resolve(WeatherPreview preview, WeatherType? serverWeather, byte serverCount, int heavyAt, out bool hideLegacy, out float intensity)
        {
            string id;
            intensity = 1f;

            if (!string.IsNullOrEmpty(EditorEffect))
            {
                id = EditorEffect;
            }
            else
            {
                switch (preview)
                {
                    case WeatherPreview.None:
                        hideLegacy = true;

                        return null;

                    case WeatherPreview.Classic:
                        hideLegacy = false;

                        return null;

                    case WeatherPreview.RainLight: id = RAIN_LIGHT; break;
                    case WeatherPreview.RainHeavy: id = RAIN_HEAVY; break;
                    case WeatherPreview.SnowLight: id = SNOW_LIGHT; break;
                    case WeatherPreview.SnowHeavy: id = SNOW_HEAVY; break;

                    default:
                        id = FromServer(serverWeather, serverCount, heavyAt);
                        intensity = ServerIntensity(serverWeather, serverCount, heavyAt);

                        break;
                }

                // A preview hides the server's weather even if its effect file is missing.
                if (preview is not (WeatherPreview.Server or WeatherPreview.Biomes))
                {
                    hideLegacy = true;

                    return _particles.HasEffect(id) ? id : null;
                }
            }

            if (id == null || !_particles.HasEffect(id))
            {
                hideLegacy = false;

                return null;
            }

            hideLegacy = true;

            return id;
        }

        /// <summary>Server weather to effect: rain and snow by density, a fierce storm as heavy rain. Density 0 is none.</summary>
        public static string FromServer(WeatherType? weather, byte count, int heavyAt)
        {
            if (count == 0)
            {
                return null;
            }

            return weather switch
            {
                WeatherType.WT_RAIN => count >= heavyAt ? RAIN_HEAVY : RAIN_LIGHT,
                WeatherType.WT_STORM_APPROACH => RAIN_HEAVY,
                WeatherType.WT_SNOW => count >= heavyAt ? SNOW_HEAVY : SNOW_LIGHT,
                _ => null // "a storm is brewing" only rumbles
            };
        }

        /// <summary>
        /// How heavy the weather to be seen is: the editor's or the options' preview, or the server's, even
        /// where legacy lines and flakes stand in for missing effects. ClassicUO's own weather has none. <paramref name="snow"/>: it is snow, not rain.
        /// </summary>
        public WeatherCover Cover(WeatherPreview preview, WeatherType? serverWeather, byte serverCount, int heavyAt, out bool snow)
        {
            string id = !string.IsNullOrEmpty(EditorEffect) ? EditorEffect : preview switch
            {
                WeatherPreview.Server or WeatherPreview.Biomes => FromServer(serverWeather, serverCount, heavyAt),
                WeatherPreview.RainLight => RAIN_LIGHT,
                WeatherPreview.RainHeavy => RAIN_HEAVY,
                WeatherPreview.SnowLight => SNOW_LIGHT,
                WeatherPreview.SnowHeavy => SNOW_HEAVY,
                _ => null
            };

            snow = id is SNOW_LIGHT or SNOW_HEAVY;

            return id switch
            {
                RAIN_LIGHT or SNOW_LIGHT => WeatherCover.Light,
                RAIN_HEAVY or SNOW_HEAVY => WeatherCover.Heavy,
                _ => WeatherCover.None
            };
        }

        /// <summary>
        /// How much of its authored emission a server weather effect shows, 0..1. Each effect is
        /// authored at the top of its band: the light one at <paramref name="heavyAt"/>, the heavy
        /// one at <see cref="MAX_DENSITY"/>. So the density thickens or thins the weather smoothly
        /// within a band, and the heavy effect takes over at the threshold.
        /// </summary>
        public static float ServerIntensity(WeatherType? weather, byte count, int heavyAt)
        {
            string id = FromServer(weather, count, heavyAt);

            if (id == null)
            {
                return 0f;
            }

            bool heavy = id == RAIN_HEAVY || id == SNOW_HEAVY;
            float full = heavy ? MAX_DENSITY : Math.Max(1, heavyAt);

            return Math.Clamp(count / full, 0f, 1f);
        }

        /// <summary>Starts, switches or stops the weather effect, keeps it on the player and sets its intensity.</summary>
        public void Show(string effectId, Vector3 playerPosition, float intensity = 1f)
        {
            Begin();

            if (effectId != null)
            {
                Keep(effectId, playerPosition, intensity, null);
            }

            End();
        }

        /// <summary>Shows the weather all round the player, each area's where it is.</summary>
        public void ShowAround(WeatherBlend weather, Vector3 playerPosition)
        {
            _blend = weather;
            Begin();

            for (int i = 0; i < WeatherBlend.MOST; i++)
            {
                string effect = weather.Has(i) ? weather[i].Effect : null;

                if (effect == null || _falling.Exists(f => f.Wanted && f.Effect == effect))
                {
                    continue;
                }

                // One effect does for all areas it falls in.
                float most = 0f;

                for (int j = i; j < WeatherBlend.MOST; j++)
                {
                    most = weather.Has(j) && weather[j].Effect == effect ? Math.Max(most, weather[j].Intensity) : most;
                }

                Falling falling = Keep(effect, playerPosition, most, weather);

                for (int j = 0; j < WeatherBlend.MOST; j++)
                {
                    falling.Share[j] = most > 0f && weather.Has(j) && weather[j].Effect == effect ? weather[j].Intensity / most : 0f;
                }
            }

            End();
        }

        private void Begin()
        {
            foreach (Falling f in _falling)
            {
                f.Wanted = false;
            }
        }

        private Falling Keep(string effect, Vector3 at, float intensity, WeatherBlend within)
        {
            Falling falling = _falling.Find(f => f.Effect == effect);

            if (falling == null)
            {
                falling = new Falling { Effect = effect };
                falling.Where = (x, y) => ShareAt(falling, x, y);
                _falling.Add(falling);
            }

            falling.Wanted = true;

            if (falling.Handle.IsValid)
            {
                _particles.Move(falling.Handle, at);
            }
            else
            {
                // New, or cleared from under us (particles turned off and on, world cleared).
                falling.Handle = _particles.Attach(effect, at);
            }

            _particles.SetIntensity(falling.Handle, intensity);
            _particles.SetWhere(falling.Handle, within?.KnowsPast == true ? falling.Where : null);

            return falling;
        }

        private float ShareAt(Falling falling, float x, float y)
        {
            Span<float> shares = stackalloc float[WeatherBlend.MOST];
            _blend.Shares(x, y, shares);
            float sum = 0f;

            for (int i = 0; i < shares.Length; i++)
            {
                sum += shares[i] * falling.Share[i];
            }

            return sum;
        }

        private void End()
        {
            for (int i = _falling.Count - 1; i >= 0; i--)
            {
                if (!_falling[i].Wanted)
                {
                    _particles.Stop(_falling[i].Handle); // falling drops finish on their own
                    _falling.RemoveAt(i);
                }
            }
        }

        public void Stop()
        {
            Begin();
            End();
        }
    }
}
