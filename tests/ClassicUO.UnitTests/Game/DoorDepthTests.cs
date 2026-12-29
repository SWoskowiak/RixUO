// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // Doors standing on a front edge of their tile are drawn in front of what stands higher on
    // that tile (a vase on a side table, a wall torch). Heights and lowest rows are the real
    // ones from Art.mul.
    public class DoorDepthTests
    {
        [Theory]
        [InlineData(104, 102)] // 0x06A5 wooden door, closed: foot at the front corner
        [InlineData(102, 99)] // 0x06A6 open, on the front-right edge
        [InlineData(106, 101)] // 0x06AA open, on the front-right edge
        [InlineData(107, 101)] // 0x06AC open, on the front edge of the tile to its left
        public void DoorsOnAFrontEdgeAreMovedForward(int artHeight, int lowestRow)
        {
            DoorDepth.StandsOnFrontEdge(lowestRow, artHeight).Should().BeTrue();
        }

        [Theory]
        [InlineData(122, 100)] // 0x06A8 open, on the back-left edge
        [InlineData(121, 99)] // 0x0678 metal door open, on the back-left edge
        public void DoorsOnABackEdgeKeepTheirDepth(int artHeight, int lowestRow)
        {
            DoorDepth.StandsOnFrontEdge(lowestRow, artHeight).Should().BeFalse();
        }

        [Fact]
        public void TheBiasStaysBehindTheNextRow()
        {
            // In front of what stands up to 60 z higher on the door's tile, behind anything on
            // the tiles in front, whose depth is at least one more.
            DoorDepth.FRONT_EDGE_BIAS.Should().BeGreaterThan(0.5f).And.BeLessThan(1f);
        }
    }
}
