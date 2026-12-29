// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The part of a character below its feet is drawn far enough forward to stay over the floor
    // in front, no further: a counter or table on the tile in front covers it.
    public class FeetDepthTests
    {
        // GameObject.CalculateDepthZ: tile row (x + y) plus a hundredth per priority z.
        private static float Depth(int row, int priorityZ) => row + (127 + priorityZ) * 0.01f;

        private const int Row = 3000, Z = 20;

        // Chunk priorities: a character z + 1, a floor piece (background) z - 1, furniture
        // (with height) z + 1, an item lying on the floor z. Statics and items draw at + 0.5.
        private static readonly float Feet = Depth(Row, Z + 1) + 1 + GameObject.FEET_DEPTH;
        private static readonly float FloorInFront = Depth(Row + 1, Z - 1) + 0.5f;
        private static readonly float TableInFront = Depth(Row + 1, Z + 1) + 0.5f;

        [Fact]
        public void FeetAreDrawnOverTheFloorInFront()
        {
            Feet.Should().BeGreaterThan(FloorInFront);
        }

        [Fact]
        public void FeetAreDrawnBehindATableInFront()
        {
            Feet.Should().BeLessThan(TableInFront);
        }

        [Fact]
        public void FeetStayInFrontOfTheBody()
        {
            Feet.Should().BeGreaterThan(Depth(Row, Z + 1) + 1);
        }
    }
}
