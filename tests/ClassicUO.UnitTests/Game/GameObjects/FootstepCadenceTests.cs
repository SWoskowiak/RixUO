// SPDX-License-Identifier: BSD-2-Clause

using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects
{
    public class FootstepCadenceTests
    {
        [Fact]
        public void RunningOnFootHasAQuickerCadenceThanWalking()
        {
            int walk = ClassicUO.Game.GameObjects.Mobile.FootstepDelay(mounted: false, run: false);
            int run = ClassicUO.Game.GameObjects.Mobile.FootstepDelay(mounted: false, run: true);

            walk.Should().Be(520, "the walk cadence is unchanged");
            run.Should().Be(416, "the run cadence, tuned by ear");
        }

        [Fact]
        public void MountedCadencesAreUnchanged()
        {
            ClassicUO.Game.GameObjects.Mobile.FootstepDelay(mounted: true, run: false).Should().Be(455);
            ClassicUO.Game.GameObjects.Mobile.FootstepDelay(mounted: true, run: true).Should().Be(195);
        }
    }
}
