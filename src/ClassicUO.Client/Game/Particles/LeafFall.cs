// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Materials;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Now and then a leaf falls from one of the trees in view and lies on the ground (Data/Particles/effects/leaf_fall.json), and some
    /// lie there already where one comes to. Whoever walks by stirs them, see <see cref="ParticleSystem.SetWalkers"/>.
    /// </summary>
    internal sealed class LeafFall
    {
        public const string EFFECT = "leaf_fall";

        // The most leaves that lie about in a block of 8 by 8 tiles, however many trees are in it, and the trees it takes for half of that.
        private const float MOST_LYING = 54f;
        private const float HALF_AT = 2f;

        private const int BLOCK = 8;

        // How often to look for trees (seconds), and how far outside the view (pixels) blocks are taken on, and given up again.
        private const float LOOK_EVERY = 0.25f;
        private const int NEAR = 300, FAR = 900;

        // So near to an evergreen (tiles) lie no leaves, of its neighbours either; and how often to look for another place.
        private const float CLEAR = 2.5f;
        private const int TRIES = 4;

        // Places in a tree's art that leaves come from.
        private const int PLACES = 48;

        // What leaves turn to before they fall, more or less of it.
        private static readonly Vector3[] Withered = { new Vector3(0.74f, 0.55f, 0.18f), new Vector3(0.63f, 0.36f, 0.14f), new Vector3(0.60f, 0.58f, 0.20f) };
        private const float WITHERED_LEAST = 0.25f, WITHERED_MOST = 0.9f;

        private sealed class Grove
        {
            public readonly List<(int x, int y, int z, ushort graphic)> Trees = new List<(int, int, int, ushort)>();
            public readonly List<Vector2> Evergreens = new List<Vector2>();

            /// <summary>How many leaves lie about in it, on average.</summary>
            public float Lying => MOST_LYING * Trees.Count / (Trees.Count + HALF_AT);
        }

        // A spot of leaves in a tree's art: pixels from the middle of its tile, and its colour.
        private readonly record struct Spot(float Across, float Up, Vector3 Colour);

        /// <summary>For the particlestats command.</summary>
        public override string ToString()
        {
            int trees = 0;

            foreach (Grove grove in _groves.Values)
            {
                trees += grove.Trees.Count;
            }

            return $"{trees} trees near, {_particles.CountOf(EffectKind.Leaves)} leaves";
        }

        private readonly World _world;
        private readonly ParticleSystem _particles;
        private readonly Random _random = new Random();
        private readonly Dictionary<(int x, int y), Grove> _groves = new Dictionary<(int x, int y), Grove>();
        private readonly Dictionary<ushort, Spot[]> _spots = new Dictionary<ushort, Spot[]>();
        private readonly List<(int x, int y)> _gone = new List<(int x, int y)>();
        private readonly List<Grove> _new = new List<Grove>();
        private readonly List<(int x, int y, int z, ushort graphic)> _shaken = new List<(int, int, int, ushort)>();
        private int _map = -1, _clears = -1;
        private float _look, _due, _next = 1f;

        public LeafFall(World world, ParticleSystem particles)
        {
            _world = world;
            _particles = particles;
        }

        /// <summary>Whether leaves fall from a static: the leaves of a tree, where they are a piece of their own, that loses them. Not needles.</summary>
        public static bool Sheds(string name, TileFlag flags)
        {
            return (flags & TileFlag.Foliage) != 0 && (Has(name, "leaves") || Has(name, "tree")) && !IsEvergreen(name, flags);
        }

        /// <summary>Whether a static is what is green of a tree that keeps it: cedars, cypresses, yews and pines.</summary>
        public static bool IsEvergreen(string name, TileFlag flags) =>
            (flags & TileFlag.Foliage) != 0 && (Has(name, "needles") || Has(name, "cypress") || Has(name, "cedar") || Has(name, "yew") || Has(name, "pine"));

        private static bool Has(string name, string word) => name != null && name.Contains(word, StringComparison.OrdinalIgnoreCase);

        public void Update(float dt)
        {
            if (!_particles.HasEffect(EFFECT) || WorldTilePieces.TreesAreStumps || _world.Map == null || _world.Player == null)
            {
                if (_groves.Count != 0)
                {
                    _groves.Clear();
                    _particles.Drop(EffectKind.Leaves);
                }

                return;
            }

            if (_map != _world.MapIndex || _clears != _particles.Clears)
            {
                // Another facet, or all particles are gone: so are those that lay here.
                (_map, _clears) = (_world.MapIndex, _particles.Clears);
                _groves.Clear();
                _particles.Drop(EffectKind.Leaves);
            }

            _look -= dt;

            if (_look <= 0f && _particles.View.Width > 0)
            {
                _look = LOOK_EVERY;
                Look();
            }

            Shed(dt);
            _particles.SetWalkers(_world.Walkers.Now);
        }

        // Takes on the blocks that come near the view, with what lies there, and gives up those far from it.
        private void Look()
        {
            Rectangle near = _particles.View, far = near;
            near.Inflate(NEAR, NEAR);
            far.Inflate(FAR, FAR);
            _gone.Clear();

            foreach ((int x, int y) at in _groves.Keys)
            {
                if (!far.Contains(OnScreen(at.x, at.y)))
                {
                    _gone.Add(at);
                }
            }

            if (_gone.Count != 0)
            {
                _gone.ForEach(at => _groves.Remove(at));
                _particles.Kill(EffectKind.Leaves, (x, y) => _gone.Contains((x >> 3, y >> 3)));
            }

            // The view is a diamond on the map: a square of blocks around it, of which each is looked at.
            _new.Clear();
            int reach = (near.Width + near.Height) / (44 * BLOCK) / 2 + 1, px = _world.Player.X >> 3, py = _world.Player.Y >> 3;

            for (int y = py - reach; y <= py + reach; y++)
            {
                for (int x = px - reach; x <= px + reach; x++)
                {
                    if (x < 0 || y < 0 || _groves.ContainsKey((x, y)) || !near.Contains(OnScreen(x, y)) || _world.Map.GetChunk2(x, y, false) is not { } chunk || chunk.X != x || chunk.Y != y)
                    {
                        continue;
                    }

                    _new.Add(_groves[(x, y)] = Find(chunk));
                }
            }

            // Those of a block found before may lie where an evergreen of a new one stands.
            if (_new.Exists(g => g.Evergreens.Count != 0))
            {
                _particles.Kill(EffectKind.Leaves, (x, y) => IsByEvergreen(new Vector2(x, y)));
            }

            foreach (Grove grove in _new)
            {
                for (float left = grove.Lying; left > 0f; left--)
                {
                    if (left >= 1f || _random.NextSingle() < left)
                    {
                        Drop(grove, lying: true);
                    }
                }
            }
        }

        private bool IsByEvergreen(Vector2 at)
        {
            int bx = (int)at.X >> 3, by = (int)at.Y >> 3;

            for (int i = 0; i < 9; i++)
            {
                if (_groves.TryGetValue((bx + i % 3 - 1, by + i / 3 - 1), out Grove grove) && grove.Evergreens.Exists(tree => Vector2.DistanceSquared(tree, at) < CLEAR * CLEAR))
                {
                    return true;
                }
            }

            return false;
        }

        // The middle of a block, about where the ground is.
        private Point OnScreen(int x, int y) => new Point((x - y) * BLOCK * 22, (x + y + 1) * BLOCK * 22 - _world.Player.Z * 4);

        private static Grove Find(Chunk chunk)
        {
            var grove = new Grove();

            for (int i = 0; i < BLOCK * BLOCK; i++)
            {
                for (GameObject o = chunk.GetHeadObject(i & 7, i >> 3); o != null; o = o.TNext)
                {
                    if (o is not Static s || s.IsDestroyed)
                    {
                        continue;
                    }

                    if (Sheds(s.ItemData.Name, s.ItemData.Flags))
                    {
                        grove.Trees.Add((s.X, s.Y, s.Z, s.Graphic));
                    }
                    else if (IsEvergreen(s.ItemData.Name, s.ItemData.Flags))
                    {
                        grove.Evergreens.Add(new Vector2(s.X, s.Y));
                    }
                }
            }

            return grove;
        }

        // As many fall as fade away, so there are always about as many.
        private void Shed(float dt)
        {
            float all = 0f;

            foreach (((int x, int y), Grove grove) in _groves)
            {
                all += _particles.View.Contains(OnScreen(x, y)) ? grove.Lying : 0f;
            }

            _due += all * dt / Math.Max(1f, _particles.LifeOf(EFFECT));

            if (_due < _next)
            {
                return;
            }

            _due = 0f;
            _next = -MathF.Log(1f - _random.NextSingle());
            float pick = _random.NextSingle() * all;

            foreach (((int x, int y), Grove grove) in _groves)
            {
                if (_particles.View.Contains(OnScreen(x, y)) && (pick -= grove.Lying) < 0f)
                {
                    Drop(grove, lying: false);

                    return;
                }
            }
        }

        private void Drop(Grove grove, bool lying)
        {
            for (int tries = grove.Trees.Count == 0 ? 0 : TRIES; tries > 0 && !TryDrop(grove, lying); tries--)
            {
            }
        }

        /// <summary>So many come loose at once from the tree that stands there (<see cref="Plants.TreeSway.StandsAt"/>), as it is shaken.</summary>
        public void Shake(int x, int y, int leaves)
        {
            if (!_particles.HasEffect(EFFECT) || WorldTilePieces.TreesAreStumps || _world.Map == null)
            {
                return;
            }

            _shaken.Clear();

            // The leaves of the big ones are in strips, on tiles from a little left of their trunk to well right of it.
            for (int i = -2; i <= 9; i++)
            {
                if (x + i < 0 || y - i < 0)
                {
                    continue;
                }

                for (GameObject o = _world.Map.GetTile(x + i, y - i, false); o != null; o = o.TNext)
                {
                    if (o is Static { IsDestroyed: false } s && Sheds(s.ItemData.Name, s.ItemData.Flags) && Plants.TreeSway.StandsAt(s.Graphic, s.X, s.Y) == (x, y)
                        && Scenes.GameScene.IsFoliageVisibleAtSeason(ref s.ItemData, s.Graphic, _world.Season, _world.ClientFeatures.SeasonalGraphics))
                    {
                        _shaken.Add((s.X, s.Y, s.Z, s.Graphic));
                    }
                }
            }

            for (; leaves > 0 && _shaken.Count != 0; leaves--)
            {
                TryDrop(_shaken[_random.Next(_shaken.Count)], lying: false, shaken: true);
            }
        }

        private bool TryDrop(Grove grove, bool lying) => TryDrop(grove.Trees[_random.Next(grove.Trees.Count)], lying, shaken: false);

        private bool TryDrop((int x, int y, int z, ushort graphic) tree, bool lying, bool shaken)
        {
            (int x, int y, int z, ushort graphic) = tree;
            Spot[] spots = SpotsOf(graphic);

            if (spots.Length == 0)
            {
                return false;
            }

            // From that spot on the screen, but from nearer or farther leaves, for not all to land in a line.
            Spot spot = spots[_random.Next(spots.Length)];
            float back = _random.NextSingle() * 3f - 1.5f;
            var at = new Vector3(x + spot.Across / 44f + back, y - spot.Across / 44f + back, z + spot.Up / 4f + back * 11f);

            if (!shaken && IsByEvergreen(new Vector2(at.X, at.Y)))
            {
                return false;
            }

            float withers = MathHelper.Lerp(WITHERED_LEAST, WITHERED_MOST, _random.NextSingle());
            Vector3 colour = Vector3.Lerp(spot.Colour, Withered[_random.Next(Withered.Length)], withers) * (0.85f + 0.3f * _random.NextSingle());
            _particles.Spawn(EFFECT, at, new Color(colour), lying);

            return true;
        }

        private Spot[] SpotsOf(ushort graphic)
        {
            if (_spots.TryGetValue(graphic, out Spot[] spots))
            {
                return spots;
            }

            ArtInfo art = Client.Game.UO.FileManager.Arts.GetArt(graphic + 0x4000u);
            var found = new List<Spot>();

            for (int tries = PLACES * 20; tries > 0 && found.Count < PLACES && !art.Pixels.IsEmpty; tries--)
            {
                int i = _random.Next(art.Pixels.Length), px = i % art.Width, py = i / art.Width;
                uint pixel = art.Pixels[i];

                if (pixel != 0)
                {
                    // The art stands on the near corner of its tile, half a tile below its middle.
                    found.Add(new Spot(px + 0.5f - art.Width / 2f, art.Height - py - 22f, new Vector3(pixel & 0xFF, pixel >> 8 & 0xFF, pixel >> 16 & 0xFF) / 255f));
                }
            }

            return _spots[graphic] = found.ToArray();
        }
    }
}
