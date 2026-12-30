// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // Boxes (chests, crates, counters): a top facing up over two front faces, and picked from
    // tiledata by the words of their names.
    public class ShapeBoxTests
    {
        private const int W = 44, H = 60;

        // A box art: a tile-sized footprint lifted by 20 pixels, as UO draws a crate seen from its front corner.
        private static bool[] BoxArt(int rise)
        {
            var opaque = new bool[W * H];

            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float off = MathF.Abs(x + 0.5f - 22f);

                    // Inside the top diamond (lifted) or between it and the bottom diamond's front edges.
                    bool inTop = off + MathF.Abs(y + 0.5f - (H - 22 - rise)) <= 22f;
                    bool inSides = off <= 22f && y + 0.5f >= H - 22 - rise && y + 0.5f <= H - off;

                    opaque[y * W + x] = inTop || inSides;
                }
            }

            return opaque;
        }

        private static (Vector3 Normal, float Height) At(ShapeNormals.Result r, int x, int y) => ShapeNormals.Unpack(r.Pixels[y * r.Width + x]);

        [Fact]
        public void TheTopFacesUpAndTheFrontFacesTurnSouthAndEast()
        {
            ShapeNormals.Result r = ShapeNormals.Box(BoxArt(20), W, H, 20).Value;

            At(r, 22, 10).Normal.Z.Should().BeGreaterThan(0.95f, "the top");
            At(r, 22, 10).Height.Should().Be(20);

            (Vector3 left, _) = At(r, 12, H - 15);
            left.X.Should().BeLessThan(-0.6f, "left of the front corner faces south (left, towards the viewer)");
            left.Y.Should().BeGreaterThan(0.6f);

            (Vector3 right, _) = At(r, 32, H - 15);
            right.X.Should().BeGreaterThan(0.6f, "right of it faces east");
            right.Y.Should().BeGreaterThan(0.6f);

            r.BaseX.Should().BeInRange(21, 23);
            r.BaseY.Should().Be(H - 1);
        }

        [Fact]
        public void SidesRiseFromTheirBottomEdge()
        {
            ShapeNormals.Result r = ShapeNormals.Box(BoxArt(20), W, H, 20).Value;

            At(r, 22, H - 2).Height.Should().BeLessThan(2f, "the front corner's foot");
            At(r, 22, H - 18).Height.Should().BeInRange(14f, 18f);
        }

        [Fact]
        public void AnEmptySpriteHasNoMap()
        {
            ShapeNormals.Box(new bool[W * H], W, H, 20).Should().BeNull();
        }

        private sealed class Tiles : ITileArtData
        {
            public readonly Dictionary<ushort, (string Name, TileFlag Flags, byte Height)> Statics = new Dictionary<ushort, (string, TileFlag, byte)>();

            public bool TryGetStatic(ushort graphic, out string name, out TileFlag flags, out byte height)
            {
                bool found = Statics.TryGetValue(graphic, out var s);
                (name, flags, height) = s;

                return found;
            }

            public bool TryGetLand(ushort graphic, out string name, out TileFlag flags)
            {
                name = null;
                flags = 0;

                return false;
            }

            public ushort RadarColour(int index) => 0;

            public float Greenness(ushort graphic) => 0f;

            public bool TryGetOpacity(ushort graphic, out bool[] opaque, out int width, out int height)
            {
                opaque = null;
                width = height = 0;

                return false;
            }
        }

        [Fact]
        public void BoxesArePickedByNameAmongSolidThingsOfTheirHeight()
        {
            var tiles = new Tiles();
            tiles.Statics[0x100] = ("counter", TileFlag.Impassable | TileFlag.Surface, 6);
            tiles.Statics[0x101] = ("wooden chest", TileFlag.Impassable, 4);
            tiles.Statics[0x102] = ("chest", 0, 5); // armour: not solid
            tiles.Statics[0x103] = ("stair cabinet", TileFlag.Surface, 22); // too tall
            tiles.Statics[0x104] = ("music box", 0, 0);
            tiles.Statics[0x105] = ("chest of drawers", TileFlag.Impassable | TileFlag.Wall, 8); // a wall piece
            tiles.Statics[0x106] = ("crates", TileFlag.Impassable, 3);

            var lighting = new ShapeLighting(Path.GetTempPath(), tiles);
            lighting.Apply(new ShapeLightingSettings
            {
                Enabled = true,
                Shapes = new List<ShapeEntry>
                {
                    new ShapeEntry { Name = "boxes", Shape = "box", Words = new List<string> { "counter", "chest", "crate*" } }
                }
            });

            lighting.IsBox(0x100).Should().BeTrue();
            lighting.IsBox(0x101).Should().BeTrue();
            lighting.IsBox(0x106).Should().BeTrue("crate* takes crates");
            lighting.IsShaped(0x100).Should().BeTrue();

            lighting.IsBox(0x102).Should().BeFalse();
            lighting.IsBox(0x103).Should().BeFalse();
            lighting.IsBox(0x104).Should().BeFalse();
            lighting.IsBox(0x105).Should().BeFalse();
        }

        [Fact]
        public void FlatTopsLieOnTheirTopButAreNotShaded()
        {
            var tiles = new Tiles();
            tiles.Statics[0x100] = ("counter", TileFlag.Impassable | TileFlag.Surface, 6);
            tiles.Statics[0x101] = ("wooden chest", TileFlag.Impassable, 4);

            var lighting = new ShapeLighting(Path.GetTempPath(), tiles);
            lighting.Apply(new ShapeLightingSettings
            {
                Enabled = true,
                Shapes = new List<ShapeEntry>
                {
                    new ShapeEntry { Name = "chests", Shape = "box", Words = new List<string> { "chest" } },
                    new ShapeEntry { Name = "counters", Shape = "top", Words = new List<string> { "counter" } }
                }
            });

            lighting.IsBox(0x100).Should().BeTrue();
            lighting.IsShaped(0x100).Should().BeFalse();
            lighting.IsBox(0x101).Should().BeTrue();
            lighting.IsShaped(0x101).Should().BeTrue();
        }

        [Fact]
        public void TheShippedSettingsMakeCountersBoxes()
        {
            string path = Path.Combine(Particles.ParticleTestLibrary.ShippedDataDirectory(), "..", "Lighting", ShapeLighting.FILE_NAME);
            ShapeLightingSettings settings = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(path), LightingJsonContext.Default.ShapeLightingSettings);

            var tiles = new Tiles();
            tiles.Statics[0x0B3F] = ("counter", TileFlag.Impassable | TileFlag.Surface, 6);
            tiles.Statics[0x0E77] = ("barrel", TileFlag.Impassable, 8);

            var lighting = new ShapeLighting(Path.GetTempPath(), tiles);
            lighting.Apply(settings);

            lighting.IsBox(0x0B3F).Should().BeTrue();
            lighting.IsShaped(0x0B3F).Should().BeFalse("a counter piece is lit as its top, its faces unshaded");
            lighting.IsBox(0x0E77).Should().BeFalse("barrels stay cylinders");
            lighting.IsShaped(0x0E77).Should().BeTrue();
        }
    }
}
