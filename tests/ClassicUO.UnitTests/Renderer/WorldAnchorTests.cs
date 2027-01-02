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

            float v = MathF.Floor(w + 0.0625f) - WorldAnchor.LIGHT_BAND_BASE;
            float c = MathF.Floor(v / 256f + 0.5f / 256f);
            float f = v - c * 256f;

            return (f > 0.5f ? f - 128f - 15f : float.NegativeInfinity, c < 254.5f ? c - 128f - 0.5f : float.PositiveInfinity);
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

            // One that is not drawn reads back the same, and as such.
            float hidden = WorldAnchor.LightW(ceiling + WorldAnchor.HIDDEN, floor);
            Band(hidden).Should().Be((low, high));
            (hidden - MathF.Floor(hidden)).Should().Be(WorldAnchor.HIDDEN);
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
        public void AWallOnTheBackOfItsTileHasItsFaceThroughTheMiddle()
        {
            // A battlement seen from inside, 10 z tall, drawn with its tile's centre at (100, 300): its foot is at (111, 311).
            var wall = new WorldAnchor(WorldAnchorMode.SouthEdge, 11f, 20f, 6f, 100f, 300f) { Height = 10f, Back = true, Material = 1, Snow = SnowHold.None };

            Vector4 face = WorldAnchor.Surface(wall.At(105f, 290f), out _);
            face.W.Should().Be((float)WorldAnchorMode.SouthEdge);
            face.Y.Should().BeApproximately(20f, 0.05f);
            StaysUnderItsPixel(face, 105f, 290f, 11, 20);

            Vector4 top = WorldAnchor.Surface(wall.At(105f, 255f), out _);
            top.W.Should().Be((float)WorldAnchorMode.Ground, "snow lies on it");
            top.Z.Should().Be(16f);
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
        public void StairsAreToldFromAllElse()
        {
            static int Made(byte material, SnowHold snow, bool stair) =>
                (int)new WorldAnchor(WorldAnchorMode.Corner, 11f, 20f, 60f, 100f, 300f) { Material = material, Snow = snow, Stair = stair }.At(92f, 270f).W / WorldAnchor.W_MATERIAL;

            // The numbers WorldShading.fxh tells them by: 4 times the material and the kind of snow.
            static int Seen(int made) => made % 16 * 4 + made / 16;

            const byte STONE = 1, WOOD = 2;
            Seen(Made(WOOD, SnowHold.Deep, true)).Should().Be(57);
            Seen(Made(STONE, SnowHold.Deep, true)).Should().Be(59);
            Seen(Made(WorldAnchor.PAVING, SnowHold.Deep, true)).Should().Be(59);
            Made(WOOD, SnowHold.None, true).Should().Be(Made(WOOD, SnowHold.None, false), "under a roof they are as any wood");

            for (byte material = 0; material < 16; material++)
            {
                for (int snow = 0; snow < 4; snow++)
                {
                    Seen(Made(material, (SnowHold)snow, false)).Should().NotBe(57).And.NotBe(59);
                }
            }
        }
    }
}
