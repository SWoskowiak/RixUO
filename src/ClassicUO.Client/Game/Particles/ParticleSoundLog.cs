// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Recent sounds and where they played (packet 0x54), so a binding can require the sound of
    /// its spell: many spells share an effect graphic but each plays its own sound at the
    /// target, in the same server tick as the effect (before or after it).
    /// </summary>
    internal sealed class ParticleSoundLog
    {
        /// <summary>How long a sound counts as "with" an effect, in milliseconds.</summary>
        public const uint WINDOW_MS = 600;

        private struct Entry
        {
            public int Id;
            public int X, Y;
            public uint Time;
        }

        private readonly Entry[] _entries = new Entry[64];
        private int _next;
        private int _count;

        public void Add(int id, int x, int y, uint now)
        {
            _entries[_next] = new Entry { Id = id, X = x, Y = y, Time = now };
            _next = (_next + 1) % _entries.Length;
            _count = Math.Min(_count + 1, _entries.Length);
        }

        /// <summary>True if this sound played within <paramref name="range"/> tiles of (x, y) in the last <see cref="WINDOW_MS"/>.</summary>
        public bool Heard(int id, int x, int y, int range, uint now)
        {
            for (int i = 0; i < _count; i++)
            {
                ref readonly Entry e = ref _entries[i];

                if (e.Id == id && now - e.Time <= WINDOW_MS && Math.Max(Math.Abs(e.X - x), Math.Abs(e.Y - y)) <= range)
                {
                    return true;
                }
            }

            return false;
        }

        public void Clear()
        {
            _count = 0;
            _next = 0;
        }
    }
}
