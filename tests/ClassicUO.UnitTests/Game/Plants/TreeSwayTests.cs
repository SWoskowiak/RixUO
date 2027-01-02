using System;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Particles;
using ClassicUO.Game.Plants;
using ClassicUO.Renderer;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Plants
{
    public class TreeSwayTests
    {
        [Fact]
        public void TallThinTreesSwayMostYewsHardlyAndRainMovesThemMoreThanSnow()
        {
            const ushort JUNGLE = 0x0D42, OAK = 0x0CDA, THICK_OAK = 0x0CDD, YEW = 0x12B9, STUMP = 0x0DAC;

            TreeSway.Lean(JUNGLE).Should().BeGreaterThan(TreeSway.Lean(OAK));
            TreeSway.Lean(OAK).Should().BeGreaterThan(2f * TreeSway.Lean(THICK_OAK));
            TreeSway.Lean(YEW).Should().BeLessThan(0.7f);
            TreeSway.Lean(0x0CE0).Should().BeGreaterThan(TreeSway.Lean(OAK), "walnuts are to be seen moving").And.Be(TreeSway.Lean(0x0CE1));
            TreeSway.Lean(0x0CE6).Should().BeGreaterThan(TreeSway.Lean(0x0C9E)).And.BeGreaterThan(TreeSway.Lean(JUNGLE), "willows sway the most");
            TreeSway.Sways(STUMP).Should().BeFalse();
            TreeSway.Lean(0x0D45).Should().Be(TreeSway.Lean(JUNGLE), "leaves go with their trunk");

            float calm = TreeSway.WindIn(default), storm = TreeSway.WindIn(new WeatherNow(WeatherCover.Heavy, false, 1f));
            float snow = TreeSway.WindIn(new WeatherNow(WeatherCover.Light, true, 0f)), blizzard = TreeSway.WindIn(new WeatherNow(WeatherCover.Heavy, true, 0f));
            storm.Should().BeGreaterThan(calm);
            snow.Should().BeLessThan(calm);
            (blizzard, TreeSway.LeavesIn(blizzard)).Should().Be((0f, 0f), "nothing moves in heavy snow");
            TreeSway.LeavesIn(storm).Should().BeGreaterThan(1.5f * TreeSway.LeavesIn(calm));
        }

        [Fact]
        public void TreesAreCutWithNothingLostAndOnlyIfTheMapIsOfTheirArt()
        {
            // A trunk (1) two wide, leaves (4) over it.
            byte[] kinds = { 4, 4, 4, 4, 0, 1, 1, 0, 0, 1, 1, 0 };
            uint[] art = { 11, 12, 13, 14, 0, 21, 22, 0, 0, 23, 24, 0 };
            var map = new TreeParts.TreeMap(4, 3, kinds);

            var parts = TreeParts.Cut(art, 4, 3, map);
            parts.Should().HaveCount(2);
            parts[0].pixels.Should().Equal(21, 21, 22, 22, 0, 21, 22, 0, 0, 23, 24, 0);
            parts[1].pixels.Should().Equal(11, 12, 13, 14, 0, 0, 0, 0, 0, 0, 0, 0);

            art[4] = 5;
            TreeParts.Cut(art, 4, 3, map).Should().BeEmpty("another shard may have another picture there");
        }

        [Fact]
        public void WhatTheShaderTakesApartIsWhatWasPutIn()
        {
            var sway = new Sway(5.5f, 426, 1f, 104, 124, -144, 63, -70000, limber: true);
            var normals = new Vector3[4];
            sway.Pack(44, 426, normals, out float z);

            static (float over, float left) Apart(float v, float under) => (MathF.Floor(v / under), v - MathF.Floor(v / under) * under);

            (float height, float place) = Apart(normals[3].Z, 32768f);
            (float b, float up) = Apart(normals[3].Y, 1024f);
            (float a, float x) = Apart(normals[3].X, 1024f);
            (height, x - 64f, up - 16f).Should().Be((426f, 44f + sway.Aside, -2f));
            (place - x).Should().Be(-70000 & 16383);
            Apart(a, 256f).Should().Be((13f, 44f));
            Apart(b, 64f).Should().Be((88f + 128f, 53f), "limber trees have 128 more");

            (float gap, float rest) = Apart(z, 32768f);
            (float spacing, float last) = Apart(rest, 1024f);
            ((gap - 64f) * 4f, spacing * 4f, MathF.Floor(last / 16f), MathF.Floor(last % 16f / 2f)).Should().Be((-144f, 124f, 63f, 7f));
        }
    }
}
