// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Plants
{
    /// <summary>
    /// How trees sway in the wind: the taller and the thinner their trunk the farther, several trunks together, and the
    /// leaves with them, in bunches that lag behind and rise and fall a little. What is here is only how much; the pixel shader moves them (IsometricWorld.fx).
    /// </summary>
    internal static class TreeSway
    {
        // How strong the wind is in each weather. Light snow falls through nearly still air, and in heavy snow nothing moves.
        private const float CALM = 0.7f, RAIN = 0.9f, HEAVY_RAIN = 1.2f, SNOW = 0.12f, HEAVY_SNOW = 0f;

        // Leaves never move by less than this many pixels, as no bunch would get as far as the next pixel, down to where the wind dies.
        private const float LEAVES_LEAST = 0.55f;

        // Except in heavy rain the leaves are kept this much calmer than they would be.
        private const float LEAVES_CALMER = 0.8f;

        // It rises and falls about this slowly, in seconds.
        private const float EASE = 4f;

        // All movement repeats after this many milliseconds.
        private const uint ROUND = 120_000;

        // Trees that would lean less than the least stand still: it would show only as a blur.
        private const float LEAN_LEAST = 0.6f, LEAN_MOST = 7.5f;

        // Walnuts and the trees of no kind are this much livelier than they would be: as thick as they are, they would hardly move.
        private const float LIVELY = 3.5f;

        // Willows and o'hii trees, whose several thin stems bend from the foot up.
        private const float WILLOW = 3f, OHII = 4.5f;

        private readonly struct Tree
        {
            public Tree(float lean, int height, float jostle, int leavesFrom, int spacing, int gap, int at = 0, bool limber = false)
            {
                (Lean, Height, Jostle, LeavesFrom, Spacing, Gap, At, Limber) = (lean, height, jostle, leavesFrom, spacing, gap, at, limber);
            }

            public readonly float Lean, Jostle;
            public readonly int Height, LeavesFrom;

            // How far apart its trunks are (0 for one), and where a gap between two is, right of its tile's middle.
            public readonly int Spacing, Gap;

            // How many tiles to the right of its trunk's first strip this one is, for the big ones.
            public readonly int At;

            // Whether it bends from the foot up.
            public readonly bool Limber;
        }

        private const int ALL = 0, NONE = -1;

        private static readonly List<Tree> _trees = new List<Tree>();
        private static readonly byte[] _of = new byte[ushort.MaxValue + 1];

        static TreeSway()
        {
            // Trunk and leaves of one piece: its height, how thick the trunk is, and from where up it is leaves. That last
            // and its trunks only count for those without a map of their parts (TreeParts).
            One(0x0C95, 227, 12, 140);  // coconut palm
            One(0x0C96, 200, 14, 105);  // date palm
            One(0x0C99, 79, 6, 28, 12); // small palms, of several stems
            One(0x0C9A, 73, 6, 28);
            One(0x0C9B, 80, 6, 28, 12);
            One(0x0C9C, 74, 6, 28, 12);
            One(0x0C9D, 94, 6, 28, 12);
            One(0x0C9E, 136, 14, 54, lively: OHII, limber: true); // o'hii tree
            One(0x0CA6, 75, 13, 30);    // ponytail palm
            One(0x0CA8, 137, 12, 42);   // banana trees
            One(0x0CAA, 196, 14, 110);
            With(0x0CAB, 102, 10);      // a dead one
            One(0x0CC9, 85, 8, 50);     // spider tree
            One(0x0CE9, 77, 4, 34);     // saplings
            One(0x0CEA, 67, 4, 30);
            One(0x1B7E, 158, 15, 40);   // tuscany pine
            One(0x2377, 110, 14, 50);   // snowy tree

            // Bare ones, and trunks with the leaves that are drawn over them.
            With(0x0CCA, 121, 9, lively: LIVELY);
            With(0x0CCB, 128, 15, lively: LIVELY);
            With(0x0CCC, 128, 12, lively: LIVELY);
            With(0x0CCD, 176, 18, 0x0CCE, 2, lively: LIVELY);
            With(0x0CD0, 175, 16, 0x0CD1, 2, lively: LIVELY);
            With(0x0CD3, 175, 20, 0x0CD4, 2, lively: LIVELY);
            With(0x0CD6, 176, 8, 0x0CD7, 1); // cedars
            With(0x0CD8, 175, 15, 0x0CD9, 1);
            With(0x0CDA, 161, 10, 0x0CDB, 2); // oaks
            With(0x0CDD, 132, 29, 0x0CDE, 2);
            With(0x0CE0, 168, 18, 0x0CE1, 2, lively: LIVELY); // walnuts
            With(0x0CE3, 160, 14, 0x0CE4, 2, lively: LIVELY);
            With(0x0CE6, 153, 8, 0x0CE7, 2, spacing: 20, gap: -15, lively: WILLOW, limber: true); // a willow of three trunks
            With(0x0CF8, 184, 16, 0x0CF9, 2); // cypresses
            With(0x0CFB, 179, 16, 0x0CFC, 2);
            With(0x0CFE, 184, 22, 0x0CFF, 2);
            With(0x0D01, 176, 30, 0x0D02, 2);
            With(0x0D94, 137, 9, 0x0D95, 3); // apples, peaches, pears
            With(0x0D98, 146, 13, 0x0D99, 3);
            With(0x0D9C, 166, 11, 0x0D9D, 3);
            With(0x0DA0, 172, 11, 0x0DA1, 3);
            With(0x0DA4, 139, 10, 0x0DA5, 3);
            With(0x0DA8, 132, 10, 0x0DA9, 3);
            With(0x224A, 174, 31);
            With(0x224B, 186, 24);
            With(0x224C, 188, 16);
            With(0x224D, 185, 17);
            With(0x2476, 129, 10, 0x2471, 5); // cherries
            With(0x2477, 127, 10);
            With(0x247D, 168, 10, 0x2478, 5); // maples
            With(0x247E, 166, 10);
            With(0x26ED, 139, 9, 0x26EF, 5);  // plums
            With(0x26EE, 131, 9);

            // The big ones, in strips of a tile's width side by side: the trunk's, and the two sets of leaves', with how
            // many tiles right of the trunk's first strip theirs is.
            Strips(426, 16, 1f, (0x0D41, 4, 0), (0x0D45, 8, -2), (0x0D4D, 7, -1), 124, 54); // two trunks
            Strips(397, 22, 1f, (0x0D57, 5, 0), (0x0D5C, 7, -1), (0x0D63, 7, -1));
            Strips(317, 14, 1f, (0x0D6E, 5, 0), (0x0D73, 7, -1), (0x0D7A, 6, -1));
            Strips(285, 12, 1f, (0x0D84, 3, 0), (0x0D87, 5, -1), (0x0D8C, 5, -1), 124, 50); // and two
            Strips(409, 150, 0.6f, (0x12B5, 9, 0), (0x12BE, 10, 0), default); // the yew: hardly at all
        }

        // So far its top leans in a wind of 1, in pixels.
        private static float LeanOf(int height, int thick, float lively = 1f)
        {
            float lean = MathF.Pow(height, 1.5f) / thick / 100f * lively;

            return lean < LEAN_LEAST ? 0f : Math.Min(LEAN_MOST, lean);
        }

        private static void Add(int graphic, in Tree tree)
        {
            _trees.Add(tree);
            _of[graphic] = (byte)_trees.Count;
        }

        private static void One(int graphic, int height, int thick, int leavesFrom, int spacing = 0, float lively = 1f, bool limber = false) =>
            Add(graphic, new Tree(LeanOf(height, thick, lively), height, 1f, leavesFrom, spacing, 0, limber: limber));

        private static void With(int trunk, int height, int thick, int leaves = 0, int count = 0, int spacing = 0, int gap = 0, float lively = 1f, bool limber = false)
        {
            float lean = LeanOf(height, thick, lively);
            Add(trunk, new Tree(lean, height, 0f, NONE, spacing, gap, limber: limber));

            for (int i = 0; i < count; i++)
            {
                Add(leaves + i, new Tree(lean, height, 1f, ALL, spacing, gap, limber: limber));
            }
        }

        private static void Strips(int height, int thick, float jostle, (int first, int count, int at) trunk, (int first, int count, int at) leaves, (int first, int count, int at) more, int spacing = 0, int gap = 0)
        {
            foreach ((int first, int count, int at) in new[] { trunk, leaves, more })
            {
                for (int i = 0; i < count; i++)
                {
                    Add(first + i, new Tree(LeanOf(height, thick), height, first == trunk.first ? 0f : jostle, ALL, spacing, gap - (at + i) * 44, at + i));
                }
            }
        }

        /// <summary>Whether it is a tree, or part of one, that sways.</summary>
        public static bool Sways(ushort graphic) => _of[graphic] != 0;

        /// <summary>How far the top of its tree leans in a wind of 1, in pixels.</summary>
        public static float Lean(ushort graphic) => Sways(graphic) ? _trees[_of[graphic] - 1].Lean : 0f;

        /// <summary>How high its tree is, in pixels; 0 for none.</summary>
        public static int HeightOf(ushort graphic) => Sways(graphic) ? _trees[_of[graphic] - 1].Height : 0;

        /// <summary>The one tile a tree goes by, its leaves and all its strips: where its trunk is, or the first strip of that.</summary>
        public static (int x, int y) StandsAt(ushort graphic, int x, int y)
        {
            int at = Sways(graphic) ? _trees[_of[graphic] - 1].At : 0;

            return (x - at, y + at);
        }

        /// <summary>How strong the wind is now.</summary>
        public static float Wind { get; private set; } = CALM;

        /// <summary>Where in its round all movement is, as an angle.</summary>
        public static float Turn(uint ticks) => ticks % ROUND * (MathF.Tau / ROUND);

        public static float WindIn(in WeatherNow weather)
        {
            bool heavy = weather.Cover == WeatherCover.Heavy;

            return weather.Snow ? heavy ? HEAVY_SNOW : SNOW : weather.Rain > 0f ? heavy ? HEAVY_RAIN : RAIN : CALM;
        }

        /// <summary>How far leaves move by themselves in a wind, in pixels.</summary>
        public static float LeavesIn(float wind)
        {
            float heavy = Math.Clamp((wind - RAIN) / (HEAVY_RAIN - RAIN), 0f, 1f);

            float far = (wind * 1.6f + 0.13f) * (LEAVES_CALMER + (1f - LEAVES_CALMER) * heavy);

            return Math.Min(Math.Max(far, LEAVES_LEAST), wind * (LEAVES_LEAST / SNOW));
        }

        /// <summary>The wind follows the weather round the player.</summary>
        public static void Update(float seconds, WeatherBlend weather)
        {
            float wind = 0f, shares = 0f;

            for (int i = 0; i < WeatherBlend.MOST; i++)
            {
                if (weather.Has(i))
                {
                    wind += weather.Here(i) * WindIn(weather[i]);
                    shares += weather.Here(i);
                }
            }

            wind = shares > 0.01f ? wind / shares : CALM;
            Wind += (wind - Wind) * (1f - MathF.Exp(-Math.Min(seconds, 1f) / EASE));

            if (MathF.Abs(wind - Wind) < 0.005f)
            {
                Wind = wind;
            }
        }

        /// <summary>How a thing drawn with art this size sways. False when it does not.</summary>
        public static bool Of(ushort graphic, GameObject thing, int width, int height, out Sway sway)
        {
            if (_of[graphic] == 0)
            {
                sway = default;

                return false;
            }

            Tree tree = _trees[_of[graphic] - 1];

            // Each tree at its own time, and all of it at the same.
            (int x, int y) = StandsAt(graphic, thing.X, thing.Y);
            int place = x * 7919 + y * 104729;

            sway = new Sway
            (
                tree.Lean,
                tree.Height,
                tree.Jostle,
                tree.LeavesFrom < 0 ? height : tree.LeavesFrom,
                tree.Spacing,
                tree.Spacing == 0 ? 0 : tree.Gap + (width >> 1),
                (int)((uint)place * 2654435761u >> 26),
                (thing.X - thing.Y) * 22 - (width >> 1),
                tree.Limber
            );

            return true;
        }
    }
}
