// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Game.Lighting;
using ClassicUO.UnitTests.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // Round things (kegs, barrels) get a normal map from their outline so lights can shade them.
    public class ShapeLightingTests
    {
        private const int W = 30, H = 40;

        // A barrel-like outline: 22 px wide, an elliptical top and bottom, in a larger canvas.
        private static bool[] Barrel()
        {
            var opaque = new bool[W * H];

            for (int y = 5; y < 37; y++)
            {
                for (int x = 4; x < 26; x++)
                {
                    float u = (x + 0.5f - 15f) / 11f;
                    float topEdge = 5 + 6.6f * (1f - MathF.Sqrt(Math.Max(0f, 1f - u * u)));
                    float bottomEdge = 37 - 6.6f * (1f - MathF.Sqrt(Math.Max(0f, 1f - u * u)));

                    opaque[y * W + x] = y >= topEdge && y < bottomEdge;
                }
            }

            return opaque;
        }

        private static (Vector3 Normal, float Height) At(ShapeNormals.Result r, int x, int y)
        {
            return ShapeNormals.Unpack(r.Pixels[y * r.Width + x]);
        }

        [Fact]
        public void TheSidesFaceOutwardAcrossEachRow()
        {
            ShapeNormals.Result r = ShapeNormals.Cylinder(Barrel(), W, H, 0.6f, 0f).Value;
            int row = 28;

            At(r, 4, row).Normal.X.Should().BeLessThan(-0.8f); // left edge faces left
            At(r, 25, row).Normal.X.Should().BeGreaterThan(0.8f); // right edge faces right
            At(r, 15, row).Normal.Y.Should().BeGreaterThan(0.95f); // the middle faces the viewer
        }

        [Fact]
        public void TheTopFacesUp()
        {
            ShapeNormals.Result r = ShapeNormals.Cylinder(Barrel(), W, H, 0.6f, 0.3f).Value;

            At(r, 15, 10).Normal.Z.Should().BeGreaterThan(0.98f);
        }

        [Fact]
        public void TheBellyTiltsUpAboveAndDownBelow()
        {
            ShapeNormals.Result r = ShapeNormals.Cylinder(Barrel(), W, H, 0.6f, 0.3f).Value;

            At(r, 15, 14).Normal.Z.Should().BeGreaterThan(0.1f);
            At(r, 15, 35).Normal.Z.Should().BeLessThan(-0.1f);
        }

        [Fact]
        public void HeightsRiseFromTheBaseAndEmptyTexelsAreMarked()
        {
            ShapeNormals.Result r = ShapeNormals.Cylinder(Barrel(), W, H, 0.6f, 0.3f).Value;

            r.BaseY.Should().Be(36);
            r.BaseX.Should().BeInRange(14, 15);
            At(r, 15, 36).Height.Should().Be(0f);
            At(r, 15, 26).Height.Should().Be(10f);
            At(r, 0, 0).Height.Should().Be(-1f);
        }

        [Fact]
        public void AnEmptySpriteHasNoMap()
        {
            ShapeNormals.Cylinder(new bool[W * H], W, H, 0.6f, 0.3f).Should().BeNull();
        }

        [Fact]
        public void LightsArePickedStrongestFirstAndOutOfReachOnesAreLeftOut()
        {
            var lights = new[]
            {
                new ShapeLighting.SceneLight(new Vector3(12, 10, 8), 100f, 1f), // two tiles east: right and towards the viewer
                new ShapeLighting.SceneLight(new Vector3(10, 11, 0), 100f, 0.2f), // a tile south: left, nearer but dimmer
                new ShapeLighting.SceneLight(new Vector3(30, 10, 0), 100f, 1f) // too far
            };
            var picked = new Vector4[8];
            var powers = new float[8];

            int count = ShapeLighting.PickLights(new Vector3(10, 10, 0), 0f, 0f, lights, picked, powers);

            count.Should().Be(2);
            picked[0].X.Should().Be(44f); // (dx - dy) * 22
            picked[0].Y.Should().Be(44f); // (dx + dy) * 22
            picked[0].Z.Should().Be(32f); // 8 z
            picked[1].X.Should().Be(-22f);
            powers[1].Should().Be(0.2f);
        }

        [Fact]
        public void ALightUnderAFloorDoesNotReachWhatStandsOnIt()
        {
            var lights = new List<ShapeLighting.SceneLight> { new(new Vector3(10, 10, 5), 200f, 1f, ceiling: 20f) };
            var picked = new Vector4[8];
            var powers = new float[8];

            ShapeLighting.PickLights(new Vector3(11, 10, 20), 0f, 0f, lights, picked, powers).Should().Be(0, "on the floor over it");
            ShapeLighting.PickLights(new Vector3(11, 10, 0), 0f, 0f, lights, picked, powers).Should().Be(1, "under the floor with it");
        }

        [Fact]
        public void OnlyTheStrongestEightAreKept()
        {
            var lights = Enumerable.Range(0, 12)
                .Select(i => new ShapeLighting.SceneLight(new Vector3(10, 10, 0), 50f, (i + 1) / 12f))
                .ToArray();
            var picked = new Vector4[8];
            var powers = new float[8];

            ShapeLighting.PickLights(new Vector3(10, 10, 0), 0f, 0f, lights, picked, powers).Should().Be(8);
            powers.Should().BeInDescendingOrder();
            powers[7].Should().BeApproximately(5 / 12f, 1e-5f);
        }

        [Fact]
        public void TheShippedSettingsListThePotionKeg()
        {
            string path = Path.Combine(ParticleTestLibrary.ShippedDataDirectory(), "..", "Lighting", ShapeLighting.FILE_NAME);
            ShapeLightingSettings settings = JsonSerializer.Deserialize(File.ReadAllText(path), LightingJsonContext.Default.ShapeLightingSettings);

            settings.Enabled.Should().BeTrue();
            settings.Shapes.SelectMany(s => s.EnumerateGraphics()).Should().Contain(new ushort[] { 0x1940, 0x0E77, 0x1AD6, 0x1AD7 });

            var lighting = new ShapeLighting(Path.GetTempPath());
            lighting.Apply(settings);
            lighting.IsShaped(0x1940).Should().BeTrue();
            lighting.IsShaped(0x0E78).Should().BeFalse();
        }
    }
}
