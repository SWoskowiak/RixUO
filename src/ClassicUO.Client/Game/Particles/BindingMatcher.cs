// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Picks the binding for a server effect. The 0xC7 particle number is the most specific
    /// match, then the graphic with its exact type, then the graphic with type "any". Spells
    /// that share a graphic differ by sound: a binding with a sound matches only when that
    /// sound was heard at the effect, and wins over one without.
    /// </summary>
    internal static class BindingMatcher
    {
        /// <param name="heard">Whether a sound played at the effect; null when sounds are not known.</param>
        public static BindingDefinition Find(IReadOnlyList<BindingDefinition> bindings, int particle, ushort graphic, BindingEffectType type, Func<int, bool> heard)
        {
            if (heard != null)
            {
                BindingDefinition withSound = Find(bindings, particle, graphic, type, b => b.Sound >= 0 && heard(b.Sound));

                if (withSound != null)
                {
                    return withSound;
                }
            }

            return Find(bindings, particle, graphic, type, b => b.Sound < 0);
        }

        /// <summary>True if some binding this effect could match, of those that are <paramref name="on"/>, hides the original sprite.</summary>
        public static bool AnyHidesSprite(IReadOnlyList<BindingDefinition> bindings, int particle, ushort graphic, BindingEffectType type, Func<BindingDefinition, bool> on)
        {
            return Find(bindings, particle, graphic, type, b => b.HideSprite && on(b)) != null;
        }

        /// <summary>True if some binding for this effect needs a sound, so the choice may wait for one.</summary>
        public static bool HasSoundBinding(IReadOnlyList<BindingDefinition> bindings, int particle, ushort graphic, BindingEffectType type)
        {
            return Find(bindings, particle, graphic, type, b => b.Sound >= 0) != null;
        }

        private static BindingDefinition Find(IReadOnlyList<BindingDefinition> bindings, int particle, ushort graphic, BindingEffectType type, Func<BindingDefinition, bool> accept)
        {
            if (particle > 0)
            {
                for (int i = 0; i < bindings.Count; i++)
                {
                    BindingDefinition b = bindings[i];

                    if (b.Particle == particle && (b.Type == BindingEffectType.Any || b.Type == type) && accept(b))
                    {
                        return b;
                    }
                }
            }

            BindingDefinition any = null;

            for (int i = 0; i < bindings.Count; i++)
            {
                BindingDefinition b = bindings[i];

                // A binding tied to a particle number only falls back to its graphic when the
                // server did not send a particle number at all (classic 0x70/0xC0 packets).
                if (b.Graphic != graphic || (b.Particle > 0 && particle > 0) || !accept(b))
                {
                    continue;
                }

                if (b.Type == type)
                {
                    return b;
                }

                if (b.Type == BindingEffectType.Any && any == null)
                {
                    any = b;
                }
            }

            return any;
        }
    }
}
