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

        // How far off the middle of its tile (x or y) a statue is put, by which way it looks: right or left on screen. For WorldLight.fx
        // to tell, which has more snow lie on its back.
        // A tree drawn in one piece with its trunk is put there, too: snow lies on its leaves only.
        private const float LOOKS = 0.125f;

        // When a fountain was last drawn. Its water moves, so its pieces are drawn anew each frame.
        private static uint _fountainAt;

        /// <summary>Whether there are fountains in view, by what was drawn just now.</summary>
        public static bool FountainsInView => _fountainAt != 0 && Time.Ticks - _fountainAt < 250;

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

                    return new WorldAnchor(WorldAnchorMode.Ground, land.X, land.Y, z, centreX, centreY + (land.Z - z) * 4)
                    {
                        Material = MaterialLibrary.Instance.LandSurface(land.Graphic),
                        Snow = land.Snow
                    };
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

                // As the one who died. Snow gathers on it little by little (BodyWeather), not as on things that have lain there.
                case Item { IsCorpse: true, OnGround: true } corpse:
                    return new WorldAnchor(WorldAnchorMode.Upright, corpse.X, corpse.Y, corpse.Z, centreX, centreY) { Snow = SnowHold.None };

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

            if (m.Fountain)
            {
                _fountainAt = Time.Ticks;
            }

            // What can be picked up is to be seen in the snow; furniture gets a little of it, fireplaces none.
            // Nor what stands in a room: tall plants and headboards would reach out of it, over its walls.
            bool none = obj is Item item && !item.IsLocked || m.Snow == SnowHold.None || IsSheltered(obj, graphic, ref data, in m);
            // Things of soil are snowed under like the ground: a dusting on soil stands for the face of a bank (SnowHold.Face).
            bool soil = m.Material is TileMaterial.Dirt or TileMaterial.Mud or TileMaterial.Grass or TileMaterial.Sand;
            SnowHold furniture = none ? SnowHold.None : soil ? m.Snow : SnowHold.Dusting;

            if (data.IsRoof)
            {
                // Flat at its own height, and lit past walls, as in the classic client.
                return new WorldAnchor(WorldAnchorMode.Unoccluded, obj.X, obj.Y, obj.Z, centreX, centreY) { Slope = RoofSlope(obj), Material = (byte)m.Material };
            }

            if (data.Height > 0 && ShapeLighting.Instance.IsTop(graphic))
            {
                // Counters, tables: lit as the plane of their top, so a row of them shades as one
                // surface rather than in steps, piece by piece.
                return new WorldAnchor(WorldAnchorMode.Ground, obj.X, obj.Y, obj.Z + data.Height, centreX, centreY - data.Height * 4) { Material = (byte)m.Material, Snow = furniture };
            }

            if (ShapeLighting.Instance.IsBox(graphic))
            {
                // A chest, drawers: a thing on its own, its top and faces turned by its relief. On the
                // plane of its top its faces would reach over the tiles in front, into shadows there.
                return new WorldAnchor(WorldAnchorMode.Upright, obj.X, obj.Y, obj.Z, centreX, centreY)
                {
                    Height = BoxHeight(data.Height, Client.Game.UO.Arts.GetArt(graphic).UV.Height),
                    Material = (byte)m.Material,
                    Snow = furniture
                };
            }

            // A column on its own has light all round it.
            bool column = m.Post && m.Back == WallEdge.None && obj.World?.Tiles is { } tiles && !tiles.WallBeside(obj.X, obj.Y, obj.Z, obj.Z + data.Height);

            if (column)
            {
                mode = WorldAnchorMode.Corner;
            }
            else if (m.Back != WallEdge.None)
            {
                mode = m.Back == WallEdge.Corner ? WorldAnchorMode.Corner : m.Back == WallEdge.South ? WorldAnchorMode.SouthEdge : WorldAnchorMode.EastEdge;
            }
            else if (m.Block == LightBlock.Edge || m.Edge != WallEdge.None)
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
            int height = wall ? m.Back != WallEdge.None ? data.Height : WallHeight(mode, m.Edge, data.Height, artHeight) : 0;

            // A low block with another on it, or a floor, shows no top: a line of it in the joint would catch light and snow.
            // Not a wall piece on no edge: its art is drawn off to one side, clear of what is on the others.
            bool aside = data.IsWall && m.Edge == WallEdge.None;

            if (height > 0 && height < LOW_WALL && !aside && IsBuiltOn(obj, mode, obj.Z + height))
            {
                height = 0;
            }

            // The top of a wall at the edge of a roof shows beside it, and over the room when the roof is hidden.
            none |= wall && height >= LOW_WALL && IsBesideRoof(obj, mode, obj.Z + height);

            // And what fills a gable is under the roof that slopes over it, down to the low pieces at its ends.
            none = none || data.IsWall && IsInGable(obj);

            // Nor does a block show its top that carries a floor or a wall: the supports of a bridge.
            none |= mode == WorldAnchorMode.Corner && data.IsSurface && !soil && data.Height >= LOW_WALL && HasCover(obj, obj.Z + data.Height);

            // Rocks and gravestones are snowed under like the ground, trees on their leaves, logs hardly.
            bool made = mode == WorldAnchorMode.Upright && !soil && m.Snow != SnowHold.Little && m.Material is not (TileMaterial.Foliage or TileMaterial.Stone);

            // Stairs: where each of their steps is.
            StairShape stairs = mode == WorldAnchorMode.Corner && !wall ? StairShape.Of(graphic) : null;

            if (m.Statue && mode == WorldAnchorMode.Upright && !none)
            {
                return new WorldAnchor(mode, obj.X + (m.Looks > 0 ? LOOKS : 0f), obj.Y + (m.Looks < 0 ? LOOKS : 0f), obj.Z, centreX, centreY)
                {
                    Snow = SnowHold.Little,
                    Material = WorldAnchor.STATUE
                };
            }

            return new WorldAnchor(mode, obj.X + (m.Trunk && !none && mode == WorldAnchorMode.Upright ? LOOKS : 0f), obj.Y, obj.Z, centreX, centreY)
            {
                Slope = stairs?.Slope ?? Microsoft.Xna.Framework.Vector2.Zero,
                Rise = stairs?.Middle ?? 0f,
                Snow = none ? SnowHold.None : made ? SnowHold.Dusting : m.Snow,
                Height = height,
                Material = mode == WorldAnchorMode.Ground && m.Paving ? WorldAnchor.PAVING : (byte)m.Material,
                Covered = height >= LOW_WALL && HasCover(obj, obj.Z + height),
                Column = column,
                Back = m.Back != WallEdge.None,
                Stair = m.Stair || mode == WorldAnchorMode.Corner && data.IsSurface && !data.IsWall && !none && IsLanding(obj, data.Height),
                Chimney = wall && IsChimney(data.Height, artHeight)
            };
        }

        // The most pixels a wall's thickness shows over its face, and how far under its top (z) what rests on it may start.
        // (Battlements a little more: the posts at their corners fill their tile.)
        private const int WALL_TOP = 24, LOW_TOP = 4;
        private const int COVER_UNDER = 3;

        // Lower walls are a foundation's lips and a parapet's blocks: one on another is no storey cut open.
        private const int LOW_WALL = 5;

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
            if (artHeight <= height * 4 + 22 + WALL_TOP + (height <= MaterialLibrary.LOW_PIECE ? LOW_TOP : 0))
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

        /// <summary>
        /// Whether a block is the landing stairs lead up to: as high as their last step, and no more of the same behind it.
        /// The edge of a larger platform is none.
        /// </summary>
        private static bool IsLanding(GameObject block, int height)
        {
            // Stairs are drawn on blocks of their own height.
            if (height < LOW_WALL || height > LOW_WALL * 2)
            {
                return false;
            }

            return LeadsUp(1, 0) || LeadsUp(0, 1) || LeadsUp(-1, 0) || LeadsUp(0, -1);

            bool LeadsUp(int dx, int dy) => Beside(dx, dy, true) && !Beside(-dx, -dy, false);

            // Stairs, or else another block under the open sky, whose top is as high on the tile over there.
            bool Beside(int dx, int dy, bool stairs)
            {
                for (GameObject o = block.World?.Map?.GetTile(block.X + dx, block.Y + dy, false); o != null; o = o.TNext)
                {
                    if (o is not (Static or Multi))
                    {
                        continue;
                    }

                    ref StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[o.Graphic];

                    if (data.IsSurface && !data.IsWall && System.Math.Abs(o.Z + data.Height - block.Z - height) <= 1
                        && MaterialLibrary.Instance.Static(o.Graphic).Stair == stairs && (stairs || !HasCover(o, o.Z + data.Height + LOW_WALL)))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Whether a floor, or a wall on the same edge as <paramref name="mode"/>, lies on a low block ending at z <paramref name="top"/>.</summary>
        private static bool IsBuiltOn(GameObject block, WorldAnchorMode mode, int top)
        {
            for (GameObject o = block.World?.Map?.GetTile(block.X, block.Y, false); o != null; o = o.TNext)
            {
                if (o == block || o.Z < top - 1 || o.Z > top + 1 || o is not (Static or Multi))
                {
                    continue;
                }

                ref StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[o.Graphic];
                ref readonly StaticMaterial m = ref MaterialLibrary.Instance.Static(o.Graphic);
                WallEdge edge = m.Edge != WallEdge.None ? m.Edge : m.ArtEdge;

                bool on = edge switch
                {
                    WallEdge.None => data.IsSurface || data.IsRoof,
                    WallEdge.South => mode != WorldAnchorMode.EastEdge,
                    WallEdge.East => mode != WorldAnchorMode.SouthEdge,
                    _ => true
                };

                if (on)
                {
                    return true;
                }
            }

            return false;
        }

        // Roofs and floors at least this far (z) over a thing keep the snow off it; a tree is taller than its shelter.
        private const int SHELTER = 10;
        private const int TREE = 8;

        /// <summary>
        /// Whether a thing stands under a roof or an upper floor. Not walls, trees and what lies flat: how
        /// open the sky is over each of their pixels says enough.
        /// </summary>
        private static bool IsSheltered(GameObject obj, ushort graphic, ref StaticTiles data, in StaticMaterial m)
        {
            if (data.Height == 0 || data.IsRoof || data.IsWall || data.IsDoor || m.Material == TileMaterial.Foliage && (data.Height >= TREE || data.IsFoliage))
            {
                return false;
            }

            return Rises(data.Height, data.IsSurface || data.IsBackground, Client.Game.UO.Arts.GetArt(graphic).UV.Height)
                && (HasRoof(obj, obj.X, obj.Y, obj.Z + System.Math.Max(data.Height - COVER_UNDER, SHELTER)) || IsUnderLand(obj, obj.Z + SHELTER));
        }

        /// <summary>Whether the land of its tile is over a thing, at z <paramref name="from"/> or higher: it stands in a cellar.</summary>
        private static bool IsUnderLand(GameObject obj, int from)
        {
            for (GameObject o = obj.World?.Map?.GetTile(obj.X, obj.Y, false); o != null; o = o.TNext)
            {
                if (o is Land land)
                {
                    return (land.IsStretched ? land.MinZ : land.Z) >= from;
                }
            }

            return false;
        }

        /// <summary>Whether a thing of a <paramref name="height"/> in tiledata stands up, by its art: a bed's headboard does, a floor does not.</summary>
        internal static bool Rises(int height, bool flat, int artHeight) =>
            height > FLAT_HEIGHT || !flat || artHeight > height * 4 + TILE_PIXELS + BOX_SLACK;

        /// <summary>Whether a roof begins on the tile past the edge a wall ending at z <paramref name="top"/> stands on.</summary>
        private static bool IsBesideRoof(GameObject wall, WorldAnchorMode mode, int top)
        {
            return mode != WorldAnchorMode.SouthEdge && HasRoof(wall, wall.X + 1, wall.Y, top - COVER_UNDER)
                || mode != WorldAnchorMode.EastEdge && HasRoof(wall, wall.X, wall.Y + 1, top - COVER_UNDER)
                || mode == WorldAnchorMode.Corner && HasRoof(wall, wall.X + 1, wall.Y + 1, top - COVER_UNDER);
        }

        /// <summary>Whether a wall piece has a roof over it on its own tile, or beginning beside it there and sloping up from it.</summary>
        private static bool IsInGable(GameObject wall)
        {
            for (GameObject o = wall.World?.Map?.GetTile(wall.X, wall.Y, false); o != null; o = o.TNext)
            {
                bool roof = o.Z >= wall.Z && o switch
                {
                    Static s => s.ItemData.IsRoof,
                    Multi m => m.ItemData.IsRoof,
                    _ => false
                };

                // On a flat roof as low as its foot a wall is a parapet, out in the open.
                if (roof && (o.Z > wall.Z || RoofSlope(o) != Microsoft.Xna.Framework.Vector2.Zero))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether a roof or floor lies on a tile at z <paramref name="from"/> or higher, hidden or not.</summary>
        private static bool HasRoof(GameObject of, int x, int y, int from)
        {
            for (GameObject o = of.World?.Map?.GetTile(x, y, false); o != null; o = o.TNext)
            {
                bool roof = o.Z >= from && o switch
                {
                    Static s => s.ItemData.IsRoof || s.ItemData.IsSurface || WorldTilePieces.IsChimney(in s.ItemData),
                    Multi m => m.ItemData.IsRoof || m.ItemData.IsSurface || WorldTilePieces.IsChimney(in m.ItemData),
                    _ => false
                };

                if (roof)
                {
                    return true;
                }
            }

            return false;
        }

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
