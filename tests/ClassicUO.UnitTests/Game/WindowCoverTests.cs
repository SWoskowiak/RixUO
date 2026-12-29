// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.Scenes;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // A window's glow is a light-map pool with no depth: something standing right in front of the
    // window (a fireplace's chimney) would be lit by it, so a covered window does not glow.
    public class WindowCoverTests
    {
        [Fact]
        public void TheTileInFrontFollowsTheWall()
        {
            WindowCover.FrontTiles(wallAlongX: true, wallAlongY: false).Should().Be((true, false), "south of a window in a wall along x");
            WindowCover.FrontTiles(wallAlongX: false, wallAlongY: true).Should().Be((false, true), "east of a window in a wall along y");
            WindowCover.FrontTiles(false, false).Should().Be((true, true), "a lone window: either");
            WindowCover.FrontTiles(true, true).Should().Be((false, false), "at a corner the next wall piece is in front");
        }

        [Fact]
        public void ASandstoneFireplaceCoversTheWindowBehindIt()
        {
            // The case seen in game: fireplace 0x047B (wall, light, height 20) on the tile south of
            // window 0x015C, both at z 6.
            WindowCover.Covers(TileFlag.Wall | TileFlag.LightSource, 20, 6, 6).Should().BeTrue();
            WindowCover.Covers(TileFlag.Impassable, 15, 6, 6).Should().BeTrue("a tall bookcase");
        }

        [Fact]
        public void LowFlatOrOtherFloorPiecesDoNotCover()
        {
            WindowCover.Covers(TileFlag.Impassable, 5, 6, 6).Should().BeFalse("a low table");
            WindowCover.Covers(TileFlag.Surface | TileFlag.Background, 0, 6, 6).Should().BeFalse("the floor");
            WindowCover.Covers(TileFlag.Wall | TileFlag.Window, 20, 6, 6).Should().BeFalse("another window");
            WindowCover.Covers(TileFlag.Door | TileFlag.Impassable, 20, 6, 6).Should().BeFalse("a door");
            WindowCover.Covers(TileFlag.Wall, 20, 26, 6).Should().BeFalse("a wall on the storey above");
        }

        [Fact]
        public void WallPiecesBesideTheWindowShowWhichWayItRuns()
        {
            WindowCover.IsWallPiece(TileFlag.Wall, 6, 6).Should().BeTrue();
            WindowCover.IsWallPiece(TileFlag.Wall | TileFlag.Window | TileFlag.LightSource, 6, 6).Should().BeTrue();
            WindowCover.IsWallPiece(TileFlag.Surface, 6, 6).Should().BeFalse();
            WindowCover.IsWallPiece(TileFlag.Wall, 26, 6).Should().BeFalse("a wall upstairs");
        }
    }
}
