// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    // The step before a door is kept clear of snow, and stays so while the door is open.
    public class DoorMapTests
    {
        [Fact]
        public void AnOpenDoorHasTheStepItHadWhileShut()
        {
            // A wooden double door in a south wall: its left half swings to the south-west, its right one to the south-east.
            DoorMap.TryFind(0x06A5, 100, 50, 7, out Doorway left).Should().BeTrue();
            DoorMap.TryFind(0x06A6, 99, 51, 7, out Doorway leftOpen).Should().BeTrue();
            DoorMap.TryFind(0x06A7, 101, 50, 7, out Doorway right).Should().BeTrue();
            DoorMap.TryFind(0x06A8, 102, 51, 7, out Doorway rightOpen).Should().BeTrue();

            left.Should().Be(new Doorway(100, 50, 7, true)).And.Be(leftOpen);
            right.Should().Be(new Doorway(101, 50, 7, true)).And.Be(rightOpen);

            var map = new DoorMap();
            map.Add(in left);
            map.Add(in right);
            map.Update(100, 50).Should().BeTrue();

            bool Clear(int x, int y) => map.IsClear(x, y, 7);
            (Clear(100, 51) && Clear(101, 51) && Clear(100, 52) && Clear(101, 52)).Should().BeTrue();
            (Clear(100, 53) || Clear(99, 51) || Clear(102, 51)).Should().BeFalse("only two tiles in front are");
        }

        [Fact]
        public void DoorsOverOneAnotherEachKeepTheirStep()
        {
            var ground = new Doorway(100, 50, 0, false);
            var upstairs = new Doorway(100, 50, 20, false);
            var map = new DoorMap();

            map.Add(in ground);
            map.Add(in upstairs);
            map.Update(100, 50);
            (map.IsClear(101, 50, 0), map.IsClear(101, 50, 20)).Should().Be((true, true));

            // Out of view they stay; gone from where they would be seen, a door takes only its own step along.
            var left = new HashSet<Doorway> { upstairs };
            map.Keep(left, 130, 50, 18);
            map.Update(130, 50);
            map.IsClear(101, 50, 0).Should().BeTrue();
            map.Keep(left, 100, 50, 18);
            map.Update(100, 50);
            (map.IsClear(101, 50, 0), map.IsClear(101, 50, 20)).Should().Be((false, true));
        }
    }
}
