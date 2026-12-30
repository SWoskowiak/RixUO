// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// How deep the snow lies out in the open: it settles while it snows, further in heavy snow, and
    /// melts afterwards, faster in rain. On what, and where, is for the renderer to tell
    /// (WorldLight.fx SnowPixelShader), but for the places around fires where it does not stay.
    /// </summary>
    internal sealed class SnowCover
    {
        // How deep light snow gets in the end, and how fast it settles, against heavy.
        private const float LIGHT_DEPTH = 0.5f;
        private const float LIGHT_SETTLES = 0.5f;

        // How much faster it melts in the heaviest rain, and how much water it gives, as rain.
        private const float RAIN_MELTS = 2f;
        private const float MELT_WATER = 0.5f;

        // Under this nothing shows.
        private const float NONE = 0.01f;

        // Fires alike are one when this close to each other (tiles), and small ones when closer: by this share
        // of what they warm. A new one this near the player has just been lit.
        private const float SAME_FIRE = 1.5f;
        private const float SAME_SHARE = 0.55f;
        private const float NEW_FIRE = 10f;

        // Seconds a fire takes to clear the snow around it, and the snow to come back once it is out.
        private const float FIRE_CLEARS = 8f;
        private const float SNOW_RETURNS = 20f;

        /// <summary>How much higher or lower than a fire (z) it is warm (WorldLight.fx WARM_HIGH).</summary>
        private const float WARM_HIGH = 14f;

        // A floor starts this far (z) over a fire at least: lower, it is what the fire stands on or beside.
        private const float FLOOR_CLEAR = 4f;

        private readonly List<Fire> _fires = new List<Fire>();
        private int _map = -1, _x, _y;

        // Whether fires have been looked for since it began to snow: those there from the start keep it off.
        private bool _looked;

        private sealed class Fire
        {
            public Vector4 At;
            public float Strength;
            public bool Burns;
        }

        /// <summary>How much snow there is, 0..1: 0.5 is all that light snow leaves.</summary>
        public float Depth { get; private set; }

        /// <summary>Whether there is enough to show.</summary>
        public bool Lies => Depth > NONE;

        /// <summary>How wet it leaves things while it melts, as if it rained this much (0..1).</summary>
        public float Water { get; private set; }

        /// <summary>Says where the player is: far from where they were, there is none until it has snowed on them there.</summary>
        /// <returns>Whether it is a journey: you arrive somewhere else, or for the first time.</returns>
        public bool MoveTo(int map, int x, int y)
        {
            bool journey = map != _map || Math.Max(Math.Abs(x - _x), Math.Abs(y - _y)) > SurfaceWetness.JOURNEY;

            if (journey)
            {
                Reset(0f);
            }

            (_map, _x, _y) = (map, x, y);

            return journey;
        }

        /// <summary>Makes it this deep.</summary>
        public void Reset(float depth)
        {
            Depth = Math.Clamp(depth, 0f, 1f);
            Water = 0f;
            _fires.Clear();
            _looked = false;
        }

        /// <summary>Lets <paramref name="seconds"/> pass in this weather.</summary>
        /// <param name="rain">How much it rains, 0 (not at all) to 1.</param>
        public void Update(WeatherCover snow, float rain, float seconds, MaterialRules rules)
        {
            Water = 0f;

            if (snow != WeatherCover.None)
            {
                bool heavy = snow == WeatherCover.Heavy;
                float most = heavy ? 1f : LIGHT_DEPTH;

                // Light snow on deep snow leaves it as it is.
                Depth = Math.Max(Depth, Math.Min(most, Depth + seconds * (heavy ? 1f : LIGHT_SETTLES) / rules.SnowSettleSeconds));
            }
            else if (Depth > 0f)
            {
                Water = Lies ? MELT_WATER : 0f;
                Depth = Math.Max(0f, Depth - seconds * (1f + RAIN_MELTS * Math.Clamp(rain, 0f, 1f)) / rules.SnowMeltSeconds);
            }

            if (!Lies)
            {
                _fires.Clear();
                _looked = false;
            }

            for (int i = _fires.Count - 1; i >= 0; i--)
            {
                Fire f = _fires[i];
                f.Strength = f.Burns ? Math.Min(1f, f.Strength + seconds / FIRE_CLEARS) : f.Strength - seconds / SNOW_RETURNS;

                if (f.Strength <= 0f && !f.Burns)
                {
                    _fires.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Where a fire on tile (<paramref name="x"/>, <paramref name="y"/>) at <paramref name="z"/> warms from, to
        /// <paramref name="tiles"/> around, as <see cref="SetFires"/> takes it: one on a wall in front of it, and one with a
        /// floor right over it nothing on that floor. Out in the open its warmth rises: a torch outside clears
        /// the edge of the roof behind its wall.
        /// </summary>
        public static Vector4 WarmFrom(TileGrid grid, int x, int y, float z, float tiles)
        {
            float atX = x, atY = y;
            grid.LightOrigin(x, y, z + 1f, ref atX, ref atY);
            float floor = grid.HouseFloorOver(x, y, z + FLOOR_CLEAR);

            // Warm as far up and down as ever, but from lower, to end under that floor.
            return new Vector4(atX, atY, Math.Min(z, floor - 1f - WARM_HIGH), tiles);
        }

        /// <summary>
        /// Takes the fires there are now: tile, height and how many tiles around each no snow stays. One not
        /// here before clears the snow around it bit by bit if it is near the player, and has done so if not.
        /// </summary>
        public void SetFires(List<Vector4> found)
        {
            foreach (Fire f in _fires)
            {
                f.Burns = false;
            }

            foreach (Vector4 at in found)
            {
                Fire same = null;
                float close = Math.Min(SAME_FIRE, at.W * SAME_SHARE);

                foreach (Fire f in _fires)
                {
                    if (Math.Abs(f.At.X - at.X) < close && Math.Abs(f.At.Y - at.Y) < close && Math.Abs(f.At.Z - at.Z) < 10f && Math.Abs(f.At.W - at.W) < 0.05f)
                    {
                        same = f;

                        break;
                    }
                }

                if (same == null)
                {
                    same = new Fire { At = at, Strength = _looked && Distance(at) < NEW_FIRE ? 0f : 1f };
                    _fires.Add(same);
                }

                same.Burns = true;
            }

            _looked = true;
        }

        private float Distance(Vector4 at) => Math.Max(Math.Abs(at.X - _x), Math.Abs(at.Y - _y));

        /// <summary>
        /// Fills <paramref name="into"/> with the warm places nearest the player, for the renderer: x and y from
        /// <paramref name="centre"/>, z, and how many tiles around; 0 for no more.
        /// </summary>
        public void FillWarm(Vector4[] into, Vector2 centre)
        {
            // By where their warmth starts: a forge before a torch as far away.
            _fires.Sort((a, b) => (Distance(a.At) - a.At.W).CompareTo(Distance(b.At) - b.At.W));

            for (int i = 0; i < into.Length; i++)
            {
                into[i] = i < _fires.Count
                    ? new Vector4(_fires[i].At.X - centre.X, _fires[i].At.Y - centre.Y, _fires[i].At.Z, _fires[i].At.W * _fires[i].Strength)
                    : Vector4.Zero;
            }
        }
    }
}
