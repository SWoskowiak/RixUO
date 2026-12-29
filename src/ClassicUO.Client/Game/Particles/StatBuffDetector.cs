// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Data;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Works out the stat spells on your own character from stat changes, for servers that send
    /// no buff information (packet 0xDF): Bless and Curse (all three stats), Strength, Agility,
    /// Cunning and their opposites Weaken, Clumsy and Feeblemind (one stat each). A spell effect
    /// plays on you when they are cast but not when they wear off.
    ///
    /// The server keeps one magic bonus per stat, which every one of these spells adds to: a
    /// Curse on a blessed character cancels the Bless, a Weaken cancels a Strength, and so on.
    /// This tracks that bonus per stat:
    ///
    ///   stats change with an effect             a spell was cast: add the change
    ///   one stat moves back without an effect   that stat's spell wore off: its bonus is gone,
    ///                                           unless Bless or Curse holds all three (then it
    ///                                           was a potion or an item)
    ///   all three move back without an effect   Bless or Curse wore off
    ///   all three up without an effect, none    a Bless whose effect was missed
    ///   cursed
    ///
    /// Bless shows while all three bonuses are above 0 and Curse while all are below; otherwise
    /// each stat shows its own spell.
    /// </summary>
    internal sealed class StatBuffDetector
    {
        /// <summary>Seconds over which stat changes add up to one change.</summary>
        public const double WINDOW = 0.35;

        /// <summary>A spell effect this many seconds before the change still belongs to it.</summary>
        public const double EFFECT_BEFORE = 2.0;

        private double _windowStart = -1;
        private int _dStr, _dDex, _dInt;
        private double _lastEffect = double.MinValue;

        /// <summary>The magic bonus on each stat as far as the changes tell.</summary>
        public int Str { get; private set; }
        public int Dex { get; private set; }
        public int Int { get; private set; }

        public bool Blessed => Str > 0 && Dex > 0 && Int > 0;
        public bool Cursed => Str < 0 && Dex < 0 && Int < 0;

        /// <summary>True if this buff (a BuffIconType value) is up as far as the stats tell.</summary>
        public bool Has(int buff)
        {
            bool all = Blessed || Cursed;

            return (BuffIconType)buff switch
            {
                BuffIconType.Bless => Blessed,
                BuffIconType.Curse => Cursed,
                BuffIconType.Strength => !all && Str > 0,
                BuffIconType.Weaken => !all && Str < 0,
                BuffIconType.Agility => !all && Dex > 0,
                BuffIconType.Clumsy => !all && Dex < 0,
                BuffIconType.Cunning => !all && Int > 0,
                BuffIconType.FeebleMind => !all && Int < 0,
                _ => false
            };
        }

        /// <summary>The buffs <see cref="Has"/> knows about.</summary>
        public static readonly BuffIconType[] Known =
        {
            BuffIconType.Bless, BuffIconType.Curse, BuffIconType.Strength, BuffIconType.Weaken,
            BuffIconType.Agility, BuffIconType.Clumsy, BuffIconType.Cunning, BuffIconType.FeebleMind
        };

        /// <summary>The player's stats changed by these amounts (from the status packet).</summary>
        public void OnStatsChanged(int str, int dex, int intel, double now)
        {
            if (str == 0 && dex == 0 && intel == 0)
            {
                return;
            }

            if (_windowStart < 0)
            {
                _windowStart = now;
            }

            _dStr += str;
            _dDex += dex;
            _dInt += intel;
        }

        /// <summary>A spell effect played on the player.</summary>
        public void OnEffect(double now)
        {
            _lastEffect = now;
        }

        /// <summary>Decides once the window of a change has passed. Call every frame.</summary>
        public void Update(double now)
        {
            if (_windowStart < 0 || now - _windowStart < WINDOW)
            {
                return;
            }

            bool effect = _lastEffect >= _windowStart - EFFECT_BEFORE;
            int ds = _dStr, dd = _dDex, di = _dInt;

            _windowStart = -1;
            _dStr = _dDex = _dInt = 0;

            if (effect)
            {
                // A cast: adds to (or cancels) what is there.
                Str += ds;
                Dex += dd;
                Int += di;

                return;
            }

            bool allUp = ds > 0 && dd > 0 && di > 0;
            bool allDown = ds < 0 && dd < 0 && di < 0;

            if (allUp || allDown)
            {
                if (allUp && !(Str < 0 || Dex < 0 || Int < 0))
                {
                    // A Bless whose effect was missed.
                    Str += ds;
                    Dex += dd;
                    Int += di;

                    return;
                }

                // Bless or Curse (or each stat's own spell) wore off.
                Str = WearOff(Str, ds);
                Dex = WearOff(Dex, dd);
                Int = WearOff(Int, di);

                return;
            }

            // One or two stats moved without an effect: a stat spell wearing off, unless Bless or
            // Curse holds all three, which wear off together (then it is a potion or an item).
            if (Blessed || Cursed)
            {
                return;
            }

            Str = WearOff(Str, ds);
            Dex = WearOff(Dex, dd);
            Int = WearOff(Int, di);
        }

        /// <summary>A change against the bonus's sign ends it; anything else leaves it.</summary>
        private static int WearOff(int bonus, int change)
        {
            return change != 0 && bonus != 0 && Math.Sign(change) != Math.Sign(bonus) ? 0 : bonus;
        }

        /// <summary>Forgets everything (death, logout).</summary>
        public void Reset()
        {
            Str = Dex = Int = 0;
            _windowStart = -1;
            _dStr = _dDex = _dInt = 0;
            _lastEffect = double.MinValue;
        }
    }
}
