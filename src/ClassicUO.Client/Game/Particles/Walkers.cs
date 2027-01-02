// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>Everyone who walks now: what they stir are leaves on the ground (ParticleSystem) and plants (Plants.Rustle).</summary>
    internal sealed class Walkers
    {
        // Someone who got further than this since last measured (tiles) did not walk.
        private const float JUMP = 2f;

        // How long to measure how fast someone goes (seconds). Walkers move by whole pixels, but the world is updated up to a
        // thousand times a second: from one update to the next most of them stand still, and the others race.
        private const float MEASURED = 0.06f;

        private struct Track
        {
            public Vector2 From, Speed;
            public float Since;
            public int Seen;
        }

        private readonly World _world;
        private readonly Dictionary<uint, Track> _tracks = new Dictionary<uint, Track>();
        private int _update;

        public Walkers(World world)
        {
            _world = world;
        }

        public List<Walker> Now { get; } = new List<Walker>();

        public void Update(float dt)
        {
            _update++;
            Now.Clear();

            foreach (Mobile m in _world.Mobiles.Values)
            {
                if (m.IsDestroyed || m.IsDead || m.IsFlying)
                {
                    continue;
                }

                // Offset is in pixels on the screen, on the way from one tile to the next.
                float across = m.Offset.X / 22f, down = m.Offset.Y / 22f;
                See(m.Serial, new Vector2(m.X + (down + across) * 0.5f, m.Y + (down - across) * 0.5f), m.Z, dt);
            }

            foreach ((uint serial, Track track) in _tracks)
            {
                if (track.Seen != _update)
                {
                    _tracks.Remove(serial);
                }
            }
        }

        internal void See(uint serial, Vector2 here, float z, float dt)
        {
            if (!_tracks.TryGetValue(serial, out Track track) || Vector2.Distance(here, track.From) > JUMP)
            {
                track = new Track { From = here };
            }

            track.Seen = _update;
            track.Since += dt;

            if (track.Since >= MEASURED)
            {
                track.Speed = (here - track.From) / track.Since;
                (track.From, track.Since) = (here, 0f);
            }

            _tracks[serial] = track;

            if (track.Speed != Vector2.Zero)
            {
                Now.Add(new Walker(here, z, track.Speed));
            }
        }
    }
}
