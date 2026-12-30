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

        [Theory]
        [InlineData(113, 20, 33)] // 0x06C5 iron door under the next floor
        [InlineData(104, 20, 24)] // 0x06A5 wooden door: its top rows, though it does not poke out
        [InlineData(113, 40, 0)] // a floor two storeys up is out of reach
        [InlineData(113, 5, 0)] // a step or a shelf is no storey
        public void OnlyTheTopOfADoorReachesTheStoreyAbove(int artHeight, int floorDz, int rows)
        {
            DoorDepth.RowsAtStorey(artHeight, floorDz).Should().Be(rows);
        }

        [Theory]
        [InlineData(113, 20, false, 11)] // 0x06C5 iron door: its top is 11 px over the next floor
        [InlineData(91, 20, false, 0)] // 0x0850 low iron gate
        [InlineData(128, 20, true, 4)] // 0x06C8 iron door open on the back edge, 22 px further up the screen
        [InlineData(113, 0, false, 0)] // nothing above, or only a wall
        public void WhatIsOverTheNextFloorIsLeftOut(int artHeight, int floor, bool back, int rows)
        {
            DoorDepth.RowsOverFloor(artHeight, floor, back ? DoorDepth.Edge.Back : DoorDepth.Edge.Front).Should().Be(rows);
        }

        [Theory]
        [InlineData(18)] // a floor 20 z up, drawn as background, over a door with a height
        [InlineData(20)]
        [InlineData(10)]
        public void ThatTopStaysBehindTheStoreyButInFrontOfWhatIsUnderIt(int priority)
        {
            DoorDepth.BiasUnder(priority).Should().BeLessThan(priority * 0.01f).And.BeGreaterThan((priority - 1) * 0.01f);
            DoorDepth.BiasUnder(100).Should().Be(DoorDepth.FRONT_EDGE_BIAS);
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
