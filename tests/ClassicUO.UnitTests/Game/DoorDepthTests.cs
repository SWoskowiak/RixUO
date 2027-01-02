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
        [InlineData(113, 20, 33)] // 0x06C5 iron door under the next floor
        [InlineData(104, 20, 24)] // 0x06A5 wooden door: its top rows, though it does not poke out
        [InlineData(113, 40, 0)] // a floor two storeys up is out of reach
        [InlineData(113, 5, 0)] // a step or a shelf is no storey
        public void OnlyTheTopOfADoorReachesTheStoreyAbove(int artHeight, int floorDz, int rows)
        {
            DoorDepth.RowsAtStorey(artHeight, floorDz).Should().Be(rows);
        }
    }
}
