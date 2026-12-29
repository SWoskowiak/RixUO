// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // Art taller than a storey is cut at the floor above it, so a downstairs chimney does not
    // poke through the upstairs floor. Art heights are the real ones from Art.mul.
    public class CeilingCropTests
    {
        [Fact]
        public void ASandstoneChimneyIsCutAtTheCentreOfTheFloorAbove()
        {
            // Fireplace 0x0475 is 168 px tall; the floor above sits 20 z up. Its centre line is
            // 22 + 80 px above the art's bottom, so the 66 rows above that are cut.
            GameObject.CropRows(168, 20).Should().Be(66);
            GameObject.CropRows(166, 20).Should().Be(64); // home hearth
        }

        [Theory]
        [InlineData(124)] // a plain wall ends exactly at the floor above
        [InlineData(125)] // sandstone and bamboo walls, a pixel past it
        [InlineData(133)] // stone walls with a raised cap
        [InlineData(134)] // cave walls
        public void WallsThatOnlyJustReachTheFloorAboveAreLeftWhole(int artHeight)
        {
            GameObject.CropRows(artHeight, 20).Should().Be(0);
        }

        [Fact]
        public void PreBuiltHouseFloorsAndWallsMarkTheStoreyAbove()
        {
            // Pre-built houses (the sandstone patio house) flag every piece "don't remove".
            const CUSTOM_HOUSE_MULTI_OBJECT_FLAGS BUILT = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_DONT_REMOVE;

            GameObject.IsStoreyPiece(TileFlag.Surface, BUILT).Should().BeTrue("a floor of the house");
            GameObject.IsStoreyPiece(TileFlag.Wall, BUILT).Should().BeTrue("a wall of the upper storey");
            GameObject.IsStoreyPiece(TileFlag.Surface, 0).Should().BeTrue("a map static floor");
            GameObject.IsStoreyPiece(TileFlag.None, CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_FLOOR).Should().BeTrue("a custom house floor");
        }

        [Fact]
        public void RoofsPreviewsAndDecorDoNotCount()
        {
            GameObject.IsStoreyPiece(TileFlag.Surface | TileFlag.Roof, CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_DONT_REMOVE)
                .Should().BeFalse("chimneys rise through roofs");
            GameObject.IsStoreyPiece(TileFlag.Surface, CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PREVIEW).Should().BeFalse("a piece being placed");
            GameObject.IsStoreyPiece(TileFlag.Surface, CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER).Should().BeFalse("hidden while customizing");
            GameObject.IsStoreyPiece(TileFlag.None, 0).Should().BeFalse("decor is not a floor");
        }

        [Fact]
        public void OnlyAFloorAStoreyUpCounts()
        {
            GameObject.CropRows(168, 5).Should().Be(0, "a surface 5 z up is a step or shelf, not the floor above");
            GameObject.CropRows(168, 30).Should().Be(0, "the chimney does not reach a floor 30 z up by enough to cut");
            GameObject.CropRows(268, 40).Should().Be(268 - 22 - 160, "a two-storey wall is cut at the floor two storeys up");
        }
    }
}
