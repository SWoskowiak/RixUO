// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;

namespace ClassicUO.Game.Particles
{
    /// <summary>What an effect is for, by its name; the RixUO Graphics options turn each kind on and off.</summary>
    [Flags]
    internal enum EffectKind : byte
    {
        None = 0,

        /// <summary>Forges, torches, moongates: everything without one of the prefixes below.</summary>
        Static = 1,

        /// <summary>spell_*: spells, their fields and the auras of buffs.</summary>
        Spell = 2,

        /// <summary>arrow_* and combat_*: blows and shots without magic.</summary>
        Combat = 4,

        /// <summary>weather_*: goes by the weather options, not by these.</summary>
        Weather = 8,

        /// <summary>leaf_*: what falls from trees.</summary>
        Leaves = 16
    }

    internal static class EffectKinds
    {
        public static EffectKind Of(string effectId)
        {
            if (effectId == null)
            {
                return EffectKind.None;
            }

            bool Is(string prefix) => effectId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

            return Is("spell_") ? EffectKind.Spell
                : Is("arrow_") || Is("combat_") ? EffectKind.Combat
                : Is("weather_") ? EffectKind.Weather
                : Is("leaf_") ? EffectKind.Leaves
                : EffectKind.Static;
        }

        /// <summary>The kinds the profile's options turn off.</summary>
        public static EffectKind Off(Profile profile)
        {
            if (profile == null)
            {
                return EffectKind.None;
            }

            if (!profile.ParticleEffectsOn)
            {
                return EffectKind.Static | EffectKind.Spell | EffectKind.Combat | EffectKind.Leaves;
            }

            return (profile.ParticleStatics ? 0 : EffectKind.Static)
                | (profile.ParticleSpells ? 0 : EffectKind.Spell)
                | (profile.ParticleCombat ? 0 : EffectKind.Combat)
                | (profile.ParticleLeaves ? 0 : EffectKind.Leaves);
        }
    }
}
