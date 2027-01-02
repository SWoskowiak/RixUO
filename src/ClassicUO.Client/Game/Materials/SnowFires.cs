// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Materials
{
    /// <summary>The fires around the player, and how far each has cleared the snow around it (<see cref="SnowCover"/>).</summary>
    internal sealed class SnowFires
    {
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

        // One that warms only what is over it does so from this much higher on.
        private const float WARM_OVER = 2f;

        // A floor starts this far (z) over a fire at least: lower, it is what the fire stands on or beside.
        private const float FLOOR_CLEAR = 4f;

        private readonly List<Fire> _fires = new List<Fire>();
        private int _x, _y;

        // Whether fires have been looked for since it began to snow: those there from the start keep it off.
        private bool _looked;

        private sealed class Fire
        {
            public Vector4 At;
            public float Strength;
            public bool Burns;
        }

        /// <summary>Forgets them all: you arrive somewhere else.</summary>
        public void Reset()
        {
            _fires.Clear();
            _looked = false;
        }

        /// <summary>Says where the player is.</summary>
        public void MoveTo(int x, int y) => (_x, _y) = (x, y);

        /// <summary>Lets <paramref name="seconds"/> pass; <paramref name="lies"/>: there is snow for them to clear.</summary>
        public void Update(float seconds, bool lies)
        {
            if (!lies)
            {
                Reset();

                return;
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
        /// the edge of the roof behind its wall. <paramref name="above"/>: one that does only that, from the lowest roof or floor it
        /// reaches on; its tiles are told as less than 0, and are 0 where it reaches none.
        /// </summary>
        public static Vector4 WarmFrom(TileGrid grid, int x, int y, float z, float tiles, bool above = false)
        {
            float atX = x, atY = y;
            grid.LightOrigin(x, y, z + 1f, ref atX, ref atY);
            float floor = grid.HouseFloorOver(x, y, z + FLOOR_CLEAR);

            if (above)
            {
                float over = floor > z + WARM_HIGH ? LowestOver(grid, atX, atY, z + WARM_OVER, tiles) : float.MaxValue;

                return over < z + WARM_HIGH ? new Vector4(atX, atY, over, -tiles) : default;
            }

            // Warm as far up and down as ever, but from lower, to end under that floor.
            return new Vector4(atX, atY, Math.Min(z, floor - 1f - WARM_HIGH), tiles);
        }

        // The lowest roof or floor over z on the tiles this near. Those beside it may be further up than the fire reaches, but melt
        // with it: else the bare patch on a roof would end in a straight line, from one of its pieces to the next.
        private static float LowestOver(TileGrid grid, float atX, float atY, float z, float tiles)
        {
            float over = float.MaxValue;

            for (int x = (int)MathF.Round(atX - tiles); x <= (int)MathF.Round(atX + tiles); x++)
            {
                for (int y = (int)MathF.Round(atY - tiles); y <= (int)MathF.Round(atY + tiles); y++)
                {
                    over = Math.Min(over, Math.Min(grid.RoofOver(x, y, z), grid.HouseFloorOver(x, y, z)));
                }
            }

            return over;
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
                float close = Math.Min(SAME_FIRE, Math.Abs(at.W) * SAME_SHARE);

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

        /// <summary>Whether someone at a place stands close enough to a fire for the snow on them to melt.</summary>
        public bool Warms(int x, int y, float z)
        {
            foreach (Fire f in _fires)
            {
                float tiles = f.At.W * f.Strength, dx = f.At.X - x, dy = f.At.Y - y;

                if (tiles > 0f && dx * dx + dy * dy < (tiles + 0.5f) * (tiles + 0.5f) && Math.Abs(z - f.At.Z) < WARM_HIGH)
                {
                    return true;
                }
            }

            return false;
        }

        private float Distance(Vector4 at) => Math.Max(Math.Abs(at.X - _x), Math.Abs(at.Y - _y));

        /// <summary>
        /// Fills <paramref name="into"/> with the warm places nearest the player, for the renderer: x and y from
        /// <paramref name="centre"/>, z, and how many tiles around, less than 0 for only over it; 0 for no more.
        /// </summary>
        public void FillWarm(Vector4[] into, Vector2 centre)
        {
            // By where their warmth starts: a forge before a torch as far away.
            _fires.Sort((a, b) => (Distance(a.At) - Math.Abs(a.At.W)).CompareTo(Distance(b.At) - Math.Abs(b.At.W)));

            for (int i = 0; i < into.Length; i++)
            {
                into[i] = i < _fires.Count
                    ? new Vector4(_fires[i].At.X - centre.X, _fires[i].At.Y - centre.Y, _fires[i].At.Z, _fires[i].At.W * _fires[i].Strength)
                    : Vector4.Zero;
            }
        }
    }
}
