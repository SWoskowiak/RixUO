using System;
using System.Linq;
using ClassicUO.Game.Particles;
using ClassicUO.Game.Plants;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Plants
{
    public class PlantPiecesTests
    {
        [Fact]
        public void EachFlowerIsAPieceAndAThicketIsCutWithNothingLost()
        {
            // Two flowers, their stalks leaning over each other's columns, and below them a thicket.
            const int W = 60, H = 50;
            var pixels = new uint[W * H];

            for (int i = 0; i < 15; i++)
            {
                pixels[i * W + 5 + i / 2] = pixels[i * W + 12 + i / 2] = 1;
            }

            for (int y = 25; y < H; y++)
            {
                for (int x = 0; x < W; x += 2)
                {
                    pixels[y * W + x] = 1;
                }
            }

            PlantPiece[] pieces = PlantPieces.Of(pixels, W, H);

            pieces.Count(p => p.Bounds.Bottom <= 15).Should().Be(2);
            pieces.Count(p => p.Bounds.Top >= 25).Should().BeGreaterThan(3);

            for (int i = 0; i < pixels.Length; i++)
            {
                int held = pieces.Count(p => p.Parts.Any(r => r.Contains(i % W, i / W)));
                (held > 0 || pixels[i] == 0).Should().BeTrue();
                (held < 2 || i / W >= 25).Should().BeTrue("no flower takes a piece of the other along");
            }
        }

        [Theory]
        [InlineData(0.001f)]
        [InlineData(0.016f)]
        public void SomeoneWalksHoweverOftenTheWorldIsUpdated(float dt)
        {
            // Walkers move by whole pixels, 22 to a tile.
            var walkers = new Walkers(null);

            for (float t = 0f; t < 1f; t += dt)
            {
                walkers.Now.Clear();
                walkers.See(1, new Vector2(MathF.Floor(t * 2.5f * 22f) / 22f, 0f), 0f, dt);

                if (t > 0.1f)
                {
                    walkers.Now.Should().ContainSingle().Which.Speed.X.Should().BeInRange(1.5f, 3.5f);
                }
            }
        }

        [Fact]
        public void TheTipLeansAndTheFootStays()
        {
            var piece = new Rectangle(0, 10, 12, 30);

            Rustle.ShiftOf(3f, piece, 10).Should().Be(3);
            Rustle.ShiftOf(3f, piece, 39).Should().Be(0);
        }
    }
}
