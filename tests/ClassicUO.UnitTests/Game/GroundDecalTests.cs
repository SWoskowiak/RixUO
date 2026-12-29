// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // Flat things lying on the floor (furs, dropped weapons) are drawn cut along the tile diamonds
    // they cover, each piece at its own tile's depth, so what spills over the tiles behind does
    // not cover whoever stands there.
    public class GroundDecalTests
    {
        private static readonly Vector2 Center = new Vector2(100, 100);

        // Furs 0x11FA: 88 x 65, drawn centred on its tile with its bottom 22 px below the centre.
        private const float FurLeft = 100 - 44, FurTop = 100 + 22 - 65, FurRight = 100 + 44, FurBottom = 100 + 22;

        private static (int Count, int[] Rows, int[] Counts, Vector2[] Corners) SplitFur()
        {
            var rows = new int[GroundDecal.MAX_PIECES];
            var counts = new int[GroundDecal.MAX_PIECES];
            var corners = new Vector2[GroundDecal.MAX_PIECES * GroundDecal.MAX_CORNERS];
            int n = GroundDecal.Split(FurLeft, FurTop, FurRight, FurBottom, Center, rows, counts, corners);

            return (n, rows, counts, corners);
        }

        private static ReadOnlySpan<Vector2> Piece(Vector2[] corners, int[] counts, int i)
        {
            return corners.AsSpan(i * GroundDecal.MAX_CORNERS, counts[i]);
        }

        private static Vector2 Centroid(ReadOnlySpan<Vector2> poly)
        {
            Vector2 sum = Vector2.Zero;

            foreach (Vector2 p in poly)
            {
                sum += p;
            }

            return sum / poly.Length;
        }

        private static bool Inside(ReadOnlySpan<Vector2> poly, Vector2 p)
        {
            // Convex and clockwise on screen: p is on the inner side of every edge.
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];

                if ((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X) < 0f)
                {
                    return false;
                }
            }

            return true;
        }

        [Fact]
        public void ThePiecesCoverTheWholeSpriteOnce()
        {
            var (n, _, counts, corners) = SplitFur();

            float area = 0f;

            for (int i = 0; i < n; i++)
            {
                area += GroundDecal.Area(Piece(corners, counts, i));
            }

            area.Should().BeApproximately(88 * 65, 0.01f);
        }

        [Fact]
        public void EachPieceLiesOnTheTileItIsDrawnFor()
        {
            var (n, rows, counts, corners) = SplitFur();

            for (int i = 0; i < n; i++)
            {
                ReadOnlySpan<Vector2> poly = Piece(corners, counts, i);
                Vector2 c = Centroid(poly) - Center;

                // The tile under the centroid, in world tiles from the object's: its row is x + y.
                float tileX = MathF.Round((c.X + c.Y) / 44f);
                float tileY = MathF.Round((c.Y - c.X) / 44f);
                (tileX + tileY).Should().Be(rows[i]);

                var tile = new Vector2((tileX - tileY) * 22f, (tileX + tileY) * 22f);

                foreach (Vector2 p in poly)
                {
                    Vector2 d = p - Center - tile;
                    (MathF.Abs(d.X) + MathF.Abs(d.Y)).Should().BeLessThanOrEqualTo(22.01f);
                }
            }
        }

        [Fact]
        public void TheFeetOfSomeoneOnATileBehindLieOnAPieceDrawnBehindThem()
        {
            var (n, rows, counts, corners) = SplitFur();

            // Tiles behind, left and right, are a row back; the tile straight behind two rows.
            (Vector2 Feet, int Row)[] behind =
            {
                (Center + new Vector2(-22, -22), -1),
                (Center + new Vector2(22, -22), -1),
                (Center + new Vector2(-30, -18), -1),
                (Center + new Vector2(0, -40), -2)
            };

            foreach (var (feet, row) in behind)
            {
                int found = -1;

                for (int i = 0; i < n; i++)
                {
                    if (Inside(Piece(corners, counts, i), feet))
                    {
                        found = i;
                    }
                }

                found.Should().BeGreaterThanOrEqualTo(0, $"the fur covers {feet}");
                rows[found].Should().Be(row);
            }
        }

        [Fact]
        public void ThePartOnItsOwnTileStaysAtItsOwnDepth()
        {
            var (n, rows, counts, corners) = SplitFur();
            int own = -1;

            for (int i = 0; i < n; i++)
            {
                if (Inside(Piece(corners, counts, i), Center + new Vector2(0, 5)))
                {
                    own = i;
                }
            }

            rows[own].Should().Be(0);
            GroundDecal.Area(Piece(corners, counts, own)).Should().BeApproximately(44 * 44 / 2, 0.01f);
        }

        [Theory]
        [InlineData(0x11F4)]
        [InlineData(0x11FB)]
        [InlineData(0x1F73)]
        public void FursAreFlat(int graphic)
        {
            GroundDecal.IsFlat((ushort)graphic, new StaticTiles()).Should().BeTrue();
        }

        [Theory]
        [InlineData(0x0B4E)] // chair, 88 x 84 and as "low" as furs in tiledata
        [InlineData(0x0B32)] // throne
        [InlineData(0x2D95)] // statuette
        public void UprightThingsAreNotFlat(int graphic)
        {
            GroundDecal.IsFlat((ushort)graphic, new StaticTiles()).Should().BeFalse();
        }

        [Fact]
        public void WearablesAreFlatButHeldLightsAreNot()
        {
            GroundDecal.IsFlat(0x0F62, new StaticTiles { Flags = TileFlag.Wearable }).Should().BeTrue(); // spear
            GroundDecal.IsFlat(0x0A25, new StaticTiles { Flags = TileFlag.Wearable | TileFlag.LightSource }).Should().BeFalse();
        }

        [Fact]
        public void ArtThatBarelyLeavesItsTileIsDrawnWhole()
        {
            GroundDecal.Overhangs(45, 45).Should().BeFalse();
            GroundDecal.Overhangs(48, 44).Should().BeFalse();
            GroundDecal.Overhangs(88, 65).Should().BeTrue();
            GroundDecal.Overhangs(44, 60).Should().BeTrue();
        }
    }
}
