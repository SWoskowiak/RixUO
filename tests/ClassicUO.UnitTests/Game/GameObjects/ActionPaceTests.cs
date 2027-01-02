// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects
{
    public class ActionPaceTests
    {
        [Theory]
        [InlineData(13, 7, ActionPace.BLOW, 0)] // a two-handed blow
        [InlineData(18, 7, ActionPace.SWIFT, 0)] // a bow
        [InlineData(13, 5, ActionPace.SWIFT, 660)] // an axe into a tree: lands with its sound
        [InlineData(11, 5, ActionPace.SWIFT, 660)] // a pickaxe
        [InlineData(12, 5, ActionPace.AS_SENT, 0)] // a fishing line
        [InlineData(16, 7, ActionPace.AS_SENT, 0)] // a spell
        [InlineData(20, 5, ActionPace.AS_SENT, 0)] // flinching
        public void MovesFitTheirSounds(byte group, int frames, int pace, uint wait) =>
            new ActionPace().Begin(1, AnimationGroups.People, group, frames, 0).Should().Be((pace, wait));

        [Theory]
        [InlineData(ActionPace.BLOW, 7, 60)]
        [InlineData(ActionPace.BLOW, 10, 60)]
        [InlineData(ActionPace.BLOW, 4, 80)] // an orc
        [InlineData(ActionPace.SWIFT, 4, 50)]
        public void BlowsOfFewFramesTakeLongerOverEach(int pace, int frames, int percent) => ActionPace.For(pace, frames).Should().Be(percent);

        [Fact]
        public void WorkFollowsWhenTheServerPlaysItsSound()
        {
            var pace = new ActionPace();
            uint now = 1000, wait = 0;

            for (int i = 0; i < 20; i++, now += 1600)
            {
                wait = pace.Begin(1, AnimationGroups.People, 13, 5, now).Wait;
                pace.Heard(1, 0x126, now + 100); // of something else
                pace.Heard(1, 0x13E, now + 500);
            }

            wait.Should().BeInRange(255, 265);
        }
    }
}
