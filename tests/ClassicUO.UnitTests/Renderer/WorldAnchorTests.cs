// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    // A light's w carries its storey band for the light shader (Occlusion.fxh Band).
    public class WorldAnchorTests
    {
        // Band() in Occlusion.fxh, on the CPU: the lowest height reached, the highest.
        private static (float Low, float High) Band(float w)
        {
            if (w <= WorldAnchor.LIGHT_BAND_BASE * 0.5f)
            {
                return (float.NegativeInfinity, float.PositiveInfinity);
            }

            float v = w - WorldAnchor.LIGHT_BAND_BASE;
            float c = MathF.Floor(v / 256f + 0.5f / 256f);
            float f = v - c * 256f;

            return (f > 0.5f ? f - 128f - 15f : float.NegativeInfinity, c < 254.5f ? c - 128f - 0.5f : float.PositiveInfinity);
        }

        [Fact]
        public void ALightWithNoBandIsAPlainLight()
        {
            WorldAnchor.LightW(WorldAnchor.NO_CEILING).Should().Be((float)WorldAnchorMode.Light);
        }

        [Theory]
        [InlineData(26f, 6f)]
        [InlineData(-20f, -40f)]
        [InlineData(126f, -127f)]
        public void TheShaderReadsBackTheCeilingAndFloor(float ceiling, float floor)
        {
            (float low, float high) = Band(WorldAnchor.LightW(ceiling, floor));

            high.Should().Be(ceiling - 0.5f);
            low.Should().Be(floor - 15f);
        }

        [Fact]
        public void EitherHalfOfTheBandCanBeMissing()
        {
            Band(WorldAnchor.LightW(WorldAnchor.NO_CEILING, 6f)).Should().Be((6f - 15f, float.PositiveInfinity));
            Band(WorldAnchor.LightW(26f)).Should().Be((float.NegativeInfinity, 25.5f));
        }

        [Fact]
        public void OnlyAWindowsLightReadsAsOneWhateverItsBand()
        {
            foreach (float ceiling in new[] { WorldAnchor.NO_CEILING, -128f, 20f, 126f })
            {
                foreach (float floor in new[] { WorldAnchor.NO_FLOOR, -127f, 0f, 127f })
                {
                    float lamp = WorldAnchor.LightW(ceiling, floor);
                    float window = WorldAnchor.LightW(ceiling, floor, window: true);

                    lamp.Should().BeLessThan(WorldAnchor.WINDOW_LIGHT);
                    window.Should().BeGreaterThan(WorldAnchor.WINDOW_LIGHT);
                    Band(window - WorldAnchor.WINDOW_LIGHT).Should().Be(Band(lamp));
                }
            }
        }

        [Fact]
        public void AThingStandingUpIsOneColumnOverItsFeet()
        {
            // A tree at (10, 20), z 5, its tile's centre drawn at (100, 300).
            var tree = new WorldAnchor(WorldAnchorMode.Upright, 10f, 20f, 5f, 100f, 300f);

            foreach (float x in new[] { 40f, 100f, 160f })
            {
                Vector4 top = tree.At(x, 200f);
                (top.X, top.Y, top.Z).Should().Be((10f, 20f, 30f), "100 pixels up is 25 z, however far to the side");
                tree.At(x, 322f).Z.Should().Be(5f, "nothing of it is under its foot");
            }
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(3f, 0f)]
        [InlineData(0f, -3f)]
        [InlineData(1.5f, 1.5f)]
        public void ARoofsPixelsLieOnItsSlope(float east, float south)
        {
            var roof = new WorldAnchor(WorldAnchorMode.Unoccluded, 10f, 20f, 26f, 100f, 300f) { Slope = new Vector2(east, south) };
            float middle = east == 0f && south == 0f ? 26f : 26f + WorldAnchor.ROOF_MIDDLE;

            foreach ((float vx, float vy) in new[] { (100f, 300f), (90f, 285f), (118f, 296f) })
            {
                Vector4 p = roof.At(vx, vy);

                p.Z.Should().BeApproximately(middle + east * (p.X - 10f) + south * (p.Y - 20f), 0.001f);

                // Drawn back where it came from.
                (100f + ((p.X - 10f) - (p.Y - 20f)) * 22f).Should().BeApproximately(vx, 0.01f);
                (300f + ((p.X - 10f) + (p.Y - 20f)) * 22f - (p.Z - 26f) * 4f).Should().BeApproximately(vy, 0.01f);
            }
        }

        // A wall 20 z tall, its tile's centre drawn at (100, 300): its front corner stands at (100, 322).
        private static Vector4 WallPixel(WorldAnchorMode mode, float vx, float vy, out bool covered, int x = 10, int y = 20, bool under = true)
        {
            var wall = new WorldAnchor(mode, x, y, 6f, 100f, 300f) { Height = 20f, Covered = under };

            return WorldAnchor.Surface(wall.At(vx, vy), out covered);
        }

        private static void StaysUnderItsPixel(Vector4 p, float vx, float vy, int x = 10, int y = 20)
        {
            (100f + ((p.X - x) - (p.Y - y)) * 22f).Should().BeApproximately(vx, 0.02f);
            (300f + ((p.X - x) + (p.Y - y)) * 22f - (p.Z - 6f) * 4f).Should().BeApproximately(vy, 0.02f);
        }

        [Theory]
        [InlineData(10, 20)]
        [InlineData(11, 20)]
        [InlineData(20, 11)]
        [InlineData(6143, 100)]
        public void AWallsFaceAndTopAreTwoSurfaces(int x, int y)
        {
            Vector4 face = WallPixel(WorldAnchorMode.SouthEdge, 89f, 270f, out bool covered, x, y);
            face.W.Should().Be((float)WorldAnchorMode.SouthEdge);
            face.Y.Should().BeApproximately(y + 0.55f, 0.001f, "a little in front of its edge");
            covered.Should().BeFalse("only its top is under anything");
            StaysUnderItsPixel(face, 89f, 270f, x, y);

            // Its face ends 80 pixels over its foot, at y 231 here; its thickness shows above.
            Vector4 top = WallPixel(WorldAnchorMode.SouthEdge, 89f, 222f, out covered, x, y);
            top.W.Should().Be((float)WorldAnchorMode.Ground);
            top.Z.Should().Be(26f);
            top.Y.Should().BeInRange(y, y + 0.55f, "it goes back from the face, over its own tile");
            covered.Should().BeTrue();
            StaysUnderItsPixel(top, 89f, 222f, x, y);
        }

        [Fact]
        public void NothingOnItsTopLeavesItToTheSky()
        {
            WallPixel(WorldAnchorMode.SouthEdge, 89f, 222f, out bool covered, under: false).Z.Should().Be(26f);
            covered.Should().BeFalse();
        }

        [Fact]
        public void ACornersHalvesLineUpWithTheWallsBesideIt()
        {
            Vector4 left = WallPixel(WorldAnchorMode.Corner, 89f, 270f, out _);
            Vector4 south = WallPixel(WorldAnchorMode.SouthEdge, 89f, 270f, out _);
            (left - south).Length().Should().BeLessThan(0.001f);

            Vector4 right = WallPixel(WorldAnchorMode.Corner, 111f, 270f, out _);
            Vector4 east = WallPixel(WorldAnchorMode.EastEdge, 111f, 270f, out _);
            (right - east).Length().Should().BeLessThan(0.001f);
            right.W.Should().Be((float)WorldAnchorMode.EastEdge);
        }

        [Fact]
        public void TheEndOfASouthWallFacesEast()
        {
            Vector4 end = WallPixel(WorldAnchorMode.SouthEdge, 105f, 270f, out _);

            end.W.Should().Be((float)WorldAnchorMode.EastEdge);
            end.X.Should().BeApproximately(10.55f, 0.001f);
            StaysUnderItsPixel(end, 105f, 270f);
        }

        [Fact]
        public void AColumnIsToldFromACornerOverEverythingElseInW()
        {
            var corner = new WorldAnchor(WorldAnchorMode.Corner, 11f, 20f, 6f, 100f, 300f) { Height = 20f, Material = 15, Snow = SnowHold.Leaves };
            WorldAnchor column = corner;
            column.Column = true;

            Vector4 a = corner.At(100f, 250f), b = column.At(100f, 250f);

            b.W.Should().Be(a.W + WorldAnchor.W_COLUMN);
            a.W.Should().BeLessThan(WorldAnchor.W_COLUMN);
            WorldAnchor.Surface(b, out _).Should().Be(WorldAnchor.Surface(a, out _), "its top and sides are where a corner's are");
        }

        [Fact]
        public void LowWallsAndOtherThingsStayAsTheyAre()
        {
            var lip = new WorldAnchor(WorldAnchorMode.SouthEdge, 11f, 20f, 0f, 100f, 300f) { Height = 2f };
            Vector4 at = lip.At(89f, 290f);
            WorldAnchor.Surface(at, out _).Should().Be(at);

            Vector4 light = WorldAnchor.ForLight(1f, 2f, 3f).At(0f, 0f);
            WorldAnchor.Surface(light, out _).Should().Be(light);
        }

        [Theory]
        [InlineData(WorldAnchorMode.Ground, 0f)]
        [InlineData(WorldAnchorMode.Unoccluded, 0f)]
        [InlineData(WorldAnchorMode.Upright, 0f)]
        [InlineData(WorldAnchorMode.Upright, 8f)]
        [InlineData(WorldAnchorMode.SouthEdge, 20f)]
        [InlineData(WorldAnchorMode.EastEdge, 3f)]
        [InlineData(WorldAnchorMode.Corner, 20f)]
        public void WhatAThingIsMadeOfDoesNotMoveIt(WorldAnchorMode mode, float height)
        {
            var plain = new WorldAnchor(mode, 11f, 20f, 60f, 100f, 300f) { Height = height, Covered = true, Chimney = height >= 20f };
            WorldAnchor made = plain;
            made.Material = 15;
            made.Snow = SnowHold.Leaves;

            Vector4 at = plain.At(92f, 270f), with = made.At(92f, 270f);
            with.W.Should().Be(at.W + 15 * WorldAnchor.W_MATERIAL + 3 * WorldAnchor.W_SNOW);
            WorldAnchor.W_SNOW.Should().BeGreaterThan(15 * WorldAnchor.W_MATERIAL + WorldAnchor.W_MATERIAL - 1, "they do not run into each other");
            ((int)at.W / WorldAnchor.W_MATERIAL).Should().Be(0, "all else in w stays under the material");
            WorldAnchor.Surface(with, out bool covered).Should().Be(WorldAnchor.Surface(at, out bool before));
            covered.Should().Be(before);
        }

        [Fact]
        public void NothingOfAChestIsOverItsTop()
        {
            var chest = new WorldAnchor(WorldAnchorMode.Upright, 10f, 20f, 6f, 100f, 300f) { Height = 8f };

            // Its top goes up the screen as far as the tile behind, and is all 8 z over its foot.
            Vector4 back = WorldAnchor.Surface(chest.At(100f, 250f), out _);
            back.Z.Should().Be(14f);
            back.W.Should().Be((float)WorldAnchorMode.Upright);
            (back.X, back.Y).Should().Be((10f, 20f));

            WorldAnchor.Surface(chest.At(100f, 280f), out _).Z.Should().BeApproximately(11f, 0.001f, "its front rises as before");
        }

        // A fireplace 30 z tall in a room of 20, its tile's centre drawn at (100, 300).
        [Theory]
        [InlineData(WorldAnchorMode.Corner, 30f)]
        [InlineData(WorldAnchorMode.SouthEdge, 0f)]
        public void AChimneyOverACutAwayFloorIsLitAsItsRoom(WorldAnchorMode mode, float height)
        {
            var chimney = new WorldAnchor(mode, 10f, 20f, 6f, 100f, 300f) { Height = height, Chimney = true };
            Vector4 at = chimney.At(89f, 210f);

            Vector4 whole = WorldAnchor.Surface(at, out _);
            Vector4 cut = WorldAnchor.Surface(at, out _, 26f);

            whole.Z.Should().BeGreaterThan(26f, "with the floor drawn it is where it looks to be");
            cut.Z.Should().Be(23.5f, "just under the floor that is cut away");
            (cut.X, cut.Y, cut.W).Should().Be((whole.X, whole.Y, whole.W));

            Vector4 low = chimney.At(89f, 290f);
            WorldAnchor.Surface(low, out _, 26f).Should().Be(WorldAnchor.Surface(low, out _), "what is in the room stays as it is");
        }

        [Fact]
        public void AChimneysTopIsCutOpenWithTheRoom()
        {
            var chimney = new WorldAnchor(WorldAnchorMode.Corner, 10f, 20f, 6f, 100f, 300f) { Height = 30f, Chimney = true };
            Vector4 at = chimney.At(89f, 180f);

            WorldAnchor.Surface(at, out bool covered).Z.Should().Be(36f);
            covered.Should().BeFalse("outside it is under the sky");
            WorldAnchor.Surface(at, out covered, 26f).Z.Should().Be(26f);
            covered.Should().BeTrue();
        }

        [Fact]
        public void AnchorsCarryTheBandInW()
        {
            WorldAnchor.ForLight(1f, 2f, 3f, 26f, 6f).At(0f, 0f).W.Should().Be(WorldAnchor.LightW(26f, 6f));
            new WorldAnchor(WorldAnchorMode.Light, 1f, 2f, 3f, 0f, 0f).At(0f, 0f).W.Should().Be((float)WorldAnchorMode.Light);
        }
    }
}
