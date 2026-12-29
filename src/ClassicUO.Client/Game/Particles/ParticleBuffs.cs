// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Data;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Keeps buff bindings' effects on characters: each starts when its buff is up, follows the
    /// character (smooth walking included) and stops when the buff goes. Like any attached
    /// effect it runs until stopped, whatever its duration.
    ///
    /// Where a buff comes from:
    ///   your character   the server's buff bar (packet 0xDF); on servers that send none, the stat
    ///                    spells from <see cref="Detected"/>; Poison and Paralyze from your flags
    ///   others           only Poison and Paralyze, from their flags (the server sends nothing else)
    ///
    /// Call <see cref="Begin"/>, then <see cref="Show"/> for each character, then <see cref="End"/>.
    /// </summary>
    internal sealed class ParticleBuffs
    {
        private sealed class Running
        {
            public uint Serial;
            public BindingDefinition Binding;
            public string Effect;
            public ParticleHandle Handle;
            public bool Seen;
        }

        private readonly ParticleSystem _particles;
        private readonly List<Running> _running = new List<Running>();
        private readonly HashSet<int> _previews = new HashSet<int>();

        public ParticleBuffs(ParticleSystem particles)
        {
            _particles = particles;
        }

        /// <summary>Stat spells worked out from your stat changes, for servers that send no buffs.</summary>
        public StatBuffDetector Detected { get; } = new StatBuffDetector();

        /// <summary>
        /// True once the server has sent a buff this session: then its buffs are exact and the
        /// stat guesswork is not used.
        /// </summary>
        public bool ServerSendsBuffs { get; private set; }

        /// <summary>True if the buff is up on your character: sent by the server, previewed, detected from stats, or flagged.</summary>
        public bool IsUp(IReadOnlyDictionary<BuffIconType, BuffIcon> buffs, int buff, bool poisoned = false, bool paralyzed = false)
        {
            return _previews.Contains(buff)
                || (buffs != null && buffs.ContainsKey((BuffIconType)buff))
                || (!ServerSendsBuffs && Detected.Has(buff))
                || IsFlagged(buff, poisoned, paralyzed);
        }

        private static bool IsFlagged(int buff, bool poisoned, bool paralyzed)
        {
            return (poisoned && buff == (int)BuffIconType.Poison) || (paralyzed && buff == (int)BuffIconType.Paralyze);
        }

        /// <summary>Forgets the detected buffs and whether the server sends buffs (logout, new character).</summary>
        public void ResetDetection()
        {
            Detected.Reset();
            ServerSendsBuffs = false;
        }

        /// <summary>Number of buff effects currently showing.</summary>
        public int Count => _running.Count;

        /// <summary>True if the effect for this buff is showing on anyone.</summary>
        public bool IsShowing(int buff)
        {
            foreach (Running r in _running)
            {
                if (r.Binding.Buff == buff)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>True if the effect for this buff is showing on this character.</summary>
        public bool IsShowing(uint serial, int buff)
        {
            foreach (Running r in _running)
            {
                if (r.Serial == serial && r.Binding.Buff == buff)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Shows a buff's effect on you as if the buff were up (the particle editor's ➶ on a buff
        /// binding). Returns true if the preview is now on, false if it was turned off.
        /// </summary>
        public bool TogglePreview(int buff)
        {
            if (_previews.Remove(buff))
            {
                return false;
            }

            _previews.Add(buff);

            return true;
        }

        /// <summary>Number of buffs shown by <see cref="TogglePreview"/>.</summary>
        public int PreviewCount => _previews.Count;

        public void ClearPreviews()
        {
            _previews.Clear();
        }

        /// <summary>Starts a frame: every effect not shown again before <see cref="End"/> stops.</summary>
        public void Begin()
        {
            foreach (Running r in _running)
            {
                r.Seen = false;
            }
        }

        /// <summary>
        /// Shows the buffs that are up on one character. <paramref name="feet"/> is its feet in
        /// absolute screen pixels (sprite layout space, before the camera) and <paramref name="z"/>
        /// their z; each binding adds its height and offset. For your own character pass its
        /// server buffs (null if none) and <paramref name="isPlayer"/>; for others only the flags count.
        /// </summary>
        public void Show(uint serial, Vector2 feet, float z, bool isPlayer, IReadOnlyDictionary<BuffIconType, BuffIcon> buffs, bool poisoned, bool paralyzed)
        {
            if (isPlayer && buffs != null && buffs.Count != 0)
            {
                ServerSendsBuffs = true;
            }

            IReadOnlyList<BindingDefinition> bindings = _particles.BuffBindings;

            for (int i = 0; i < bindings.Count; i++)
            {
                BindingDefinition b = bindings[i];
                bool up = isPlayer ? IsUp(buffs, b.Buff, poisoned, paralyzed) : IsFlagged(b.Buff, poisoned, paralyzed);

                if (!up || !_particles.HasEffect(b.Attach))
                {
                    continue;
                }

                Vector3 anchor = Anchor(b, feet, z);
                Running r = Find(serial, b);

                if (r == null)
                {
                    r = new Running { Serial = serial, Binding = b };
                    _running.Add(r);
                }

                r.Seen = true;

                if (r.Effect != b.Attach || !r.Handle.IsValid)
                {
                    // New, switched to another effect, or cleared with the world (particles off and on, logout).
                    _particles.Stop(r.Handle);
                    r.Effect = b.Attach;
                    r.Handle = _particles.Attach(b.Attach, anchor);
                }
                else
                {
                    _particles.Move(r.Handle, anchor);
                }
            }
        }

        /// <summary>Stops the effects of buffs that were not shown since <see cref="Begin"/>.</summary>
        public void End()
        {
            for (int i = _running.Count - 1; i >= 0; i--)
            {
                if (!_running[i].Seen)
                {
                    _particles.Stop(_running[i].Handle); // what is in the air finishes its life
                    _running.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Shows your character's buffs and nobody else's (a frame with only the player).
        /// <paramref name="buffs"/> is null when there is no player.
        /// </summary>
        public void Update(IReadOnlyDictionary<BuffIconType, BuffIcon> buffs, Vector2 feet, float z)
        {
            Begin();

            if (buffs != null)
            {
                Show(0, feet, z, true, buffs, false, false);
            }

            End();
        }

        public void Stop()
        {
            foreach (Running r in _running)
            {
                _particles.Stop(r.Handle);
            }

            _running.Clear();
        }

        /// <summary>Where a binding's effect sits: the feet raised by its height and nudged by its offset.</summary>
        public static Vector3 Anchor(BindingDefinition b, Vector2 feet, float z)
        {
            float height = z + b.Height;

            // A point h above the feet draws h * 4 pixels higher on screen at the same tile.
            return ParticleSystem.ScreenToWorld(feet.X + b.Offset.X, feet.Y + b.Offset.Y - b.Height * 4f, height);
        }

        private Running Find(uint serial, BindingDefinition b)
        {
            // Match by buff, not by instance: a reload replaces the binding objects.
            foreach (Running r in _running)
            {
                if (r.Serial == serial && r.Binding.Buff == b.Buff && r.Binding.Name == b.Name)
                {
                    r.Binding = b;

                    return r;
                }
            }

            return null;
        }
    }
}
