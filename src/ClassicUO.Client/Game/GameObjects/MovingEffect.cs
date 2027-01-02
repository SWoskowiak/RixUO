// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Managers;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// Something that flies from one place to another, an arrow or a fireball. It leaves the hands of whoever sent
    /// it and goes for the middle of the target's body. The server only tells who and whom.
    /// </summary>
    internal sealed class MovingEffect : GameEffect
    {
        public MovingEffect
        (
            World world,
            EffectManager manager,
            uint src,
            uint trg,
            ushort xSource,
            ushort ySource,
            sbyte zSource,
            ushort xTarget,
            ushort yTarget,
            sbyte zTarget,
            ushort graphic,
            ushort hue,
            bool fixedDir,
            int duration,
            byte speed
        ) : base(world, manager, graphic, hue, 0, speed)
        {
            FixedDir = fixedDir;

            // we override interval time with speed
            var d = Constants.ITEM_EFFECT_ANIMATION_DELAY * 2;

            IntervalInMs = (uint)(d + (speed * d));

            Entity source = World.Get(src);

            if (SerialHelper.IsValid(src) && source != null)
            {
                SetSource(source);
            }
            else
            {
                SetSource(xSource, ySource, zSource);
            }


            Entity target = World.Get(trg);

            // something in a bag has no place of its own
            if (SerialHelper.IsValid(trg) && target != null && target is not Item { OnGround: false })
            {
                SetTarget(target);
            }
            else
            {
                SetTarget(xTarget, yTarget, zTarget);
            }

            Launch();
            World.Blows.Flies(this, graphic, source, target);
        }

        public readonly bool FixedDir;

        // Where the sprite's middle is on screen (camera left out), and over which spot of the ground.
        private Vector2 _at;
        private Vector3 _ground;

        // Where it is headed, the same way. Kept from the last frame the target was there.
        private Vector2 _goal;
        private Vector3 _goalGround;
        private float _goalLift;

        private bool _started, _arrived;

        public override void Update()
        {
            base.Update();

            if (IsDestroyed)
            {
                return;
            }

            if (_arrived)
            {
                RemoveMe();

                return;
            }

            FindGoal();

            if (!_started)
            {
                // the first frame shows it leaving the hands
                _started = true;
                TurnToGoal();

                return;
            }

            TurnToGoal();

            float part = ProjectileFlight.Step(Vector2.Distance(_at, _goal), IntervalInMs * Time.Delta, out _arrived);
            _at = Vector2.Lerp(_at, _goal, part);
            _ground = Vector3.Lerp(_ground, _goalGround, part);
            Place();
        }

        private void Launch()
        {
            _ground = new Vector3(X, Y, Z);
            _at = ProjectileFlight.OnScreen(_ground);

            FindGoal();

            if (Source is Mobile shooter)
            {
                _at += ProjectileFlight.Hands(Body.Of(shooter), _goal - _at) + Walked(shooter);
            }

            Place();
        }

        private void FindGoal()
        {
            if (Target != null && Target.IsDestroyed)
            {
                SetTarget(Target.X, Target.Y, Target.Z);

                return;
            }

            if (Target == null && _goalLift != 0f)
            {
                return; // the target is gone, carry on to where it was
            }

            (ushort x, ushort y, sbyte z) = GetTarget();
            _goalGround = new Vector3(x, y, z);
            _goal = ProjectileFlight.OnScreen(_goalGround);

            if (Target is Mobile mobile)
            {
                _goalLift = Body.Of(mobile).Middle;
                _goal += Walked(mobile);
            }
            else if (Target is Item item)
            {
                _goalLift = item.IsCorpse ? 6f : Math.Max(1f, item.ItemData.Height * 2f);
            }

            _goal.Y -= _goalLift;
        }

        /// <summary>How far a creature is drawn from its tile while it walks.</summary>
        private static Vector2 Walked(Mobile mobile) => new Vector2(mobile.Offset.X, mobile.Offset.Y - mobile.Offset.Z);

        private void TurnToGoal()
        {
            Vector2 way = _goal - _at;

            // the pictures point left
            if (way != Vector2.Zero)
            {
                AngleToTarget = MathF.Atan2(-way.Y, -way.X);
            }
        }

        private void Place()
        {
            ushort x = (ushort)MathF.Round(_ground.X);
            ushort y = (ushort)MathF.Round(_ground.Y);
            sbyte z = (sbyte)MathF.Round(_ground.Z);

            if (x != X || y != Y || z != Z)
            {
                SetSource(x, y, z);
            }

            Vector2 offset = _at - ProjectileFlight.OnScreen(new Vector3(X, Y, Z));
            Offset.X = offset.X;
            Offset.Y = offset.Y;
            IsPositionChanged = true;
        }

        private void RemoveMe()
        {
            CreateExplosionEffect();
            PlayImpactParticles();

            Destroy();
        }

        // A binding that says nothing else has its impact at this height.
        private const float USUAL_IMPACT_HEIGHT = 6f;

        /// <summary>
        /// On a creature the usual height is where it was hit, on a dragon higher than on a rat, and other heights
        /// go up and down with it.
        /// </summary>
        protected override float ImpactLift(float height)
        {
            return Target is Mobile ? height / USUAL_IMPACT_HEIGHT * (_goalLift / 4f) : height;
        }

        protected override Vector2 SpriteMiddle() => _at;

        protected override void DrawSprite(UltimaBatcher2D batcher, int x, int y, Vector3 hue, float depth)
        {
            ref readonly var art = ref Client.Game.UO.Arts.GetArt(AnimationGraphic);

            if (art.Texture == null)
            {
                return;
            }

            // In front of the creatures on the tile it is over, behind the walls on the next.
            depth = MathF.Round(_ground.X) + MathF.Round(_ground.Y) + (127f + _ground.Z) * 0.01f + 1.4f;

            batcher.Draw
            (
                art.Texture,
                new Vector2(x + 22, y + 22),
                art.UV,
                hue,
                AngleToTarget,
                MiddleOf(Graphic),
                1f,
                SpriteEffects.None,
                depth
            );
        }

        private static readonly Dictionary<ushort, Vector2> _middles = new Dictionary<ushort, Vector2>();

        /// <summary>
        /// The middle of what is visible in a projectile's picture. Most sit off to one side in theirs, and some
        /// have a stray pixel in the corner, so it is the average place of the pixels.
        /// </summary>
        private static Vector2 MiddleOf(ushort graphic)
        {
            if (_middles.TryGetValue(graphic, out Vector2 middle))
            {
                return middle;
            }

            Rectangle uv = Client.Game.UO.Arts.GetArt(graphic).UV;
            middle = ProjectileFlight.MiddleOf(uv.Width, uv.Height, (x, y) => Client.Game.UO.Arts.PixelCheck(graphic, x, y));
            _middles[graphic] = middle;

            return middle;
        }
    }
}
