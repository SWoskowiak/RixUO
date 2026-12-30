// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Particles;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>Links a server effect to a client-side particle effect through the binding table.</summary>
    internal abstract partial class GameEffect
    {
        /// <summary>How long an effect waits for the sound that tells which spell it is.</summary>
        private const uint SOUND_WAIT_MS = 150;

        /// <summary>Tiles between an effect and the sound of its spell.</summary>
        private const int SOUND_RANGE = 2;

        private ParticleHandle _particles;
        private ushort _explodeParticle;
        private bool _attachPending;

        // The binding is chosen when the effect's sound is known (see ResolveBinding).
        private bool _bindPending;
        private uint _bindDeadline;
        private BindingEffectType _bindType;
        private ushort _bindParticle;
        private int _bindSrcX, _bindSrcY, _bindDstX, _bindDstY;

        /// <summary>The binding that matched this effect, if any.</summary>
        public BindingDefinition ParticleBinding { get; private set; }

        /// <summary>
        /// True while the sprite should not be drawn: its binding hides it, or the binding still
        /// waits for its sound and one it could become hides it (so the sprite does not flash
        /// for a frame before it is hidden).
        /// </summary>
        public bool HidesSprite => ParticleBinding != null ? ParticleBinding.HideSprite : _bindPending && World.Particles.MayHideSprite(_bindParticle, Graphic, _bindType);

        public void BindParticles(BindingEffectType type, ushort particleEffect, ushort explodeParticleEffect)
        {
            _explodeParticle = explodeParticleEffect;
            _bindType = type;
            _bindParticle = particleEffect;
            _bindSrcX = X;
            _bindSrcY = Y;
            (ushort tx, ushort ty, _) = GetTarget();
            _bindDstX = tx;
            _bindDstY = ty;
            _bindPending = true;
            _bindDeadline = Time.Ticks + SOUND_WAIT_MS;

            ResolveBinding(false);
        }

        /// <summary>
        /// Picks the binding. Spells that share a graphic are told apart by their sound, which the
        /// server sends in the same tick as the effect but sometimes just after it, so while a
        /// binding for this graphic needs a sound the choice waits up to <see cref="SOUND_WAIT_MS"/>.
        /// </summary>
        private void ResolveBinding(bool force)
        {
            uint now = Time.Ticks;
            ParticleSoundLog sounds = World.ParticleSounds;
            BindingDefinition b = World.Particles.FindBinding
            (
                _bindParticle,
                Graphic,
                _bindType,
                id => sounds.Heard(id, _bindSrcX, _bindSrcY, SOUND_RANGE, now) || sounds.Heard(id, _bindDstX, _bindDstY, SOUND_RANGE, now)
            );

            if ((b == null || b.Sound < 0) && !force && now < _bindDeadline && World.Particles.WaitsForSound(_bindParticle, Graphic, _bindType))
            {
                return;
            }

            _bindPending = false;
            ParticleBinding = b;

            // Attached on the first UpdateParticleAttachment, not here: a moving effect only gets
            // its flight angle in its first Update, and the sprite rotates about its corner, so an
            // anchor taken now would jump a sprite-width backwards next frame. The trail reads that
            // jump as velocity and throws particles back toward the caster.
            _attachPending = b?.Attach != null;
        }

        /// <summary>Called by the effect manager after <see cref="Update"/> so the particles follow the sprite.</summary>
        public void UpdateParticleAttachment()
        {
            if (_bindPending)
            {
                ResolveBinding(false);

                if (_bindPending)
                {
                    return;
                }
            }

            if (_attachPending)
            {
                _attachPending = false;
                _particles = World.Particles.Attach(ParticleBinding.Attach, GetParticleAnchor());

                return;
            }

            if (_particles.IsValid)
            {
                World.Particles.Move(_particles, GetParticleAnchor());
            }
        }

        /// <summary>Plays the binding's impact effect (or the server's explode particle binding) on the target.</summary>
        protected void PlayImpactParticles()
        {
            if (_bindPending)
            {
                ResolveBinding(true);
            }

            string impact = ParticleBinding?.Impact;
            float height = ParticleBinding?.ImpactHeight ?? 0f;

            if (impact == null && _explodeParticle != 0)
            {
                BindingDefinition explode = World.Particles.FindBinding(_explodeParticle, 0, BindingEffectType.Any);
                impact = explode?.Impact ?? explode?.Attach;
                height = explode?.ImpactHeight ?? 0f;
            }

            if (impact == null)
            {
                return;
            }

            (ushort x, ushort y, sbyte z) = GetTarget();
            World.Particles.Play(impact, new Vector3(x, y, z + ImpactLift(height)));
        }

        /// <summary>How high over the target's tile the impact plays, from the height in its binding.</summary>
        protected virtual float ImpactLift(float height) => height;

        /// <summary>
        /// True when the particle effect should run out its own duration after the sprite ends,
        /// rather than stop with it. A trail stops with its sprite; a spell's burst on a target
        /// plays out even when the server's sprite is a single frame.
        /// </summary>
        protected virtual bool ParticlesOutliveSprite => false;

        private void StopParticles()
        {
            if (ParticlesOutliveSprite && (_bindPending || _attachPending))
            {
                // The sprite ended before its particles attached (a one-frame sprite, or one
                // still waiting for its sound): play them where it was, to run their duration.
                if (_bindPending)
                {
                    ResolveBinding(true);
                }

                if (_attachPending)
                {
                    _attachPending = false;
                    World.Particles.Play(ParticleBinding.Attach, GetParticleAnchor());
                }
            }

            if (_particles.IsValid)
            {
                if (ParticlesOutliveSprite)
                {
                    World.Particles.Release(_particles);
                }
                else
                {
                    World.Particles.Stop(_particles);
                }
            }

            _particles = default;
            _attachPending = false;
            _bindPending = false;
            ParticleBinding = null;
            _explodeParticle = 0;
        }

        /// <summary>
        /// World position of the sprite's visual centre, lifted to the binding's height.
        /// </summary>
        protected virtual Vector3 GetParticleAnchor()
        {
            Vector2 middle = SpriteMiddle();
            BindingDefinition b = ParticleBinding;

            if (b != null)
            {
                middle.X += b.Offset.X;
                middle.Y += b.Offset.Y;
            }

            return ParticleSystem.ScreenToWorld(middle.X, middle.Y, Z + (b?.Height ?? 0f));
        }

        /// <summary>
        /// The sprite's visual centre on screen, the camera left out. Mirrors GameEffectView/DrawStaticRotated,
        /// which rotates the sprite about its top-left corner, so the particles stay on the visible sprite.
        /// </summary>
        protected virtual Vector2 SpriteMiddle()
        {
            // Tile centre in absolute screen space, plus the effect's sub-tile offset.
            float sx = (X - Y) * 22f + Offset.X;
            float sy = (X + Y) * 22f - Z * 4f + Offset.Y + Offset.Z;

            ushort graphic = AnimationGraphic != 0xFFFF ? AnimationGraphic : Graphic;
            ref readonly var art = ref Client.Game.UO.Arts.GetArt(graphic);

            if (art.Texture != null)
            {
                float w = art.UV.Width;
                float h = art.UV.Height;
                float pivotX = sx - w * 0.5f;
                float pivotY = sy + 22f - h;
                float s = MathF.Sin(AngleToTarget);
                float c = MathF.Cos(AngleToTarget);
                float cx = w * 0.5f;
                float cy = h * 0.5f;

                sx = pivotX + cx * c - cy * s;
                sy = pivotY + cx * s + cy * c;
            }

            return new Vector2(sx, sy);
        }
    }
}
