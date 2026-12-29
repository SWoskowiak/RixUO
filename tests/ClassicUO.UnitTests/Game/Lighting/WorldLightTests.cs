// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text.Json;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // The sun's way across the sky and its shadow map's view, relief from art, and the switches.
    public class WorldLightTests
    {
        [Fact]
        public void TheSunRisesInTheEastPassesSouthAndSetsInTheWest()
        {
            Vector3 morning = SunShadows.Toward(ObjectShadows.SUNRISE, false);
            Vector3 noon = SunShadows.Toward((ObjectShadows.SUNRISE + ObjectShadows.SUNSET) / 2f, false);
            Vector3 evening = SunShadows.Toward(ObjectShadows.SUNSET, false);

            morning.X.Should().BeGreaterThan(0.8f);
            noon.Y.Should().BeGreaterThan(0.5f);
            evening.X.Should().BeLessThan(-0.8f);
            noon.Z.Should().BeGreaterThan(morning.Z);

            foreach (Vector3 v in new[] { morning, noon, evening, SunShadows.Toward(null, false), SunShadows.Toward(0f, false), SunShadows.Toward(3f, true) })
            {
                v.Length().Should().BeApproximately(1f, 0.001f);
                (v.Z / MathF.Sqrt(v.X * v.X + v.Y * v.Y)).Should().BeGreaterThan(0.5f, "no shadow is more than twice as long as the thing");
            }
        }

        [Fact]
        public void TheSunsMapStaysPutWhileItsViewMoves()
        {
            // Where a fixed place falls between the map's texels must not change as the player walks.
            Vector3 toward = SunShadows.Toward(9.3f, false);
            var place = new Vector3(1430.3f, 1701.7f, 2.5f);

            (float, float) Texel(Vector2 player)
            {
                SunView v = SunView.Around(toward, player, new Vector3(player, 0f), 28f, 48f, 2048);
                Vector3 d = place - new Vector3(player, 0f) - v.Centre;
                float size = 2f * 28f / 2048f;
                float a = Vector3.Dot(d, v.Right) / size, b = Vector3.Dot(d, v.Up) / size;

                return (a - MathF.Floor(a), b - MathF.Floor(b));
            }

            (float a0, float b0) = Texel(new Vector2(1434f, 1699f));

            foreach (Vector2 player in new[] { new Vector2(1435f, 1699f), new Vector2(1434f, 1700f), new Vector2(1441f, 1690f) })
            {
                (float a, float b) = Texel(player);
                MathF.Abs(MathF.IEEERemainder(a - a0, 1f)).Should().BeLessThan(0.05f);
                MathF.Abs(MathF.IEEERemainder(b - b0, 1f)).Should().BeLessThan(0.05f);
            }
        }

        private const uint DARK = 0xFF202020, LIGHT = 0xFFE0E0E0;

        [Fact]
        public void PaintedLighterStandsOut()
        {
            // A light band down the middle of a dark surface: its sides lean away from it.
            const int size = 12;
            var pixels = new uint[size * size];

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = i % size is >= 5 and <= 7 ? LIGHT : DARK;
            }

            var slopes = new Vector2[pixels.Length];
            SpriteRelief.Compute(pixels, size, size, ReliefKind.Surface, slopes);
            int row = 6 * size;

            slopes[row + 4].X.Should().BeLessThan(-0.1f);
            slopes[row + 8].X.Should().BeGreaterThan(0.1f);
            slopes[row + 6].X.Should().BeApproximately(0f, 0.001f);
            slopes[row + 1].Should().Be(Vector2.Zero);
            slopes[row + 4].Y.Should().BeApproximately(0f, 0.001f);
        }

        [Fact]
        public void AStandingThingCurvesAwayAtItsOutline()
        {
            const int size = 16;
            var pixels = new uint[size * size];

            for (int y = 2; y < 14; y++)
            {
                for (int x = 4; x < 12; x++)
                {
                    pixels[y * size + x] = DARK;
                }
            }

            var slopes = new Vector2[pixels.Length];
            SpriteRelief.Compute(pixels, size, size, ReliefKind.Round, slopes);

            slopes[8 * size + 4].X.Should().BeLessThan(-0.5f);
            slopes[8 * size + 11].X.Should().BeGreaterThan(0.5f);
            slopes[2 * size + 8].Y.Should().BeGreaterThan(0.3f);
            slopes[13 * size + 8].Y.Should().BeLessThan(-0.3f);
            slopes[0].Should().Be(Vector2.Zero, "nothing is there");
        }

        [Theory]
        [InlineData(0f, 0.8f, 0.6f)]
        [InlineData(0.6f, 0.7f, 0.387f)]
        [InlineData(-1f, 1f, 0f)] // a chest's south face
        [InlineData(1f, 1f, 0f)]  // and its east face
        public void AShapesNormalsComeBackFromItsSlopes(float x, float y, float z)
        {
            static uint Byte(float v) => (uint)MathF.Round((v + 1f) * 127.5f);
            var n = Vector3.Normalize(new Vector3(x, y, z));
            var slopes = new Vector2[1];
            ArtRelief.FromNormals(new[] { Byte(n.X) | Byte(n.Y) << 8 | Byte(n.Z) << 16 | 1u << 24 }, 1, slopes);

            // As the world shader puts them together (IsometricWorld.fx WorldNormal).
            var plane = new Vector3(0f, 0.70710678f, 0.70710678f);
            Vector3 back = Vector3.Normalize(plane + Vector3.UnitX * slopes[0].X + Vector3.UnitZ * slopes[0].Y);

            Vector3.Distance(back, n).Should().BeLessThan(0.02f);
        }

        [Fact]
        public void AChestsTopStillFacesNearlyStraightUp()
        {
            var slopes = new Vector2[1];
            ArtRelief.FromNormals(new[] { ShapeNormals.Pack(Vector3.UnitZ, 8f) }, 1, slopes);

            Vector3.Normalize(new Vector3(slopes[0].X, 0.70710678f, 0.70710678f + slopes[0].Y)).Z.Should().BeGreaterThan(0.95f);
        }

        [Theory]
        [InlineData(false, 20, 120, 20)]  // a wall
        [InlineData(true, 20, 166, 30)]    // a fireplace: up to its chimney's rim
        [InlineData(true, 35, 168, 35)]
        [InlineData(false, 20, 130, 0)]   // the strip beside it, on one plane
        [InlineData(true, 20, 245, 0)]     // a column
        [InlineData(true, 10, 107, 0)]     // a vat
        public void OnlyWallsAndFireplacesHaveFacesAndATop(bool corner, int height, int artHeight, int want)
        {
            WorldAnchors.WallHeight(corner ? WorldAnchorMode.Corner : WorldAnchorMode.SouthEdge, corner ? WallEdge.Corner : WallEdge.South, height, artHeight).Should().Be(want);
        }

        [Theory]
        [InlineData(20, 120, false)] // a wall
        [InlineData(20, 130, true)]  // the narrow half of a fireplace
        [InlineData(20, 166, true)]
        [InlineData(20, 245, false)] // a column
        [InlineData(10, 107, false)] // a vat
        public void AFireplaceGoesUpThroughTheFloorOverIt(int height, int artHeight, bool want)
        {
            WorldAnchors.IsChimney(height, artHeight).Should().Be(want);
        }

        [Theory]
        [InlineData(8, 75, 8)]   // drawers
        [InlineData(4, 50, 4)]   // a chest
        [InlineData(0, 76, 8)]   // no height in tiledata: by its art
        public void ABoxIsAsTallAsItsArtShows(int height, int artHeight, int want)
        {
            WorldAnchors.BoxHeight(height, artHeight).Should().Be(want);
        }

        [Fact]
        public void TheCommandTurnsPartsOffAndOnAgain()
        {
            var s = new WorldLightSettings();

            WorldLightSettings.Command(s, null).Should().Contain("sunShadows on");
            WorldLightSettings.Command(s, "SUNSHADOWS").Should().Contain("sunShadows off");
            s.SunShadows.Should().BeFalse();
            WorldLightSettings.Command(s, "sunShadows");
            s.SunShadows.Should().BeTrue();
            WorldLightSettings.Command(s, "nothing").Should().Contain("no 'nothing'");
        }

        [Fact]
        public void TheShippedFileSaysWhatTheClientDoesByItself()
        {
            string directory = AppContext.BaseDirectory;

            while (directory != null && !Directory.Exists(Path.Combine(directory, "src", "ClassicUO.Client")))
            {
                directory = Path.GetDirectoryName(directory);
            }

            directory.Should().NotBeNull();
            string text = File.ReadAllText(Path.Combine(directory, "src", "ClassicUO.Client", "Data", "Lighting", ShapeLighting.FILE_NAME));
            ShapeLightingSettings shipped = JsonSerializer.Deserialize(text, LightingJsonContext.Default.ShapeLightingSettings);

            shipped.World.Should().BeEquivalentTo(new WorldLightSettings());
        }
    }
}
