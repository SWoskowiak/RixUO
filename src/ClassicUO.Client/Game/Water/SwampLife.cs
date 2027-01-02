// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// What stirs still water: who wades through swamps, and by what way, for the duckweed they shove aside and the rings
    /// around them (shaders/Swamp.fxh); and how lilypads bob and reeds sway.
    /// </summary>
    internal sealed class SwampLife
    {
        /// <summary>Tells whether someone at this place and height wades.</summary>
        public delegate bool WadingAt(int x, int y, int z);

        /// <summary>How long duckweed takes to close at most after someone has passed, in seconds (Swamp.fxh Swept).</summary>
        public const float CLOSED = 8.7f;

        // How long a ring is seen (Swamp.fxh), and how long it rocks what floats there; and seconds from one ring to the next
        // around someone who moves.
        private const float RING_SEEN = 1.9f, RING_LASTS = 3f, RING_EVERY = 0.3f;

        // Someone who moved no more for this long stands; one that goes farther at once was put there.
        private const float STANDS_AFTER = 0.12f, JUMP = 2f;

        // Someone out of the water no longer than this (between two tiles of other heights, say) has not left it.
        private const float STAYS = 0.3f;

        // When there are more ways than room, those so much older (seconds) for each tile they are farther away are left out.
        private const float FARTHER = 0.15f;

        // What of the way someone goes on must be the same (a cosine) for it to be one straight line.
        private const float STRAIGHT = 0.985f;

        private const float STIRS_EVERY = 8f;

        public const ushort REEDS_SMALL = 0x0D04, REEDS = 0x0D05;
        private const ushort LAST_PAD = 0x0D0B;
        private const ushort FIRST_LOG = 0x324C, LAST_LOG = 0x3251;

        // The way someone has waded: where they turned, stopped and went on, oldest first, and where they are.
        private sealed class Trail
        {
            public readonly List<(Vector2 at, double time)> Corners = new List<(Vector2 at, double time)>();
            public Vector2 Now, Way;
            public double Moved, Ringed, Last;
            public int Seen;
        }

        // The way each goes now; and all of them, with those of who has left the water, until they have closed.
        private readonly Dictionary<uint, Trail> _trails = new Dictionary<uint, Trail>();
        private readonly List<Trail> _all = new List<Trail>();
        private readonly List<float> _ages = new List<float>();
        private readonly List<(Vector2 at, double time)> _rings = new List<(Vector2 at, double time)>();
        private readonly List<(uint serial, Vector3 at)> _waders = new List<(uint serial, Vector3 at)>();
        private double _time;
        private int _update;

        /// <summary>The water around, or null while it does not move.</summary>
        public ShoreMap Shore { get; set; }

        /// <summary>Whether this static is drawn by itself, for it to bob or sway on water (GameObject.DrawStaticAnimated).</summary>
        public static bool Floats(ushort graphic) => graphic is >= REEDS_SMALL and <= LAST_PAD;

        public static bool IsReed(ushort graphic) => graphic is REEDS_SMALL or REEDS;

        /// <summary>Whether something stirs beside this static in a swamp now and then.</summary>
        public static bool Stirs(ushort graphic) => graphic is REEDS or >= FIRST_LOG and <= LAST_LOG;

        /// <summary>How much of a reed's art, from below, stays still: what stands in the water.</summary>
        public static int StillPart(ushort graphic) => graphic == REEDS ? 26 : 8;

        public bool MovesAt(int x, int y) => Shore != null && Shore.IsWaterAt(x, y);

        /// <summary>Takes note of where everyone wades. <paramref name="time"/>: in seconds.</summary>
        public void Update(IEnumerable<Mobile> mobiles, double time)
        {
            Begin(time);

            foreach (Mobile m in mobiles)
            {
                if (m.IsDestroyed || m.IsDead || m.IsFlying)
                {
                    continue;
                }

                // Offset is in pixels on the screen, on the way from one tile to the next.
                float across = m.Offset.X / 22f, down = m.Offset.Y / 22f;
                See(m.Serial, new Vector3(m.X + (down + across) * 0.5f, m.Y + (down - across) * 0.5f, m.Z));
            }

            End();
        }

        public void Begin(double time)
        {
            _time = time;
            _update++;
            _waders.Clear();
        }

        /// <summary>Someone is at this place now, in tiles.</summary>
        public void See(uint serial, Vector3 at)
        {
            int x = (int)MathF.Floor(at.X + 0.5f), y = (int)MathF.Floor(at.Y + 0.5f);

            if (Shore == null || !Shore.IsWading(x, y, (int)at.Z))
            {
                return;
            }

            _waders.Add((serial, at));
            var here = new Vector2(at.X, at.Y);

            if (!_trails.TryGetValue(serial, out Trail trail) || _time - trail.Last > STAYS || Vector2.Distance(trail.Now, here) > JUMP)
            {
                // The way they went before stays, and closes in its own time.
                _trails[serial] = trail = new Trail { Now = here, Moved = _time, Last = _time, Seen = _update };
                trail.Corners.Add((here, _time));
                _all.Add(trail);

                return;
            }

            trail.Seen = _update;
            trail.Last = _time;
            Vector2 move = here - trail.Now;

            if (move.LengthSquared() < 0.00001f)
            {
                if (trail.Way != Vector2.Zero && _time - trail.Moved > STANDS_AFTER)
                {
                    trail.Corners.Add((trail.Now, trail.Moved));
                    trail.Way = Vector2.Zero;
                }

                return;
            }

            move.Normalize();

            if (trail.Way == Vector2.Zero || Vector2.Dot(move, trail.Way) < STRAIGHT)
            {
                trail.Corners.Add((trail.Now, trail.Way == Vector2.Zero ? _time : trail.Moved));
                trail.Way = move;
            }

            trail.Now = here;
            trail.Moved = _time;

            if (_time - trail.Ringed >= RING_EVERY)
            {
                trail.Ringed = _time;
                _rings.Add((here, _time));
            }
        }

        public void End()
        {
            _rings.RemoveAll(r => _time - r.time > RING_LASTS || r.time > _time);

            foreach (Trail trail in _all)
            {
                // Of what has closed again only the last place is needed, where the rest begins.
                while (trail.Corners.Count > 1 && _time - trail.Corners[1].time > CLOSED)
                {
                    trail.Corners.RemoveAt(0);
                }
            }

            _all.RemoveAll(t => _time - t.Last > CLOSED || t.Last > _time);

            foreach ((uint serial, Trail trail) in _trails)
            {
                if (_time - trail.Last > STAYS || trail.Last > _time)
                {
                    _trails.Remove(serial);
                }
            }
        }

        /// <summary>
        /// Fills in the ways people have waded, each from where they are now back: x and y from <paramref name="centre"/>, seconds
        /// since, and 1 where it goes on to the next, 0 at its end. The rest is below 0. False when there are none. When there
        /// are too many, all are cut short where they are oldest and so almost closed, those farther away sooner.
        /// </summary>
        public bool FillPaths(Vector4[] into, Vector2 centre)
        {
            Array.Fill(into, new Vector4(0f, 0f, 99f, -1f));
            _ages.Clear();

            foreach (Trail trail in _all)
            {
                float far = Vector2.Distance(trail.Now, centre) * FARTHER;
                _ages.Add(Age(trail) + far);

                foreach ((Vector2 _, double time) in trail.Corners)
                {
                    _ages.Add((float)(_time - time) + far);
                }
            }

            _ages.Sort();
            float oldest = float.MaxValue;

            // The last place is only ever the end of the one before it.
            if (Count(oldest) > into.Length - 1)
            {
                int fits = 0, not = _ages.Count;

                while (not - fits > 1)
                {
                    int mid = (fits + not) / 2;
                    (fits, not) = Count(_ages[mid]) <= into.Length - 1 ? (mid, not) : (fits, mid);
                }

                oldest = _ages[fits];
            }

            int at = 0;

            foreach (Trail trail in _all)
            {
                float most = oldest - Vector2.Distance(trail.Now, centre) * FARTHER, age = Age(trail);

                if (age >= most)
                {
                    continue;
                }

                Vector2 place = trail.Now;
                into[at++] = new Vector4(place - centre, age, 0f);

                for (int i = trail.Corners.Count - 1; i >= 0 && age < most; i--)
                {
                    (Vector2 corner, double time) = trail.Corners[i];
                    float since = (float)(_time - time);

                    if (since > most)
                    {
                        corner = Vector2.Lerp(place, corner, (most - age) / (since - age));
                        since = most;
                    }

                    (place, age) = (corner, since);
                    into[at - 1].W = 1f;
                    into[at++] = new Vector4(place - centre, age, 0f);
                }
            }

            return at > 0;

            // How many places it takes without what is older.
            int Count(float than)
            {
                int count = 0;

                foreach (Trail trail in _all)
                {
                    float most = than - Vector2.Distance(trail.Now, centre) * FARTHER, age = Age(trail);

                    if (age >= most)
                    {
                        continue;
                    }

                    count++;

                    for (int i = trail.Corners.Count - 1; i >= 0 && age < most; i--, count++)
                    {
                        age = (float)(_time - trail.Corners[i].time);
                    }
                }

                return count;
            }
        }

        // Where someone is the water stays open; once they are gone it closes.
        private float Age(Trail trail) => trail.Seen == _update ? 0f : (float)(_time - trail.Last);

        /// <summary>Fills in rings on the water: x and y from <paramref name="centre"/>, seconds since, and how strong; 1 for a step.</summary>
        public void FillRings(Vector4[] into, Vector2 centre)
        {
            Array.Fill(into, new Vector4(0f, 0f, 99f, 0f));
            int at = 0;

            for (int i = _rings.Count - 1; i >= 0 && at < into.Length; i--)
            {
                float age = (float)(_time - _rings[i].time);

                if (age < RING_SEEN)
                {
                    into[at++] = new Vector4(_rings[i].at - centre, age, 1f);
                }
            }

            // Now and then something stirs beside a log, a stump or reeds.
            for (int i = 0; Shore != null && i < Shore.Things.Count && at < into.Length; i++)
            {
                (ushort graphic, int x, int y) = Shore.Things[i];
                float age = StirredSince(graphic, x, y, _time);

                if (age < RING_SEEN && Math.Abs(x - centre.X) + Math.Abs(y - centre.Y) < 60f)
                {
                    into[at++] = new Vector4(x - centre.X, y - centre.Y, age, 0.6f);
                }
            }
        }

        // Seconds since something last stirred there; some never do.
        private static float StirredSince(ushort graphic, int x, int y, double time)
        {
            double turn = time / STIRS_EVERY + Hash(x, y), whole = Math.Floor(turn);

            return Hash(x * 7 + 3 + (int)(whole % 1024) * 31, y * 5 + 1) > (graphic == REEDS ? 0.3f : 0.6f) ? float.MaxValue : (float)(turn - whole) * STIRS_EVERY;
        }

        /// <summary>Fills in who stands in the water: x and y from <paramref name="centre"/>, z, and 1.</summary>
        public void FillWaders(Vector4[] into, Vector2 centre)
        {
            Array.Clear(into, 0, into.Length);

            if (_waders.Count > into.Length)
            {
                _waders.Sort((a, b) => Away(a.at).CompareTo(Away(b.at)));
            }

            float Away(Vector3 at) => Vector2.DistanceSquared(new Vector2(at.X, at.Y), centre);

            for (int i = 0; i < _waders.Count && i < into.Length; i++)
            {
                Vector3 at = _waders[i].at;
                into[i] = new Vector4(at.X - centre.X, at.Y - centre.Y, at.Z, 1f);
            }
        }

        /// <summary>How far a lilypad has floated from its place, in whole pixels: up and down, slowly, and more where a ring passes under it.</summary>
        public Point Bob(int x, int y)
        {
            double t = _time * Math.Tau;
            float p = (x + y) * 0.35f + (x - y) * 0.2f;
            float up = Wave(t / 8.0 + p) * 0.55f + Wave(t / 5.1 + p * 1.9f) * 0.3f, side = Wave(t / 9.4 + p * 1.7f + 2f) * 0.7f;

            foreach ((Vector2 at, double time) in _rings)
            {
                float far = Vector2.Distance(at, new Vector2(x, y)), age = (float)(_time - time) - far * 0.45f;

                if (age > 0f && far < 2.6f)
                {
                    up += MathF.Sin(age * 6.5f) * MathF.Exp(-age * 1.5f) * 1.8f * (1f - far / 2.6f);
                }
            }

            return new Point((int)MathF.Round(side), (int)MathF.Round(Math.Clamp(up, -3f, 3f)));
        }

        /// <summary>How far the tips of reeds lean, in pixels.</summary>
        public float Sway(int x, int y)
        {
            double t = _time * Math.Tau;
            float p = x * 0.31f + y * 0.17f + Hash(x, y) * 0.8f, lean = Wave(t / 8.0 + p) * 1.2f + Wave(t / 4.3 + p * 2.3f) * 0.8f;

            foreach ((Vector2 at, double time) in _rings)
            {
                float far = Vector2.Distance(at, new Vector2(x, y)), age = (float)(_time - time);

                if (far < 1.5f)
                {
                    lean += MathF.Sin(age * 8f) * MathF.Exp(-age * 1.6f) * 2.5f * (1f - far / 1.5f);
                }
            }

            return Math.Clamp(lean, -3f, 3f);
        }

        private static float Wave(double at) => (float)Math.Sin(at);

        private static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ h >> 13) * 1274126177;

            return ((h ^ h >> 16) & 0xFFFF) / 65536f;
        }
    }
}
