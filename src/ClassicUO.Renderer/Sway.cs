// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    /// <summary>
    /// How a tree sways (<see cref="UltimaBatcher2D.DrawSwaying"/>). Everything is in pixels of its art.
    /// </summary>
    public readonly struct Sway
    {
        /// <summary>What a tree's art may measure at most, for <see cref="Pack"/>.</summary>
        public const int MOST_WIDTH = 255, MOST_HEIGHT = 511;

        // Only trees have so much in Normal.Z; the shader tells them by that.
        private const int WIDTHS = 1024, HEIGHTS = 1024, PLACES = 32768;

        // Above and below the art: bunches of leaves move up and down a little, too.
        private const int OVER = 2;

        /// <param name="lean">How far its top leans in a wind of 1.</param>
        /// <param name="height">How high the whole tree is, of which this may be a part.</param>
        /// <param name="jostle">How much its leaves move by themselves, 0..1.</param>
        /// <param name="leavesFrom">From what height up it is leaves.</param>
        /// <param name="spacing">How far apart its trunks are, 0 for a single one.</param>
        /// <param name="gap">Where there is a gap between two of them, from the left of the art; may be outside it. Where
        /// there is no spacing, 4 times the number of the one trunk this goes with.</param>
        /// <param name="phase">When it sways, 0..63.</param>
        /// <param name="place">Where the left of the art is on the map, across the screen.</param>
        /// <param name="limber">Whether it bends from the foot up, as thin stems do, and not only higher up.</param>
        public Sway(float lean, int height, float jostle, int leavesFrom, int spacing, int gap, int phase, int place, bool limber = false)
        {
            (Lean, Height, Jostle, LeavesFrom, Spacing, Gap, Phase, Place, Limber) = (lean, height, jostle, leavesFrom, spacing, gap, phase, place, limber);
        }

        public readonly float Lean, Jostle;
        public readonly int Height, LeavesFrom, Spacing, Gap, Phase, Place;
        public readonly bool Limber;

        /// <summary>The same for one of the parts a tree is cut into, all trunk or all leaves, of trunk number <paramref name="trunk"/>.</summary>
        public Sway OfPart(bool leaves, int artHeight, int trunk) => new Sway(Lean, Height, leaves ? Jostle : 0f, leaves ? 0 : artHeight, 0, trunk * 4, Phase, Place, Limber);

        /// <summary>How much farther than the art it may reach to each side.</summary>
        public int Aside => (int)MathF.Ceiling(Lean * 1.3f) + 5;

        /// <summary>
        /// What the corners of its sprite carry for the vertex shader (IsometricWorld.fx takes it apart), all whole numbers
        /// that a float holds exactly: the normal, for the left and right corners by turns from the top, and the texture coordinate's z.
        /// </summary>
        public void Pack(int width, int height, Span<Vector3> normals, out float z)
        {
            int a = width + 256 * Math.Clamp(LeavesFrom / 8, 0, 63);
            int b = Math.Clamp(Height / 8, 1, 63) + 64 * Math.Clamp((int)MathF.Round(Lean * 16f), Limber ? 1 : 0, 127) + (Limber ? 64 * 128 : 0);
            int place = Place & 16383;

            for (int i = 0; i < 4; i++)
            {
                int x = i % 2 == 0 ? -Aside : width + Aside, up = i < 2 ? height + OVER : -OVER;
                normals[i] = new Vector3(x + 64 + WIDTHS * a, up + 16 + HEIGHTS * b, place + x + 64 + PLACES * height);
            }

            z = 1 + Math.Clamp((int)MathF.Round(Jostle * 7f), 0, 7) * 2 + Phase % 64 * 16 + Math.Clamp(Spacing / 4, 0, 31) * 1024 + Math.Clamp(Gap / 4 + 64, 0, 127) * 32768;
        }

        internal static Rectangle Around(Rectangle r, int aside) => new Rectangle(r.X - aside, r.Y - OVER, r.Width + 2 * aside, r.Height + 2 * OVER);
    }
}
