// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Managers;
using ClassicUO.IO;
using ClassicUO.Assets;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.GameObjects
{
    enum ObjectHandlesStatus
    {
        NONE,
        OPEN,
        CLOSED,
        DISPLAYING
    }

    internal abstract partial class GameObject
    {
        public byte AlphaHue;
        public bool AllowedToDraw = true;
        public bool InChunkMesh;
        public int MeshSpriteIndex = -1;
        public ObjectHandlesStatus ObjectHandlesStatus;
        public Rectangle FrameInfo;
        protected bool IsFlipped;

        public abstract bool Draw(UltimaBatcher2D batcher, int posX, int posY, float depth);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float CalculateDepthZ()
        {
            int x = X;
            int y = Y;
            int z = PriorityZ;

            // Offsets are in SCREEN coordinates
            if (Offset.X > 0 && Offset.Y < 0)
            {
                // North
            }
            else if (Offset.X > 0 && Offset.Y == 0)
            {
                // Northeast
                x++;
            }
            else if (Offset.X > 0 && Offset.Y > 0)
            {
                // East
                z += Math.Max(0, (int)Offset.Z);
                x++;
            }
            else if (Offset.X == 0 && Offset.Y > 0)
            {
                // Southeast
                x++;
                y++;
            }
            else if (Offset.X < 0 && Offset.Y > 0)
            {
                // South
                z += Math.Max(0, (int)Offset.Z);
                y++;
            }
            else if (Offset.X < 0 && Offset.Y == 0)
            {
                // Southwest
                y++;
            }
            else if (Offset.X < 0 && Offset.Y > 0)
            {
                // West
            }
            else if (Offset.X == 0 && Offset.Y < 0)
            {
                // Northwest
            }

            return (x + y) + (127 + z) * 0.01f;
        }

        public Rectangle GetOnScreenRectangle()
        {
            Rectangle prect = Rectangle.Empty;

            prect.X = (int)(RealScreenPosition.X - FrameInfo.X + 22 + Offset.X);
            prect.Y = (int)(RealScreenPosition.Y - FrameInfo.Y + 22 + (Offset.Y - Offset.Z));
            prect.Width = FrameInfo.Width;
            prect.Height = FrameInfo.Height;

            return prect;
        }

        public virtual bool TransparentTest(int z)
        {
            return false;
        }

        protected static void DrawStatic(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            Vector3 hue,
            float depth,
            bool isWet = false
        )
        {
            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);

            if (artInfo.Texture != null)
            {
                ref var index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);
                index.Width = (short)((artInfo.UV.Width >> 1) - 22);
                index.Height = (short)(artInfo.UV.Height - 44);

                x -= index.Width;
                y -= index.Height;

                var pos = new Vector2(x, y);
                var scale = Vector2.One;
                if (isWet)
                {
                    batcher.Draw(
                        artInfo.Texture,
                        pos,
                        artInfo.UV,
                        hue,
                        0f,
                        Vector2.Zero,
                        scale,
                        SpriteEffects.None,
                        depth + 0.5f
                    );

                    var sin = (float)Math.Sin(Time.Ticks / 1000f);
                    var cos = (float)Math.Cos(Time.Ticks / 1000f);
                    scale = new Vector2(1.1f + sin * 0.1f, 1.1f + cos * 0.5f * 0.1f);
                }

                batcher.Draw(
                    artInfo.Texture,
                    pos,
                    artInfo.UV,
                    hue,
                    0f,
                    Vector2.Zero,
                    scale,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }

        protected static void DrawGump(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            Vector3 hue,
            float depth
        )
        {
            ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(graphic);

            if (gumpInfo.Texture != null)
            {
                batcher.Draw(
                    gumpInfo.Texture,
                    new Vector2(x, y),
                    gumpInfo.UV,
                    hue,
                    0f,
                    Vector2.Zero,
                    1f,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }

        protected static void DrawStaticRotated(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            float angle,
            Vector3 hue,
            float depth
        )
        {
            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);

            if (artInfo.Texture != null)
            {
                ref var index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);
                index.Width = (short)((artInfo.UV.Width >> 1) - 22);
                index.Height = (short)(artInfo.UV.Height - 44);

                batcher.Draw(
                    artInfo.Texture,
                    new Rectangle(
                        x - index.Width,
                        y - index.Height,
                        artInfo.UV.Width,
                        artInfo.UV.Height
                    ),
                    artInfo.UV,
                    hue,
                    angle,
                    Vector2.Zero,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }

        /// <summary>
        /// Depth, past a whole number of rows, given to the part of a character below its feet:
        /// a hundredth over a floor piece on the tile in front at the same height and a hundredth
        /// under furniture there, so feet are not cut by the floor in front yet stay behind a
        /// counter or table.
        /// </summary>
        internal const float FEET_DEPTH = 0.49f;

        /// <summary>
        /// Draws a character sprite (or a corpse) split at its foot line,
        /// <paramref name="rowsAbove"/> rows from the top. Above it the sprite is drawn a row
        /// forward, as before. Below it, in bands of 22 rows (the depth of a tile row on screen),
        /// each band only as far forward as the floors it can overlap: band k reaches the tiles k
        /// rows in front. It used to be pushed three rows forward, which put feet over a table or
        /// counter right in front.
        /// </summary>
        protected static void DrawSplitAtFeet(
            UltimaBatcher2D batcher,
            Texture2D texture,
            Vector2 position,
            Rectangle uv,
            int rowsAbove,
            Vector3 hue,
            bool flip,
            float depth
        )
        {
            SpriteEffects effects = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            int above = Math.Clamp(rowsAbove, 1, uv.Height);

            batcher.Draw(
                texture,
                position,
                new Rectangle(uv.X, uv.Y, uv.Width, above),
                hue,
                0f,
                Vector2.Zero,
                1f,
                effects,
                depth + 1f
            );

            int band = 1;

            for (int y = above; y < uv.Height; y += 22, band++)
            {
                int rows = Math.Min(22, uv.Height - y);

                batcher.Draw(
                    texture,
                    new Vector2(position.X, position.Y + y),
                    new Rectangle(uv.X, uv.Y + y, uv.Width, rows),
                    hue,
                    0f,
                    Vector2.Zero,
                    1f,
                    effects,
                    depth + band + FEET_DEPTH
                );
            }
        }

        /// <summary>A floor at least this many z above a piece counts as the storey above it.</summary>
        internal const int MIN_STOREY_GAP = 10;

        /// <summary>
        /// Nothing at or above this z is drawn this frame (the storeys above you are hidden while you
        /// are inside); 127 when nothing is. Set by the game scene before the world is drawn.
        /// </summary>
        internal static int DrawnBelowZ = 127;

        /// <summary>
        /// How far (pixels) art must rise past the floor above before it is cut. Many stone and
        /// cave walls overshoot a storey by up to 10 px and are left whole; chimneys overshoot by 40.
        /// </summary>
        private const int MIN_OVERSHOOT = 16;

        /// <summary>
        /// Rows to cut off the top of a static's art so it does not poke through the floor of the
        /// storey above. Some pieces are drawn taller than a storey (the sandstone fireplace's
        /// chimney rises about 30 z where a floor is 20): their top would otherwise show through
        /// the upper floor, since the floor tiles behind them are drawn first. When the storey
        /// above stands on the piece's own tile (a floor or wall there, see
        /// <see cref="IsStoreyPiece"/>) and the art rises past it, everything above that level's
        /// centre line is cut; nothing of the
        /// piece below the floor projects that high. Walls end at the floor or a few pixels past it,
        /// so they are left whole. Returns 0 when nothing is cut.
        /// </summary>
        internal static int CeilingCrop(GameObject obj, int artHeight) => CeilingCrop(obj, artHeight, false);

        /// <summary><see cref="CeilingCrop(GameObject, int)"/>; with <paramref name="hiddenStoreys"/>, storeys hidden this frame count too.</summary>
        internal static int CeilingCrop(GameObject obj, int artHeight, bool hiddenStoreys)
        {
            int rise = artHeight - 44; // pixels the art stands above its own tile

            if (obj?.World?.Map == null || rise <= MIN_STOREY_GAP * 4 + MIN_OVERSHOOT)
            {
                return 0;
            }

            int lowest = int.MaxValue;

            for (GameObject o = obj.World.Map.GetTile(obj.X, obj.Y, false); o != null; o = o.TNext)
            {
                int dz = o.Z - obj.Z;

                // A storey hidden while you are inside covers nothing: the chimney shows whole.
                if (o == obj || dz >= lowest || (!hiddenStoreys && o.Z >= DrawnBelowZ) || CropRows(artHeight, dz) == 0)
                {
                    continue;
                }

                bool storey = o switch
                {
                    Static s => IsStoreyPiece(s.ItemData.Flags, 0),
                    Multi m => IsStoreyPiece(m.ItemData.Flags, m.State),
                    _ => false
                };

                if (storey)
                {
                    lowest = dz;
                }
            }

            return lowest == int.MaxValue ? 0 : CropRows(artHeight, lowest);
        }

        /// <summary>
        /// True if a static or house piece shows the storey above stands on its tile: a floor or a
        /// wall, not a roof (chimneys rise through roofs). House pieces normally carry state flags
        /// (pre-built houses mark every piece "don't remove"); only the transient ones, previews
        /// and pieces hidden while customizing, are ignored.
        /// </summary>
        internal static bool IsStoreyPiece(TileFlag flags, CUSTOM_HOUSE_MULTI_OBJECT_FLAGS state)
        {
            const CUSTOM_HOUSE_MULTI_OBJECT_FLAGS TRANSIENT =
                CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_PREVIEW
                | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER
                | CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT;

            if ((state & TRANSIENT) != 0 || (flags & TileFlag.Roof) != 0)
            {
                return false;
            }

            return (flags & (TileFlag.Surface | TileFlag.Wall)) != 0 || (state & CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_FLOOR) != 0;
        }

        /// <summary>
        /// Rows cut off art <paramref name="artHeight"/> pixels tall when a floor lies
        /// <paramref name="floorDz"/> z above it on its own tile: everything above the floor's
        /// centre line, or 0 when the floor is too low to be a storey or the art does not rise
        /// far enough past it.
        /// </summary>
        internal static int CropRows(int artHeight, int floorDz)
        {
            int rise = artHeight - 44;

            if (floorDz < MIN_STOREY_GAP || floorDz * 4 + MIN_OVERSHOOT >= rise)
            {
                return 0;
            }

            return artHeight - 22 - floorDz * 4;
        }

        /// <summary>True if <paramref name="graphic"/> is drawn lying flat, see <see cref="GroundDecal"/>.</summary>
        internal static bool IsFlat(ushort graphic)
        {
            StaticTiles[] data = Client.Game.UO.FileManager.TileData.StaticData;

            return graphic < data.Length && GroundDecal.IsFlat(graphic, in data[graphic]);
        }

        // In bands, the higher the farther they lean; what stands in the water stays.
        private static void DrawReeds(UltimaBatcher2D batcher, Texture2D texture, Rectangle uv, ushort graphic, GameObject of, int x, int y, Vector3 hue, float depth)
        {
            float lean = of.World.Swamp.Sway(of.X, of.Y) * (graphic == Water.SwampLife.REEDS ? 1f : 0.6f);
            int top = Math.Max(1, uv.Height - Water.SwampLife.StillPart(graphic));

            int Shift(int row) => row >= top ? 0 : (int)MathF.Round(lean * (top - row) / top);

            for (int from = 0, to; from < uv.Height; from = to)
            {
                int by = Shift(from);

                for (to = from + 1; to < uv.Height && Shift(to) == by; to++)
                {
                }

                batcher.Draw(texture, new Vector2(x + by, y + from), new Rectangle(uv.X, uv.Y + from, uv.Width, to - from), hue, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, depth);
            }
        }

        protected static void DrawStaticAnimated(
            UltimaBatcher2D batcher,
            ushort graphic,
            int x,
            int y,
            Vector3 hue,
            bool shadow,
            float depth,
            bool isWet = false,
            GameObject cropFor = null,
            int stackShift = 0
        )
        {
            ref UOFileIndex index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);

            // Where the object's tile is drawn: the art of a stacked copy is shifted up-left of it.
            Vector2 tileCenter = new Vector2(x + stackShift + 22, y + stackShift + 22);
            bool flat = cropFor != null && !shadow && !isWet && IsFlat(graphic);

            graphic = (ushort)(graphic + index.AnimOffset);

            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);

            if (artInfo.Texture != null)
            {
                index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);
                index.Width = (short)((artInfo.UV.Width >> 1) - 22);
                index.Height = (short)(artInfo.UV.Height - 44);

                x -= index.Width;
                y -= index.Height;

                Rectangle uv = artInfo.UV;

                if (cropFor != null && Water.SwampLife.Floats(graphic) && cropFor.World.Swamp.MovesAt(cropFor.X, cropFor.Y))
                {
                    if (Water.SwampLife.IsReed(graphic))
                    {
                        DrawReeds(batcher, artInfo.Texture, uv, graphic, cropFor, x, y, hue, depth + 0.5f);

                        return;
                    }

                    Point bob = cropFor.World.Swamp.Bob(cropFor.X, cropFor.Y);
                    x += bob.X;
                    y += bob.Y;
                    tileCenter += new Vector2(bob.X, bob.Y);
                }

                if (cropFor != null)
                {
                    DoorDepth.Edge edge = DoorDepth.EdgeOf(graphic, uv.Height);

                    if (edge >= DoorDepth.Edge.Front)
                    {
                        // The top of a door taller than its storey stays behind the floor above, and what
                        // is over that floor is left out.
                        DoorDepth.Split(cropFor, edge, uv.Height, out int over, out int top, out float under, out float forward);

                        if (top > 0)
                        {
                            batcher.Draw(
                                artInfo.Texture,
                                new Vector2(x, y + over),
                                new Rectangle(uv.X, uv.Y + over, uv.Width, top - over),
                                hue,
                                0f,
                                Vector2.Zero,
                                Vector2.One,
                                SpriteEffects.None,
                                depth + under + 0.5f
                            );

                            uv = new Rectangle(uv.X, uv.Y + top, uv.Width, uv.Height - top);
                            y += top;
                        }

                        depth += forward;
                    }
                }

                int crop = cropFor != null ? CeilingCrop(cropFor, uv.Height) : 0;

                if (crop > 0 && crop < uv.Height)
                {
                    uv = new Rectangle(uv.X, uv.Y + crop, uv.Width, uv.Height - crop);
                    y += crop;
                }

                Vector2 pos = new Vector2(x, y);

                // Flat things spilling over the tiles around theirs lie on those tiles, not over
                // whoever stands there (see GroundDecal).
                if (flat && crop == 0 && GroundDecal.Overhangs(uv.Width, uv.Height))
                {
                    GroundDecal.Draw(batcher, artInfo.Texture, uv, pos, tileCenter, hue, depth + 0.5f);

                    return;
                }

                // Round things are shaded by the lights around them after the world, see ShapeLighting.
                if (cropFor != null && crop == 0 && !isWet && hue.Z >= 1f)
                {
                    ShapeLighting.Instance.AddSprite(graphic, cropFor, pos, tileCenter, depth + 0.5f);
                }

                if (shadow)
                {
                    // Cast away from the sun and the lights around it, see ObjectShadows.
                    ObjectShadows.Draw(batcher, cropFor, artInfo.Texture, pos, uv, false, depth + 0.25f);
                }

                // A plant that gives way to someone.
                if (cropFor != null && crop == 0 && !isWet && hue.Z >= 1f && cropFor.World.Rustle.Draw(batcher, cropFor, artInfo.Texture, uv, pos, hue, depth + 0.5f))
                {
                    return;
                }

                // A tree sways in the wind.
                if (cropFor != null && crop == 0 && !isWet && Plants.TreeSway.Sways(graphic) && ProfileManager.CurrentProfile.TreesSwayOn
                    && Plants.TreeSway.Of(graphic, cropFor, uv.Width, uv.Height, out Sway sway))
                {
                    // And shakes as someone chops it.
                    float tilt = cropFor.World.Chops.Tilt(cropFor, graphic, uv.Height);

                    if (!Plants.TreeParts.Draw(batcher, graphic, uv, pos, hue, depth + 0.5f, in sway, tilt))
                    {
                        batcher.DrawSwaying(artInfo.Texture, pos, uv, hue, depth + 0.5f, in sway, tilt);
                    }

                    return;
                }

                var scale = Vector2.One;
                if (isWet)
                {
                    batcher.Draw(
                        artInfo.Texture,
                        pos,
                        uv,
                        hue,
                        0f,
                        Vector2.Zero,
                        scale,
                        SpriteEffects.None,
                        depth + 0.5f
                    );

                    var sin = (float)Math.Sin(Time.Ticks / 1000f);
                    var cos = (float)Math.Cos(Time.Ticks / 1000f);
                    scale = new Vector2(1.1f + sin * 0.1f, 1.1f + cos * 0.5f * 0.1f);
                }

                batcher.Draw(
                    artInfo.Texture,
                    pos,
                    uv,
                    hue,
                    0f,
                    Vector2.Zero,
                    scale,
                    SpriteEffects.None,
                    depth + 0.5f
                );
            }
        }
    }
}
