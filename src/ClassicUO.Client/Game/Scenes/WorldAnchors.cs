// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// Says how each world object's pixels lie in the world (see <see cref="WorldAnchor"/>): land,
    /// floors and rugs flat on the ground; walls on the front edge their art stands on; everything
    /// else upright through its tile. Effects and text get none.
    /// </summary>
    internal static class WorldAnchors
    {
        /// <summary>Things at most this tall (z) lie flat: floors, rugs, spilled things.</summary>
        private const int FLAT_HEIGHT = 2;

        /// <summary>
        /// The anchor for <paramref name="obj"/>, whose tile centre at its own z is drawn at
        /// (<paramref name="centreX"/>, <paramref name="centreY"/>) in draw space.
        /// </summary>
        public static WorldAnchor For(GameObject obj, float centreX, float centreY)
        {
            switch (obj)
            {
                case Land land:
                {
                    sbyte z = land.IsStretched ? land.AverageZ : land.Z;

                    return new WorldAnchor(WorldAnchorMode.Ground, land.X, land.Y, z, centreX, centreY + (land.Z - z) * 4);
                }

                case Mobile mobile:
                {
                    // Walking mobiles are drawn between tiles; move the anchor with them.
                    float ox = mobile.Offset.X;
                    float oy = mobile.Offset.Y;
                    float d = ox / 22f;
                    float s = oy / 22f;

                    return new WorldAnchor
                    (
                        WorldAnchorMode.Upright,
                        mobile.X + (s + d) * 0.5f,
                        mobile.Y + (s - d) * 0.5f,
                        mobile.Z,
                        centreX + ox,
                        centreY + oy
                    );
                }

                case Static s:
                    return ForStatic(s, s.Graphic, ref s.ItemData, centreX, centreY);

                case Multi m:
                    return ForStatic(m, m.Graphic, ref m.ItemData, centreX, centreY);

                case Item item when item.OnGround:
                    return ForStatic(item, item.Graphic, ref item.ItemData, centreX, centreY);

                default:
                    return default;
            }
        }

        // A roof's next piece up or down is a step of 3 z; more than this is another roof.
        private const int ROOF_STEP = 4;

        /// <summary>How a roof piece rises to the east and to the south, in z a tile, by the pieces around it.</summary>
        private static Microsoft.Xna.Framework.Vector2 RoofSlope(GameObject roof)
        {
            float Along(int dx, int dy)
            {
                bool ahead = RoofBeside(roof, dx, dy, out int up);
                bool behind = RoofBeside(roof, -dx, -dy, out int down);

                return ahead && behind ? (up - down) * 0.5f : ahead ? up : behind ? -down : 0f;
            }

            return new Microsoft.Xna.Framework.Vector2(Along(1, 0), Along(0, 1));
        }

        /// <summary>Whether the same roof goes on a tile over, and how much higher (<paramref name="rise"/>) it is there.</summary>
        private static bool RoofBeside(GameObject roof, int dx, int dy, out int rise)
        {
            rise = int.MaxValue;

            for (GameObject o = roof.World?.Map?.GetTile(roof.X + dx, roof.Y + dy, false); o != null; o = o.TNext)
            {
                bool isRoof = o switch
                {
                    Static s => s.ItemData.IsRoof,
                    Multi m => m.ItemData.IsRoof,
                    _ => false
                };

                if (isRoof && System.Math.Abs(o.Z - roof.Z) <= ROOF_STEP && System.Math.Abs(o.Z - roof.Z) < System.Math.Abs((long)rise))
                {
                    rise = o.Z - roof.Z;
                }
            }

            return rise != int.MaxValue;
        }

        private static WorldAnchor ForStatic(GameObject obj, ushort graphic, ref StaticTiles data, float centreX, float centreY)
        {
            WorldAnchorMode mode;
            ref readonly StaticMaterial m = ref MaterialLibrary.Instance.Static(graphic);

            if (data.IsRoof)
            {
                // Flat at its own height, and lit past walls, as in the classic client.
                return new WorldAnchor(WorldAnchorMode.Unoccluded, obj.X, obj.Y, obj.Z, centreX, centreY) { Slope = RoofSlope(obj) };
            }

            if (data.Height > 0 && ShapeLighting.Instance.IsTop(graphic))
            {
                // Counters, tables: lit as the plane of their top, so a row of them shades as one
                // surface rather than in steps, piece by piece.
                return new WorldAnchor(WorldAnchorMode.Ground, obj.X, obj.Y, obj.Z + data.Height, centreX, centreY - data.Height * 4);
            }

            if (ShapeLighting.Instance.IsBox(graphic))
            {
                // A chest, drawers: a thing on its own, its top and faces turned by its relief. On the
                // plane of its top its faces would reach over the tiles in front, into shadows there.
                return new WorldAnchor(WorldAnchorMode.Upright, obj.X, obj.Y, obj.Z, centreX, centreY)
                {
                    Height = BoxHeight(data.Height, Client.Game.UO.Arts.GetArt(graphic).UV.Height)
                };
            }

            if (m.Block == LightBlock.Edge || m.Edge != WallEdge.None)
            {
                mode = m.Edge switch
                {
                    WallEdge.South => WorldAnchorMode.SouthEdge,
                    WallEdge.East => WorldAnchorMode.EastEdge,
                    WallEdge.Corner => WorldAnchorMode.Corner,
                    _ => WorldAnchorMode.Upright
                };
            }
            else if (m.ArtEdge != WallEdge.None)
            {
                // A wall piece on no single edge by the whole of its art (an arch, its opening
                // under it) still stands on the edge its art fills: through the tile's centre its
                // pixels would land behind that edge, in the wall tile beside it.
                mode = m.ArtEdge == WallEdge.Corner ? WorldAnchorMode.Corner
                    : m.ArtEdge == WallEdge.South ? WorldAnchorMode.SouthEdge
                    : WorldAnchorMode.EastEdge;
            }
            else if (m.Stands)
            {
                // Flowers, curtains: laid flat, their tops would be on the tiles behind, past any wall there.
                mode = WorldAnchorMode.Upright;
            }
            else if (data.Height <= FLAT_HEIGHT && (data.IsSurface || data.IsBackground) && !data.IsRoof)
            {
                mode = WorldAnchorMode.Ground;
            }
            else if (data.IsSurface && !data.IsRoof)
            {
                // A solid block to stand on (a foundation block, a step): what shows is its top and
                // its two front faces, all in front of the plane through its front corner. Through
                // the tile's centre they would lie behind its own front edges, shaded by a wall there.
                mode = WorldAnchorMode.Corner;
            }
            else
            {
                mode = WorldAnchorMode.Upright;
            }

            // Only walls: a solid block's top is part of what is seen of it.
            bool wall = mode is WorldAnchorMode.SouthEdge or WorldAnchorMode.EastEdge || mode == WorldAnchorMode.Corner && !data.IsSurface;

            int artHeight = wall ? Client.Game.UO.Arts.GetArt(graphic).UV.Height : 0;
            int height = wall ? WallHeight(mode, m.Edge, data.Height, artHeight) : 0;

            return new WorldAnchor(mode, obj.X, obj.Y, obj.Z, centreX, centreY)
            {
                Height = height,
                Covered = height > 0 && HasCover(obj, obj.Z + height),
                Chimney = wall && IsChimney(data.Height, artHeight)
            };
        }

        // The most pixels a wall's thickness shows over its face, and how far under its top (z) what rests on it may start.
        private const int WALL_TOP = 24;
        private const int COVER_UNDER = 3;

        // A tile's diamond on screen, and the least height (z) of a full wall.
        private const int TILE_PIXELS = 44;
        private const int FULL_WALL = 20;

        /// <summary>
        /// How tall a wall piece's faces are, in z, for telling them from its top: its height in
        /// tiledata when its art (<paramref name="artHeight"/> pixels tall) agrees. A block filling both
        /// edges whose art rises up to a tile over that (a fireplace with its chimney) is as tall as its
        /// art shows. 0 for others, no plain wall with a top.
        /// </summary>
        internal static int WallHeight(WorldAnchorMode mode, WallEdge edge, int height, int artHeight)
        {
            if (artHeight <= height * 4 + 22 + WALL_TOP)
            {
                return height;
            }

            bool block = mode == WorldAnchorMode.Corner && edge == WallEdge.Corner;

            return block && IsChimney(height, artHeight) ? (artHeight - TILE_PIXELS) / 4 : 0;
        }

        /// <summary>Whether a wall's art goes on, up to a tile, over its own height and through the floor above: a fireplace's.</summary>
        internal static bool IsChimney(int height, int artHeight) =>
            height >= FULL_WALL && artHeight > height * 4 + 22 + WALL_TOP && artHeight <= height * 4 + TILE_PIXELS * 2;

        // Art this much taller (pixels) than a tile's diamond over its height is a taller thing.
        private const int BOX_SLACK = 8;

        /// <summary>
        /// How high the flat top of a chest or drawers is, in z: its height in tiledata, or as its art
        /// (<paramref name="artHeight"/> pixels tall) shows when that is clearly taller.
        /// </summary>
        internal static int BoxHeight(int height, int artHeight) =>
            artHeight > height * 4 + TILE_PIXELS + BOX_SLACK ? (artHeight - TILE_PIXELS) / 4 : height;

        /// <summary>Whether a roof, floor or wall lies on a wall ending at z <paramref name="top"/>, hidden or not.</summary>
        private static bool HasCover(GameObject wall, int top)
        {
            for (GameObject o = wall.World?.Map?.GetTile(wall.X, wall.Y, false); o != null; o = o.TNext)
            {
                if (o.Z < top - COVER_UNDER || o.Z <= wall.Z)
                {
                    continue;
                }

                bool rests = o switch
                {
                    Static s => s.ItemData.IsRoof || s.ItemData.IsSurface || s.ItemData.IsWall,
                    Multi m => m.ItemData.IsRoof || m.ItemData.IsSurface || m.ItemData.IsWall,
                    _ => false
                };

                if (rests)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
