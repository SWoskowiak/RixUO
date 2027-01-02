// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Particles;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// The snow that gathers on someone out in it, and how wet rain makes them. Under a roof, and the snow by a fire too, it is
    /// soon gone. Each character has its own, brought up to date as it is drawn.
    /// </summary>
    internal struct BodyWeather
    {
        // Seconds from nothing to all and back. The flecks melt first, then what lies on head and shoulders.
        private const float SNOWED_ON = 40f, FLECKS_MELT = 2f, MELTS = 3f, SNOW_FALLS_OFF = 40f;

        // How much sooner flecks gather than the rest, where some had melted.
        private const float FLECKS_GATHER = 3f;
        private const float RAINED_ON = 14f, POURED_ON = 6f, DRIES_INSIDE = 10f, DRIES_OUTSIDE = 30f;

        // How wet light rain makes someone.
        private const float LIGHT_RAIN = 0.55f;

        // What is around them is looked at again after this long, in milliseconds, or a step.
        private const uint LOOK_EVERY = 500;

        // Who has not been drawn for so long (ms) has been out in the weather there is, as far as anyone knows.
        private const uint AWAY = 15_000;

        // Roofs this far (z) over someone's feet are over their head.
        private const int HEAD = 8;

        // How much slower all of this goes for a corpse.
        private const float CORPSE = 0.5f;

        private static World _world;
        private static SettledWeather _settled;
        private static float _lightSnow, _heavySnow;
        private static bool _wets;

        /// <summary>Says for this frame how much snow light and heavy snowfall leave on people, 0 for none, and whether rain wets them.</summary>
        public static void Begin(World world, SettledWeather settled, float lightSnow, float heavySnow, bool wets)
        {
            (_world, _settled, _lightSnow, _heavySnow, _wets) = (world, settled, lightSnow, heavySnow, wets);
        }

        /// <summary>Whether anyone gets any.</summary>
        public static bool On => _world != null;

        /// <summary>How much snow is on them and how wet they are, 0..1.</summary>
        public float Snow { get; private set; }
        public float Wet { get; private set; }

        /// <summary>What share of the flecks that go with so much <see cref="Snow"/> has not melted, 0..1.</summary>
        public float FlecksLeft => Snow > 0f ? _flecks / Snow : 1f;

        // As much as Snow, until they melt.
        private float _flecks;
        private uint _at, _lookAt;
        private int _x, _y, _z;
        private Around _around;

        /// <summary>What someone is out in.</summary>
        /// <param name="Snow">How much snow can lie on them where they are, 0..1.</param>
        /// <param name="Rain">How wet they can get.</param>
        /// <param name="Pours">Whether that is heavy rain.</param>
        internal readonly record struct Around(float Snow, float Rain, bool Pours, bool Inside, bool Warm);

        /// <summary>Lets the time pass since they were last drawn. <paramref name="died"/>: it is a corpse, which starts with none of its own.</summary>
        public void Update(GameObject who, uint serial, bool died = false)
        {
            if (_world == null)
            {
                return;
            }

            uint now = Time.Ticks;
            bool first = _at == 0 || now - _at > AWAY && !died;

            if (first || now >= _lookAt || who.X != _x || who.Y != _y || who.Z != _z)
            {
                // Not everyone in the same frame.
                _lookAt = now + LOOK_EVERY + serial % 128;
                (_x, _y, _z) = (who.X, who.Y, who.Z);
                _around = Look(who.X, who.Y, who.Z);
            }

            if (first && !died)
            {
                // Out for as long as the snow has lain.
                float lies = _settled?.SnowHere(_world.WeatherBlend, _lightSnow, _heavySnow) ?? 0f;
                (Snow, Wet) = (Math.Min(_around.Snow, lies), _around.Rain);
                _flecks = Snow;
            }
            else if (!first)
            {
                Pass((now - _at) / 1000f * (died ? CORPSE : 1f), _around);
            }

            _at = Math.Max(now, 1u);
        }

        /// <summary>Lets <paramref name="seconds"/> pass.</summary>
        internal void Pass(float seconds, in Around around)
        {
            bool gone = around.Inside || around.Warm || around.Rain > 0f;

            if (gone)
            {
                float first = Math.Min(seconds, _flecks * FLECKS_MELT);
                _flecks = first < seconds ? 0f : _flecks - first / FLECKS_MELT;
                Snow = Math.Max(0f, Snow - (seconds - first) / MELTS);
            }
            else
            {
                Snow = Toward(Snow, around.Snow, seconds / SNOWED_ON, seconds / SNOW_FALLS_OFF);
                _flecks = Math.Min(Snow, _flecks + seconds / SNOWED_ON * FLECKS_GATHER);
            }

            Wet = Toward(Wet, around.Inside ? 0f : around.Rain, seconds / (around.Pours ? POURED_ON : RAINED_ON), seconds / (around.Inside || around.Warm ? DRIES_INSIDE : DRIES_OUTSIDE));
        }

        private static float Toward(float is_, float to, float up, float down) => is_ < to ? Math.Min(to, is_ + up) : Math.Max(to, is_ - down);

        private static Around Look(int x, int y, int z)
        {
            bool inside = _world.Tiles.HasCover(x, y, z) || _world.Tiles.HouseFloorOver(x, y, z + HEAD) < float.MaxValue || _world.Tiles.LandOver(x, y, z + HEAD) < float.MaxValue;
            bool warm = _settled?.Fires.Warms(x, y, z) ?? false;

            if (inside)
            {
                return new Around(0f, 0f, false, true, warm);
            }

            WeatherBlend weather = _world.WeatherBlend;
            Span<float> shares = stackalloc float[WeatherBlend.MOST];
            weather.Shares(x, y, shares);
            float snow = 0f, rain = 0f, pours = 0f;

            for (int i = 0; i < shares.Length; i++)
            {
                if (shares[i] <= 0f || !weather.Has(i))
                {
                    continue;
                }

                WeatherNow now = weather[i];
                bool heavy = now.Cover == WeatherCover.Heavy;

                if (now.Snow)
                {
                    snow += shares[i] * (heavy ? _heavySnow : now.Cover == WeatherCover.Light ? _lightSnow : 0f);
                }
                else if (_wets && now.Rain > 0f)
                {
                    rain += shares[i] * (heavy ? 1f : LIGHT_RAIN);
                    pours += heavy ? shares[i] : 0f;
                }
            }

            // Sleet where the two meet: what there is more of.
            return snow > rain ? new Around(Math.Min(snow, 1f), 0f, false, false, warm) : new Around(0f, Math.Min(rain, 1f), pours > 0.5f, false, warm);
        }
    }
}
