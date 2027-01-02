// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Particles;

namespace ClassicUO.Game.Plants
{
    /// <summary>
    /// Trees shake, and lose a few leaves, each time someone's axe lands in them. Servers only say that someone swings: who holds an axe
    /// and has a tree before them, and no foe, chops it. It goes by the swing as it is drawn, so a gather of three chops shakes it thrice.
    /// </summary>
    internal sealed class Chops
    {
        // How far away a tree can be chopped, in tiles.
        private const int REACH = 2;

        // So many leaves come loose each time.
        private const int LEAVES_LEAST = 2, LEAVES_MOST = 4;

        // How far the top goes (pixels): any tree's, and more for those that sway farther in the wind.
        private const float TOP = 2f, TOP_BY_LEAN = 0.4f;

        // How fast it goes to and fro (radians a second), how soon that dies down, and when it is over (seconds).
        private const float TREMBLES = 28f, CALMS = 5f, LASTS = 0.9f;

        private readonly record struct Shake(uint Since, float Top);

        private readonly World _world;
        private readonly Random _random = new Random();
        private readonly Dictionary<(int x, int y), Shake> _shakes = new Dictionary<(int x, int y), Shake>();

        public Chops(World world)
        {
            _world = world;
        }

        /// <summary>Whether a weapon of this name fells trees.</summary>
        internal static bool IsAxe(string name) =>
            name != null && !Has(name, "pick") && (Has(name, "axe") || Has(name, "hatchet"));

        private static bool Has(string name, string word) => name.Contains(word, StringComparison.OrdinalIgnoreCase);

        /// <summary>The frame in which a swing lands: in all of them the fifth of seven.</summary>
        internal static int LandsIn(int frames) => frames * 4 / 7;

        /// <summary>Someone shows another frame of a move the server had them make, of so many in the art.</summary>
        public void Frame(Mobile who, byte group, int frame, int frames)
        {
            if (frames < 2 || frame != LandsIn(frames) || who.IsDead || !HoldsAxe(who) || !Swings(who, group) || Fights(who))
            {
                return;
            }

            if (!Find(who, out Static tree))
            {
                return;
            }

            // First away from whoever chops it.
            int way = Math.Sign(tree.X - tree.Y - who.X + who.Y);
            (int x, int y) at = TreeSway.StandsAt(tree.Graphic, tree.X, tree.Y);
            _shakes[at] = new Shake(Time.Ticks, (TOP + TOP_BY_LEAN * TreeSway.Lean(tree.Graphic)) * (way == 0 ? 1 : way));
            _world.LeafFall.Shake(at.x, at.y, _random.Next(LEAVES_LEAST, LEAVES_MOST + 1));
        }

        private static bool HoldsAxe(Mobile who) =>
            who.FindItemByLayer(Layer.TwoHanded) is { } two && IsAxe(two.ItemData.Name) || who.FindItemByLayer(Layer.OneHanded) is { } one && IsAxe(one.ItemData.Name);

        private static bool Swings(Mobile who, byte group) =>
            Blows.Of(Client.Game.UO.FileManager.Animations.GetGroupIndex(who.Graphic, Client.Game.UO.Animations.GetAnimType(who.Graphic)), group) == Blows.Move.Blow;

        // Someone else stands where the axe goes.
        private bool Fights(Mobile who)
        {
            if (!who.InWarMode)
            {
                return false;
            }

            foreach (Mobile m in _world.Mobiles.Values)
            {
                if (m != who && !m.IsDestroyed && !m.IsDead && Far(who, m.X, m.Y) <= 1 && Turn(who, m.X, m.Y) <= 1)
                {
                    return true;
                }
            }

            return false;
        }

        private static int Far(Mobile who, int x, int y) => Math.Max(Math.Abs(x - who.X), Math.Abs(y - who.Y));

        // How far someone would have to turn to face a tile, in eighths.
        private static int Turn(Mobile who, int x, int y)
        {
            if (x == who.X && y == who.Y)
            {
                return 0;
            }

            int turn = ((int)DirectionHelper.GetDirectionAB(who.X, who.Y, x, y) - (int)(who.Direction & Direction.Mask)) & 7;

            return Math.Min(turn, 8 - turn);
        }

        /// <summary>How well a tree fits as the one that is chopped, the least best; null if it does not at all.</summary>
        /// <param name="turn">How far off the way they face it is, in eighths.</param>
        /// <param name="targeted">The player targeted it last: it may be from before.</param>
        internal static int? Fits(int turn, int far, bool targeted) =>
            far > REACH || turn > 1 && !targeted ? null : turn * 4 + far * 2 - (targeted ? 5 : 0);

        private bool Find(Mobile who, out Static tree)
        {
            tree = null;
            int best = int.MaxValue;
            LastTargetInfo last = who == _world.Player ? _world.TargetManager.LastTargetInfo : null;

            for (int i = 0; i < (2 * REACH + 1) * (2 * REACH + 1); i++)
            {
                int x = who.X + i % (2 * REACH + 1) - REACH, y = who.Y + i / (2 * REACH + 1) - REACH;

                if (x < 0 || y < 0 || Fits(Turn(who, x, y), Far(who, x, y), last is { IsStatic: true } && last.X == x && last.Y == y) is not { } fits || fits >= best)
                {
                    continue;
                }

                for (GameObject o = _world.Map.GetTile(x, y, false); o != null; o = o.TNext)
                {
                    if (o is Static { IsDestroyed: false } s && TreeSway.Sways(s.Graphic) && !s.ItemData.IsFoliage)
                    {
                        (tree, best) = (s, fits);

                        break;
                    }
                }
            }

            return tree != null;
        }

        public void Update()
        {
            foreach (((int x, int y) at, Shake shake) in _shakes)
            {
                if (Time.Ticks - shake.Since > LASTS * 1000f)
                {
                    _shakes.Remove(at);
                }
            }
        }

        public void Clear() => _shakes.Clear();

        /// <summary>How far the top of a tree's art, or of a part of it, is aside now, in pixels; its foot stays.</summary>
        public float Tilt(GameObject thing, ushort graphic, int height)
        {
            return _shakes.Count != 0 && _shakes.TryGetValue(TreeSway.StandsAt(graphic, thing.X, thing.Y), out Shake shake)
                ? shake.Top * Trembling((Time.Ticks - shake.Since) / 1000f) * height / TreeSway.HeightOf(graphic)
                : 0f;
        }

        /// <summary>Where it is so long after the axe landed (seconds), -1..1.</summary>
        internal static float Trembling(float time) => time < 0f || time >= LASTS ? 0f : MathF.Exp(-CALMS * time) * MathF.Sin(TREMBLES * time);
    }
}
