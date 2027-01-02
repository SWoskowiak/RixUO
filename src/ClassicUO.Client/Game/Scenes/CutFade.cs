// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// Goes along with floors and roofs that are hidden over someone indoors and shown again behind them. All of them go in the same
    /// frame, with the light, snow and smoke that belong to them; what is seen of that is the picture before it fading out over the
    /// one after it. Were each piece to turn see-through by itself, light and snow would take it for solid until it no longer was one.
    /// </summary>
    internal sealed class CutFade
    {
        public const float SECONDS = 0.3f;

        // A slow frame, as there may be where a house comes into view, does not take the fade along with it.
        private const float LONGEST_STEP = 0.05f;

        // How far the view may move from one frame to the next, as a share of it: any further is another place.
        private const float FAR = 0.25f;

        /// <summary>What is hidden: things from a height, land from one, and maybe roofs at any height.</summary>
        public readonly record struct Cut(int Z, int GroundZ, bool Roofs);

        /// <summary>What a picture shows: where its corner is on the endless map of art pixels, how many of these a pixel is, and which map.</summary>
        public readonly record struct Place(Vector2 Origin, float Scale, int Map);

        private Cut? _cut;
        private Place? _shown;
        private Place _now, _kept;
        private float _left, _from;
        private bool _roofs;

        /// <summary>Whether what is hidden is gone at once, for the picture to fade instead of each piece.</summary>
        public bool AtOnce { get; private set; }

        /// <summary>Whether what was hidden until now is to be there at once, this frame.</summary>
        public bool Restores { get; private set; }

        /// <summary>Whether the picture last shown is to be kept now, by <see cref="KeepView"/>.</summary>
        public bool Keeps { get; private set; }

        /// <summary>Whether one kept before that is still fading.</summary>
        public bool WasFading { get; private set; }

        public CutFadeView KeepView { get; private set; }

        /// <summary>How the picture kept is drawn over the new one, or null when none is.</summary>
        public CutFadeView? View { get; private set; }

        /// <summary>
        /// At the start of a frame. <paramref name="size"/>: of the picture in pixels; <paramref name="can"/>: whether this one will be such
        /// that it can fade.
        /// </summary>
        public void Begin(Cut cut, Place now, Vector2 size, float passed, bool can)
        {
            bool changed = _cut != null && _cut != cut;
            Keeps = WasFading = false;
            AtOnce = can;
            Restores = can && changed;
            _now = now;

            if (!can || _shown is not { } shown || IsFar(shown, now, size))
            {
                _left = 0f;
            }
            else if (changed)
            {
                Cut old = _cut.Value;
                float from = Math.Min(Math.Min(old.Z, cut.Z), Math.Min(old.GroundZ, cut.GroundZ));
                bool roofs = old.Roofs != cut.Roofs;
                WasFading = _left > 0f;
                _from = WasFading ? Math.Min(_from, from) : from;
                _roofs = roofs || WasFading && _roofs;
                KeepView = Between(shown, _kept, size);
                Keeps = true;
                _kept = shown;
                _left = 1f;
            }
            else if (_left > 0f)
            {
                _left = Math.Max(0f, _left - Math.Min(passed, LONGEST_STEP) / SECONDS);
            }

            _cut = cut;
            View = _left > 0f ? Between(now, _kept, size) with { Strength = MathHelper.SmoothStep(0f, 1f, _left) } : null;
        }

        /// <summary>At the end of a frame.</summary>
        public void End()
        {
            _shown = AtOnce ? _now : null;
        }

        /// <summary>There is no picture to fade after all.</summary>
        public void Drop()
        {
            _left = 0f;
            View = null;
        }

        private static bool IsFar(Place a, Place b, Vector2 size)
        {
            Vector2 moved = (b.Origin - a.Origin) / (b.Scale * size);

            return a.Map != b.Map || Math.Abs(moved.X) > FAR || Math.Abs(moved.Y) > FAR;
        }

        private CutFadeView Between(Place from, Place to, Vector2 size) => new CutFadeView
        {
            HiddenFrom = _from,
            HidesRoofs = _roofs,
            Scale = new Vector2(from.Scale / to.Scale),
            Move = (from.Origin - to.Origin) / (to.Scale * size)
        };
    }
}