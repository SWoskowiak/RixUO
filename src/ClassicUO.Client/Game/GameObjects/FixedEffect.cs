// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Managers;
using ClassicUO.Game.Particles;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.GameObjects
{
    internal sealed class FixedEffect : GameEffect
    {
        public FixedEffect(World world, EffectManager manager, ushort graphic, ushort hue, int duration, byte speed)
            : base(world, manager, graphic, hue, duration, speed)
        {

        }

        public FixedEffect
        (
            World world,
            EffectManager manager,
            ushort sourceX,
            ushort sourceY,
            sbyte sourceZ,
            ushort graphic,
            ushort hue,
            int duration,
            byte speed
        ) : this(world, manager, graphic, hue, duration, speed)
        {
            SetSource(sourceX, sourceY, sourceZ);
        }

        public FixedEffect
        (
            World world,
            EffectManager manager,
            uint sourceSerial,
            ushort sourceX,
            ushort sourceY,
            sbyte sourceZ,
            ushort graphic,
            ushort hue,
            int duration,
            byte speed
        ) : this(world, manager, graphic, hue, duration, speed)
        {
            Entity source = World.Get(sourceSerial);

            if (source != null && SerialHelper.IsValid(sourceSerial))
            {
                SetSource(source);
            }
            else
            {
                SetSource(sourceX, sourceY, sourceZ);
            }
        }

        /// <summary>
        /// Fixed effects anchor at the feet of what they play on (the character a spell hit, or
        /// the tile), with the binding's height in z above them, not at the centre of the sprite's
        /// art: spell sprites differ in size, so a centre anchor would move from spell to spell.
        /// </summary>
        protected override bool ParticlesOutliveSprite => true;

        protected override Vector3 GetParticleAnchor()
        {
            float sx = (X - Y) * 22f + Offset.X;
            float sy = (X + Y) * 22f - Z * 4f + Offset.Y - Offset.Z;
            float z = Z + Offset.Z / 4f;
            BindingDefinition b = ParticleBinding;
            float height = b?.Height ?? 0f;

            if (b != null)
            {
                sx += b.Offset.X;
                sy += b.Offset.Y;
            }

            return ParticleSystem.ScreenToWorld(sx, sy - height * 4f, z + height);
        }

        public override void Update()
        {
            base.Update();

            if (!IsDestroyed)
            {
                (var x, var y, var z) = GetSource();

                if (Source != null)
                {
                    Offset = Source.Offset;
                }

                if (X != x || Y != y || Z != z)
                {
                    SetInWorldTile(x, y, z);
                }
            }
        }
    }
}