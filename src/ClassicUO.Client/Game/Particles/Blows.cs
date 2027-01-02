// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>What a body gives off when it is struck (Data/Particles/hits.json).</summary>
    internal sealed class HitDefinition
    {
        public string Effect;

        /// <summary>The colour of it; null for the effect's own.</summary>
        public Color? Colour;

        /// <summary>It takes its colours from the creature, as it is hued.</summary>
        public bool Own;
    }

    /// <summary>
    /// Shows blows that hit: blood, or what else the one who is hit is made of. Servers do not say who was hit by what, so a hit is someone
    /// next to the victim who just swung at it, or an arrow on its way to it, and then the victim flinching, losing health or taking damage.
    /// Spells are neither.
    /// </summary>
    internal sealed class Blows
    {
        // What the server sends about a blow comes at once, or soon after the swing (milliseconds).
        private const uint SWING_FOR = 700;

        // How far into the swing the weapon gets there.
        private const uint LANDS_AFTER = ActionPace.BLOW_LANDS;

        // An arrow that never gets there (milliseconds).
        private const uint ARROW_FOR = 3000;

        // Arrows and crossbow bolts.
        private const ushort ARROW = 0x0F42, BOLT = 0x1BFE;

        // A blow is told of in up to three ways: what comes within this is the same one.
        private const uint SAME_BLOW = 150;

        // The longest weapons, and a step since.
        private const int REACH = 3;

        // Tiles per second of what flies along with a blow at "inherit" 1.
        private const float FORCE = 2f;

        private const int COLOURS = 24;

        // Bits in the creature's own colours are this much lighter, to be seen against it.
        private const float LIGHTER = 1.35f;

        private struct Swing
        {
            public uint Time;
            public bool Spent;
        }

        private struct Shot
        {
            public uint Time;
            public GameEffect Arrow;
            public Vector3 From;
        }

        private struct Landing
        {
            /// <summary>It lands when this does; null for a blow.</summary>
            public GameEffect Arrow;

            public uint Victim, At;
            public Vector3 Place, Way;
            public HitDefinition Hit;
            public Color[] Tints;

            /// <summary>What it did, as the server said, and as the victim's health tells; 0 if not known.</summary>
            public float Damage, Lost;
        }

        private readonly World _world;
        private readonly ParticleSystem _particles;
        private readonly Dictionary<uint, Swing> _swings = new Dictionary<uint, Swing>();
        private readonly Dictionary<uint, Shot> _shots = new Dictionary<uint, Shot>();
        private readonly Dictionary<uint, uint> _struck = new Dictionary<uint, uint>();
        private readonly List<Landing> _landing = new List<Landing>();
        private readonly Dictionary<(ushort graphic, ushort hue), Color[]> _colours = new Dictionary<(ushort, ushort), Color[]>();
        private readonly Random _random = new Random();

        public Blows(World world, ParticleSystem particles)
        {
            _world = world;
            _particles = particles;
        }

        /// <summary>Blows seen, those that hit, and those something flew off at, since the start.</summary>
        public int Swings { get; private set; }
        public int Hits { get; private set; }
        public int Shown { get; private set; }

        /// <summary>Something flies at someone.</summary>
        public void Flies(GameEffect arrow, ushort graphic, Entity from, Entity at)
        {
            if (graphic is ARROW or BOLT && from != null && at is Mobile)
            {
                _shots[at.Serial] = new Shot { Time = Time.Ticks, Arrow = arrow, From = new Vector3(from.X, from.Y, 0f) };
                Swings++;
            }
        }

        /// <summary>The server had someone move: a blow, or flinching from one.</summary>
        public void Moved(Mobile mobile, byte group)
        {
            Moved(mobile, Of(Client.Game.UO.FileManager.Animations.GetGroupIndex(mobile.Graphic, Client.Game.UO.Animations.GetAnimType(mobile.Graphic)), group));
        }

        internal void Moved(Mobile mobile, Move move)
        {
            switch (move)
            {
                case Move.Blow:
                    _swings[mobile.Serial] = new Swing { Time = Time.Ticks };
                    Swings++;

                    break;

                case Move.Flinch:
                    Struck(mobile);

                    break;
            }
        }

        internal enum Move { Other, Blow, Flinch }

        /// <summary>What kind of move an animation is. Bows, crossbows and spells are others.</summary>
        internal static Move Of(AnimationGroups groups, byte group)
        {
            return groups switch
            {
                AnimationGroups.People => (PeopleAnimationGroup)group switch
                {
                    >= PeopleAnimationGroup.AttackOnehanded and <= PeopleAnimationGroup.AttackTwohandedJab => Move.Blow,
                    PeopleAnimationGroup.OnmountAttack or PeopleAnimationGroup.OnmountSlapHorse or PeopleAnimationGroup.AttackUnarmedAndWalk => Move.Blow,
                    PeopleAnimationGroup.GetHit => Move.Flinch,
                    _ => Move.Other
                },
                AnimationGroups.High => (HighAnimationGroup)group switch
                {
                    >= HighAnimationGroup.Attack1 and <= HighAnimationGroup.Attack3 => Move.Blow,
                    HighAnimationGroup.Stumble or HighAnimationGroup.GetHit1 or HighAnimationGroup.GetHit2 or HighAnimationGroup.GetHit3 => Move.Flinch,
                    _ => Move.Other
                },

                // Servers have animals flinch with their third attack.
                AnimationGroups.Low => (LowAnimationGroup)group switch
                {
                    LowAnimationGroup.Attack1 or LowAnimationGroup.Attack2 => Move.Blow,
                    LowAnimationGroup.Attack3 => Move.Flinch,
                    _ => Move.Other
                },
                _ => Move.Other
            };
        }

        /// <summary>The health of others goes to 25 or 100, whatever they have: that is then a share of this much.</summary>
        private const float HEALTH = 100f;

        /// <summary>Someone has less health than before.</summary>
        public void Weakened(Entity entity, int lost)
        {
            Struck(entity, lost: entity.HitsMax is 25 or 100 ? lost * HEALTH / entity.HitsMax : lost);
        }

        /// <summary>Someone was hurt, by a blow or by something else: by so much, or so much health, where that is known.</summary>
        public void Struck(Entity entity, float damage = 0f, float lost = 0f)
        {
            if (entity is not Mobile victim || victim.IsDestroyed || victim.IsDead)
            {
                return;
            }

            if (_struck.TryGetValue(victim.Serial, out uint last) && Time.Ticks - last < SAME_BLOW)
            {
                // The same blow is told of in more than one way.
                int at = _landing.FindLastIndex(l => l.Victim == victim.Serial);

                if (at >= 0)
                {
                    Landing known = _landing[at];
                    _landing[at] = known with { Damage = known.Damage + damage, Lost = known.Lost + lost };
                }

                return;
            }

            Mobile by = StruckBy(victim);
            Swing swing = by == null ? default : _swings[by.Serial];
            Vector3 from;

            if (_shots.Remove(victim.Serial, out Shot shot) && Time.Ticks - shot.Time <= SWING_FOR && (by == null || shot.Time >= swing.Time))
            {
                from = shot.From;
            }
            else if (by != null)
            {
                from = new Vector3(by.X, by.Y, 0f);
                shot = default;
                _swings[by.Serial] = swing with { Spent = true };
            }
            else
            {
                return;
            }

            _struck[victim.Serial] = Time.Ticks;
            Hits++;
            HitDefinition hit = HitOf(victim.Graphic);

            if (hit == null || !_particles.HasEffect(hit.Effect))
            {
                return;
            }

            var way = new Vector3(victim.X, victim.Y, 0f) - from;

            _landing.Add(new Landing
            {
                Victim = victim.Serial,
                Arrow = shot.Arrow,
                At = shot.Arrow != null ? Time.Ticks + ARROW_FOR : Math.Max(Time.Ticks, swing.Time + LANDS_AFTER),
                Place = PlaceOf(victim),
                Way = way == Vector3.Zero ? way : Vector3.Normalize(way) * FORCE,
                Hit = hit,
                Tints = hit.Own ? ColoursOf(victim) : hit.Colour is { } colour ? new[] { colour } : null,
                Damage = damage,
                Lost = lost
            });
        }

        // So much damage for each drop, and the most drops.
        private const float DAMAGE_A_DROP = 2f;
        private const int MOST_DROPS = 60;

        /// <summary>How many drops a blow gives; 0 where what it did is not known, for as many as the effect has of itself.</summary>
        internal static int DropsFor(float damage) => damage <= 0f ? 0 : Math.Clamp((int)(damage / DAMAGE_A_DROP), 1, MOST_DROPS);

        /// <summary>The colour of their blood; null for what has none.</summary>
        public Color? BloodOf(Mobile who)
        {
            return HitOf(who.Graphic) is { Effect: Blood.EFFECT } hit
                ? (hit.Own && ColoursOf(who) is { } own ? own[0] : hit.Colour) ?? _particles.TintOf(Blood.EFFECT)
                : null;
        }

        /// <summary>Plays what lands now.</summary>
        public void Update()
        {
            for (int i = _landing.Count - 1; i >= 0; i--)
            {
                Landing l = _landing[i];

                if (Time.Ticks < l.At && l.Arrow is not { IsDestroyed: true })
                {
                    continue;
                }

                _landing.RemoveAt(i);

                // A blow that kills leaves nobody there.
                Vector3 place = _world.Mobiles.Get(l.Victim) is { IsDestroyed: false } victim ? PlaceOf(victim) : l.Place;
                _particles.Strike(l.Hit.Effect, place, l.Way, l.Tints, DropsFor(l.Damage > 0f ? l.Damage : l.Lost));
                Shown++;
            }

            if (_swings.Count + _struck.Count + _shots.Count > 64)
            {
                foreach ((uint serial, Shot shot) in _shots)
                {
                    if (Time.Ticks - shot.Time > SWING_FOR)
                    {
                        _shots.Remove(serial);
                    }
                }

                foreach ((uint serial, Swing swing) in _swings)
                {
                    if (Time.Ticks - swing.Time > SWING_FOR)
                    {
                        _swings.Remove(serial);
                    }
                }

                foreach ((uint serial, uint at) in _struck)
                {
                    if (Time.Ticks - at > SAME_BLOW)
                    {
                        _struck.Remove(serial);
                    }
                }
            }
        }

        public void Clear()
        {
            _swings.Clear();
            _shots.Clear();
            _struck.Clear();
            _landing.Clear();
        }

        // Who near the victim swung last; rather one who faces it.
        private Mobile StruckBy(Mobile victim)
        {
            Mobile best = null;
            long score = long.MinValue;

            foreach ((uint serial, Swing swing) in _swings)
            {
                if (swing.Spent || serial == victim.Serial || Time.Ticks - swing.Time > SWING_FOR || _world.Mobiles.Get(serial) is not { IsDestroyed: false } m)
                {
                    continue;
                }

                if (Math.Max(Math.Abs(m.X - victim.X), Math.Abs(m.Y - victim.Y)) > REACH)
                {
                    continue;
                }

                bool faces = (m.Direction & Direction.Mask) == DirectionHelper.GetDirectionAB(m.X, m.Y, victim.X, victim.Y);
                long s = (faces ? SWING_FOR : 0) - (long)(Time.Ticks - swing.Time);

                if (s > score)
                {
                    (best, score) = (m, s);
                }
            }

            return best;
        }

        // The middle of its body, where it is on its way from tile to tile.
        private static Vector3 PlaceOf(Mobile m)
        {
            float across = m.Offset.X / 22f, down = m.Offset.Y / 22f;

            return new Vector3(m.X + (down + across) * 0.5f, m.Y + (down - across) * 0.5f, m.Z + (m.Offset.Z + Body.Of(m).Middle) / 4f);
        }

        // By its body, or else by the one the client draws in its place (Body.def), or what most have.
        private HitDefinition HitOf(ushort graphic)
        {
            HitTable hits = _particles.Hits;

            if (hits.ByBody.TryGetValue(graphic, out HitDefinition hit))
            {
                return hit;
            }

            Client.Game?.UO?.Animations?.ConvertBodyIfNeeded(ref graphic);

            return hits.ByBody.TryGetValue(graphic, out hit) ? hit : hits.Default;
        }

        // Some of the colours it is drawn in, but not its dark outline.
        private Color[] ColoursOf(Mobile m)
        {
            ushort graphic = m.GetGraphicForAnimation();

            if (_colours.TryGetValue((graphic, m.Hue), out Color[] colours))
            {
                return colours;
            }

            var found = new List<Color>();

            if (Client.Game.UO.Animations.TryGetPixels(graphic, 0, 0, out uint[] pixels, out ushort hue))
            {
                bool partial = (m.Hue & 0x8000) != 0;
                hue = (m.Hue & 0x7FFF) != 0 ? (ushort)(m.Hue & 0x7FFF) : hue;
                HuesLoader hues = Client.Game.UO.FileManager.Hues;

                for (int tries = COLOURS * 40; tries > 0 && found.Count < COLOURS; tries--)
                {
                    uint pixel = pixels[_random.Next(pixels.Length)];

                    if (pixel == 0)
                    {
                        continue;
                    }

                    if (hue != 0)
                    {
                        // Back to the 16 bits it has in the file.
                        var c16 = (ushort)((pixel & 0xF8) << 7 | (pixel >> 8 & 0xF8) << 2 | (pixel >> 16 & 0xF8) >> 3);
                        pixel = partial ? hues.GetPartialHueColor(c16, hue) : hues.GetColor(c16, hue);
                    }

                    var colour = new Color((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));

                    if (Math.Max(colour.R, Math.Max(colour.G, colour.B)) > 50)
                    {
                        found.Add(new Color(colour.ToVector3() * LIGHTER));
                    }
                }
            }

            return _colours[(graphic, m.Hue)] = found.Count == 0 ? null : found.ToArray();
        }
    }

    /// <summary>What each body gives off when it is struck.</summary>
    internal sealed class HitTable
    {
        public static readonly HitTable None = new HitTable();

        /// <summary>For bodies that are not in the list; null for nothing.</summary>
        public HitDefinition Default;

        public readonly Dictionary<ushort, HitDefinition> ByBody = new Dictionary<ushort, HitDefinition>();
    }
}
