// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Scenes;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public class ArtInViewTests
    {
        // A view of 800x600, and the tile around it things are drawn in.
        private static readonly Vector2 _min = new Vector2(-44, -44), _max = new Vector2(844, 644);

        [Theory]
        [InlineData(400, 300, true)]
        [InlineData(400, 780, true)] // its top is in view from below
        [InlineData(400, 900, false)]
        [InlineData(400, -60, false)] // all of it is above
        [InlineData(-110, 300, true)] // half its crown comes in from the left
        [InlineData(-200, 300, false)]
        [InlineData(900, 300, true)] // and from the right
        [InlineData(950, 300, false)]
        public void ATreeIsSeenWhenItsArtIs(int x, int y, bool seen)
        {
            ArtInView.Touches(x, y, 180, 220, 0, _min, _max).Should().Be(seen);
        }

        [Theory]
        [InlineData(400, -44, true)]
        [InlineData(400, -45, false)]
        [InlineData(400, 644, true)]
        [InlineData(400, 645, false)]
        [InlineData(844, 300, true)]
        [InlineData(845, 300, false)]
        [InlineData(-88, 300, true)]
        [InlineData(-89, 300, false)]
        public void WhatIsNoLargerThanItsTileIsSeenWhenThatIs(int x, int y, bool seen)
        {
            ArtInView.Touches(x, y, 44, 44, 0, _min, _max).Should().Be(seen);
        }

        [Fact]
        public void AShadowMayFallIntoTheView()
        {
            ArtInView.Touches(-250, 300, 180, 220, 0, _min, _max).Should().BeFalse();
            ArtInView.Touches(-250, 300, 180, 220, 220, _min, _max).Should().BeTrue();
        }

        [Theory]
        [InlineData(1920, 1080)]
        [InlineData(800, 800)]
        [InlineData(3440, 1440)]
        public void ATallTreeBelowACornerIsWithinTheTilesLookedAt(int width, int height)
        {
            // Of the tile at a point of the view: x - y = across / 22, x + y = down / 22.
            float across = width / 2f, down = height / 2f + ArtInView.BELOW - 44;

            ((across + down) / 44f).Should().BeLessThan(ArtInView.Tiles(width, height));
        }
    }
}