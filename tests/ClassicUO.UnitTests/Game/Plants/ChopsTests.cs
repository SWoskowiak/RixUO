// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Game.Plants;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Plants
{
    public class ChopsTests
    {
        [Theory]
        [InlineData("hatchet", true)]
        [InlineData("large battle axe", true)]
        [InlineData("executioner's axe", true)]
        [InlineData("pickaxe", false)]
        [InlineData("katana", false)]
        [InlineData(null, false)]
        public void AxesFellTreesButPickaxesDoNot(string name, bool axe) => Chops.IsAxe(name).Should().Be(axe);

        [Theory]
        [InlineData(7)]
        [InlineData(5)]
        [InlineData(10)]
        public void EachSwingLandsOnce(int frames) => Enumerable.Range(0, frames).Count(f => f == Chops.LandsIn(frames)).Should().Be(1);

        [Fact]
        public void TheTreeTheyFaceIsChoppedOrTheOneTargeted()
        {
            Chops.Fits(0, 1, false).Should().BeLessThan(Chops.Fits(1, 1, false).Value, "they face it");
            Chops.Fits(0, 2, true).Should().BeLessThan(Chops.Fits(0, 1, false).Value, "both are before them, but this one was targeted");
            Chops.Fits(0, 1, false).Should().BeLessThan(Chops.Fits(3, 1, true).Value, "that was targeted before");
            Chops.Fits(2, 1, false).Should().BeNull();
            Chops.Fits(0, 3, true).Should().BeNull("it is too far off");
        }

        [Fact]
        public void TheShakeStartsAtOnceAndDiesDown()
        {
            float Most(float from, float to) => Enumerable.Range(0, 100).Max(i => Math.Abs(Chops.Trembling(from + (to - from) * i / 100f)));

            Chops.Trembling(0f).Should().Be(0f);
            Most(0f, 0.1f).Should().BeGreaterThan(0.6f);
            Most(0.5f, 0.9f).Should().BeLessThan(0.1f);
            Chops.Trembling(2f).Should().Be(0f);
        }

        [Fact]
        public void AllPiecesOfATreeGoByOneTile()
        {
            // An oak's leaves stand on its trunk's tile; the strips of a big one each on the next to the right.
            TreeSway.StandsAt(0x0CDA, 100, 200).Should().Be((100, 200));
            TreeSway.StandsAt(0x0CDB, 100, 200).Should().Be((100, 200));
            TreeSway.StandsAt(0x0D41, 100, 200).Should().Be((100, 200));
            TreeSway.StandsAt(0x0D43, 102, 198).Should().Be((100, 200));
            TreeSway.StandsAt(0x0D45, 98, 202).Should().Be((100, 200));

            // Either set of leaves of this one starts a tile left of its trunk.
            TreeSway.StandsAt(0x0D5C, 99, 201).Should().Be((100, 200));
            TreeSway.StandsAt(0x0D63, 99, 201).Should().Be((100, 200));
        }
    }
}
