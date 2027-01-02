// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.Particles;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// How fast the moves the server has people make are shown, for them to fit their sounds. Blows, shots and meals sound as they begin, and
    /// go faster than they used to: shots and meals twice, blows a little less. Chopping and digging sound a while after: that swing is as fast, but begins later, to land then.
    /// </summary>
    internal sealed class ActionPace
    {
        /// <summary>How long each frame stays, in percent of how long the server has it: all of it, for a blow, and for what is swift.</summary>
        public const int AS_SENT = 100, BLOW = 60, SWIFT = 50;

        // So long (milliseconds) a frame stays where the server asks for no delay.
        private const int FRAME = 2 * Constants.CHARACTER_ANIMATION_DELAY;

        /// <summary>How far into a blow the weapon gets there (milliseconds).</summary>
        public const int BLOW_LANDS = 3 * FRAME * BLOW / 100;

        // The frame of a swing that lands is this long after its first step: the fifth of seven, and the second comes at once.
        private const int SWINGS = 3 * FRAME * SWIFT / 100;

        // Servers say 5 frames for work and 7 for a fight, whatever the art has.
        private const int WORK_FRAMES = 5;

        // RunUO has the sound of work this long after it begins (milliseconds). No server has it later than the most.
        private const float SOUNDS = 900f;
        private const uint MOST = 1500;

        // How far one sound shifts what is known of them.
        private const float LEARNS = 0.3f;

        internal enum Work { None, Chop, Dig }

        private readonly Dictionary<uint, (Work Work, uint Time)> _working = new Dictionary<uint, (Work, uint)>();
        private readonly float[] _sounds = { 0f, SOUNDS, SOUNDS };

        /// <summary>How long each frame of a move stays (percent), and how long it waits before that (milliseconds). <paramref name="frames"/>: as the server says.</summary>
        public (int Pace, uint Wait) Begin(uint who, AnimationGroups groups, byte group, int frames, uint now)
        {
            Work work = WorkOf(groups, group, frames);

            if (work == Work.None)
            {
                return (PaceOf(groups, group, frames), 0);
            }

            if (_working.Count > 64)
            {
                _working.Clear();
            }

            _working[who] = (work, now);

            return (SWIFT, (uint)Math.Max(0f, _sounds[(int)work] - SWINGS));
        }

        /// <summary>A sound from where someone stands: of their work, it tells how long after its start this server plays it.</summary>
        public void Heard(uint who, int sound, uint now)
        {
            Work work = sound switch { 0x13E => Work.Chop, 0x125 or 0x126 => Work.Dig, _ => Work.None };

            if (work != Work.None && _working.TryGetValue(who, out (Work Work, uint Time) began) && began.Work == work)
            {
                _working.Remove(who);

                if (now - began.Time <= MOST)
                {
                    _sounds[(int)work] += (now - began.Time - _sounds[(int)work]) * LEARNS;
                }
            }
        }

        /// <summary>
        /// The pace of a move by how many frames its art has: an orc's blow has four, a person's seven, and would be over in half the time.
        /// </summary>
        public static int For(int pace, int frames) => pace == BLOW && frames > 0 ? Math.Clamp(BLOW * BLOW_FRAMES / frames, BLOW, SHORT_BLOW) : pace;

        // What a person's blow has; and the slowest pace of one with less.
        private const int BLOW_FRAMES = 7, SHORT_BLOW = 80;

        public bool AnyoneWorks => _working.Count != 0;

        private static Work WorkOf(AnimationGroups groups, byte group, int frames)
        {
            return groups != AnimationGroups.People || frames != WORK_FRAMES ? Work.None : (PeopleAnimationGroup)group switch
            {
                PeopleAnimationGroup.AttackTwohandedWide => Work.Chop,
                PeopleAnimationGroup.AttackUnarmed2 => Work.Dig,
                _ => Work.None
            };
        }

        private static int PaceOf(AnimationGroups groups, byte group, int frames)
        {
            int other = Blows.Of(groups, group) == Blows.Move.Blow ? BLOW : AS_SENT;

            if (groups != AnimationGroups.People)
            {
                return other;
            }

            return (PeopleAnimationGroup)group switch
            {
                // Casting a line: the splash comes long after.
                PeopleAnimationGroup.AttackTwohandedDown when frames == WORK_FRAMES => AS_SENT,
                PeopleAnimationGroup.AttackBow or PeopleAnimationGroup.AttackCrossbow => SWIFT,
                PeopleAnimationGroup.OnmountAttackBow or PeopleAnimationGroup.OnmountAttackCrossbow => SWIFT,

                // Eating and drinking.
                PeopleAnimationGroup.Fidget3 => SWIFT,
                _ => other
            };
        }
    }
}
