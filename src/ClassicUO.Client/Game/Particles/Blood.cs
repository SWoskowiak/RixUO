// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>What someone carries on from a pool.</summary>
    /// <param name="Left">Bloody steps they have yet to take.</param>
    /// <param name="Last">Where a foot of theirs last came down while there were pools, and whether that was in one.</param>
    internal readonly record struct BloodyFeet(Color Colour, int Left, Vector3 Last, bool InPool);

    /// <summary>The pool where something with blood in it dies, and the prints of whoever goes through it.</summary>
    internal sealed class Blood
    {
        /// <summary>The effect of what bleeds (hits.json): what gives off anything else leaves no pool.</summary>
        public const string EFFECT = "combat_blood";

        /// <summary>So many steps after a pool are bloody.</summary>
        public const int STEPS = 6;

        // How long after the death it starts to run out (seconds): the body falls first.
        private const float FALLS = 0.5f;

        // The radius of a person's pool, and of the smallest and the largest (tiles).
        private const float PERSON = 0.6f, LEAST = 0.22f, LARGEST = 1.3f;

        // So much of it is blood nearly all the way round; and how far over or under it (z) a foot still is in it.
        private const float WET = 0.95f, HIGH = 5f;

        // Nobody gets farther from one step to the next, in tiles.
        private const float STRIDE = 6f;

        private readonly record struct Pool(Vector3 At, float Radius, Color Colour, float Since);

        // So long (seconds) a corpse may take to show up; after that the pool is where they died.
        private const float WAITS = 1.5f;

        private readonly record struct Dead(uint Corpse, Vector3 At, float Radius, Color Colour, uint Since);

        private readonly World _world;
        private readonly ParticleSystem _particles;
        private readonly List<Pool> _pools = new List<Pool>();
        private readonly List<Dead> _dead = new List<Dead>();

        public Blood(World world, ParticleSystem particles)
        {
            _world = world;
            _particles = particles;
        }

        public BloodStains Stains { get; } = new BloodStains();

        private bool IsOn => (_particles.Off & EffectKind.Combat) == 0;

        public void Update(float dt)
        {
            if (!IsOn)
            {
                Clear();
            }

            Look();
            Stains.Update(dt);
            _pools.RemoveAll(p => Stains.IsEmpty || Stains.Now - p.Since > BloodStains.POOL_LASTS);
        }

        public void Clear()
        {
            Stains.Clear();
            _pools.Clear();
            _dead.Clear();
        }

        /// <summary>Someone died, and leaves this corpse.</summary>
        public void Died(Mobile who, uint corpse)
        {
            if (!IsOn || who.IsDestroyed || _world.Blows.BloodOf(who) is not { } colour)
            {
                return;
            }

            // Where the last step they are on leads.
            var at = new Vector3(who.X, who.Y, who.Z);

            if (who.Steps.Count != 0)
            {
                ref Mobile.Step last = ref who.Steps.Back();
                at = new Vector3(last.X, last.Y, last.Z);
            }

            Body body = Body.Of(who);
            float radius = Math.Clamp(PERSON * MathF.Sqrt(body.Height * body.Width / (Body.Person.Height * Body.Person.Width)), LEAST, LARGEST);
            _dead.Add(new Dead(corpse, at, radius, colour, Time.Ticks));
        }

        // Servers tell of the corpse a little after the death, and only that says where and which way it lies.
        private void Look()
        {
            for (int i = _dead.Count - 1; i >= 0; i--)
            {
                Dead d = _dead[i];
                float since = (Time.Ticks - d.Since) / 1000f;
                Item corpse = _world.Items.Get(d.Corpse) is { IsDestroyed: false, IsCorpse: true, OnGround: true } found ? found : null;

                if (corpse == null && since < WAITS)
                {
                    continue;
                }

                _dead.RemoveAt(i);
                Vector3 at = corpse == null ? d.At : new Vector3(new Vector2(corpse.X, corpse.Y) + Lies(corpse), corpse.Z);
                Spill(at, d.Radius, d.Colour, Math.Max(0f, FALLS - since));
            }
        }

        // Where the middle of a corpse is, in tiles from the middle of its own: as ItemView.DrawCorpse draws it, once it has fallen.
        private static Vector2 Lies(Item corpse)
        {
            if (Client.Game?.UO?.Animations is not { } animations)
            {
                return Vector2.Zero;
            }

            ushort graphic = corpse.GetGraphicForAnimation();
            animations.ConvertBodyIfNeeded(ref graphic, isCorpse: true);
            byte group = Client.Game.UO.FileManager.Animations.GetDeathAction(graphic, animations.GetAnimFlags(graphic), animations.GetAnimType(graphic), corpse.UsedLayer);
            byte way = (byte)((byte)corpse.Layer & 7);
            bool mirror = false;
            animations.GetAnimDirection(ref way, ref mirror);

            if (graphic >= animations.MaxAnimationCount || animations.GetAnimationFrames(graphic, group, way, out _, out _, isCorpse: true) is not { Length: > 0 } frames)
            {
                return Vector2.Zero;
            }

            SpriteInfo last = frames[^1];
            float aside = last.UV.Width * 0.5f - last.Center.X;

            // The ground is under the middle of the picture, by some of how thick the body is.
            float down = -last.UV.Height * (0.5f - THICK) - last.Center.Y - UP;
            Vector2 off = Footsteps.Tiles(new Vector2(mirror ? -aside : aside, down));

            return off.Length() > MOST_ASIDE ? Vector2.Normalize(off) * MOST_ASIDE : off;
        }

        // A share of its height; pixels everyone is drawn up; tiles.
        private const float THICK = 0.1f, UP = 3f, MOST_ASIDE = 2.5f;

        internal void Spill(Vector3 at, float radius, Color colour, float delay)
        {
            Stains.AddPool(at, radius, colour, delay);
            _pools.Add(new Pool(at, radius, colour, Stains.Now + delay));
        }

        /// <summary>Whether their steps matter here: there are pools to go through, or they are bloody from one.</summary>
        public bool Marks(Mobile who) => _pools.Count != 0 || who.BloodyFeet.Left > 0 && IsOn;

        /// <summary>A foot of theirs comes down. How bloody a print it leaves, 0..1; the colour is in <see cref="Mobile.BloodyFeet"/>.</summary>
        public float Step(Mobile who, Vector3 foot)
        {
            (who.BloodyFeet, float strength) = Step(who.BloodyFeet, foot);

            return strength;
        }

        internal (BloodyFeet, float) Step(BloodyFeet feet, Vector3 foot)
        {
            // Someone on the run may have gone right over it since their last step.
            Vector3 from = feet.Last;
            bool leapt = !feet.InPool && from != Vector3.Zero && (Flat(foot) - Flat(from)).Length() < STRIDE;

            foreach (Pool pool in _pools)
            {
                if (Stains.Now < pool.Since || Math.Abs(pool.At.Z - foot.Z) > HIGH)
                {
                    continue;
                }

                float reach = pool.Radius * WET;

                if (Vector2.Distance(Flat(pool.At), Flat(foot)) < reach)
                {
                    // A print would not show in it.
                    return (new BloodyFeet(pool.Colour, STEPS, foot, true), 0f);
                }

                if (leapt && Distance(Flat(pool.At), Flat(from), Flat(foot)) < reach)
                {
                    feet = new BloodyFeet(pool.Colour, STEPS, foot, false);
                }
            }

            return (feet with { Left = Math.Max(0, feet.Left - 1), Last = foot, InPool = false }, StrengthOf(feet.Left));
        }

        /// <summary>How bloody the print of a step is with so many left: the first two fully, then a little less each.</summary>
        internal static float StrengthOf(int left) => left <= 0 ? 0f : Math.Min(1f, 1f - (STEPS - 1 - left) * 0.17f);

        private static Vector2 Flat(Vector3 v) => new Vector2(v.X, v.Y);

        // From a point to the line between two others.
        private static float Distance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 way = b - a;
            float length = way.LengthSquared();
            float along = length > 0f ? Math.Clamp(Vector2.Dot(p - a, way) / length, 0f, 1f) : 0f;

            return Vector2.Distance(p, a + way * along);
        }
    }
}
