// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    /// <summary>How a sprite's pixels lie in the world, so each can be given a world position.</summary>
    public enum WorldAnchorMode : byte
    {
        /// <summary>No world position (interface, text, effects).</summary>
        None = 0,

        /// <summary>Flat on the ground at the anchor's height: land, floors, rugs.</summary>
        Ground = 1,

        /// <summary>
        /// Standing up from the tile's centre, facing the viewer: people, furniture, trees. Every
        /// pixel stands over the feet, so a light or a wall's shadow meets the thing as a whole
        /// rather than cutting it where its art spills over the tiles beside it.
        /// </summary>
        Upright = 2,

        /// <summary>A wall on the tile's south edge, seen from in front.</summary>
        SouthEdge = 3,

        /// <summary>A wall on the tile's east edge, seen from in front.</summary>
        EastEdge = 4,

        /// <summary>A corner piece on both front edges: upright through the south corner.</summary>
        Corner = 5,

        /// <summary>A light: every vertex carries the light's own world position.</summary>
        Light = 6,

        /// <summary>
        /// Lying like <see cref="Ground"/>, sloped by <see cref="WorldAnchor.Slope"/>, but no wall ever
        /// stops light reaching it (roofs: one sprite per tile spanning several in the world, so a
        /// walk from the light to each would cut it into steps).
        /// </summary>
        Unoccluded = 7
    }

    /// <summary>How snow lies on a thing (WorldShading.fxh SnowHoldOf).</summary>
    public enum SnowHold : byte
    {
        /// <summary>As deep as it falls: ground, roofs, bushes.</summary>
        Deep = 0,

        /// <summary>A dusting at most, for it to be told from the snow around it: furniture.</summary>
        Dusting = 1,

        /// <summary>None on the bare earth or sand of a bank's face, as deep as it falls on the grass along it. The same number as <see cref="Dusting"/>, told apart by what it is made of: soil.</summary>
        Face = 1,

        /// <summary>Thick and smooth along its boughs: an evergreen. The same number as <see cref="Dusting"/>, told apart by what it is made of: leaves.</summary>
        Evergreen = 1,

        /// <summary>None: what lies there to be picked up, and the bare wood of trees.</summary>
        None = 2,

        /// <summary>Less than on a bush, with leaves showing through: a tree that is no evergreen.</summary>
        Leaves = 3,

        /// <summary>A little at most: some of a mountain; of metal, a street lamp, on top of it. The same number as <see cref="Leaves"/>, told apart by what it is made of.</summary>
        Little = 3
    }

    /// <summary>
    /// Where the sprite being drawn stands in the world. The batcher turns it into a world
    /// position for each vertex (tile units, tile centres on whole numbers, and z), which the
    /// world shader writes per pixel so lights can test walls between them and each pixel.
    /// </summary>
    public struct WorldAnchor
    {
        /// <summary>Pixels a wall's face is put in front of its edge, as a share of a tile.</summary>
        private const float FRONT = 0.05f;

        public WorldAnchorMode Mode;

        /// <summary>The tile (or for a light, the light's position) and the ground height there.</summary>
        public float X, Y, Z;

        /// <summary>Where the tile's centre at height <see cref="Z"/> is drawn, in the batcher's draw space.</summary>
        public float ScreenX, ScreenY;

        /// <summary>
        /// For a wall: how tall it is, in z; 0 leaves its art on one plane. Its art shows more than its
        /// face: the wall's top from above, its end, and on a corner piece two faces. With a height
        /// each pixel is put on the one it belongs to (see <see cref="Surface"/>). For an upright thing: the
        /// height of its flat top (a chest, drawers), which none of it is over; 0 for none.
        /// </summary>
        public float Height;

        /// <summary>
        /// For a wall with a <see cref="Height"/>: a roof, floor or wall rests on it. Its top shows only
        /// where that is cut away, and is lit with the rooms beside it, not by the sky.
        /// </summary>
        public bool Covered;

        /// <summary>
        /// For a wall with a <see cref="Height"/>: a chimney, going up through the floors over its room. Where
        /// those are cut away what shows of it over them is lit as if at the height of the cut. Without a
        /// height its art stays on one plane, as other walls'.
        /// </summary>
        public bool Chimney;

        /// <summary>
        /// For a wall piece: a column on its own. Its top is a wall's, but its sides are lit as an upright
        /// thing, by lamps behind it too, not as the two outer faces of a house's corner.
        /// </summary>
        public bool Column;

        /// <summary>
        /// For a wall: it stands on the back half of its tile, its front faces through the tile's middle
        /// rather than on its edges: battlements seen from inside.
        /// </summary>
        public bool Back;

        // Added to w for that (IsometricWorld.fx W_BACK).
        private const float W_BACK = 0.25f;

        /// <summary>A piece of stairs, of wood or stone: snow lies on it in patches at most.</summary>
        public bool Stair;

        /// <summary>For a roof, and stairs whose steps go up from the viewer: how much it rises a tile east (X) and a tile south (Y), in z.</summary>
        public Vector2 Slope;

        /// <summary>For stairs, and blocks like them: how high the middle of their slope, or their top, is over z; 0 for all else.</summary>
        public float Rise;

        /// <summary>What it is made of, as the light pass's table of materials numbers it, 0..15 (0 for nothing in particular). Not for lights.</summary>
        public byte Material;

        /// <summary>The <see cref="Material"/> of floors of stone laid smooth (WorldLight.fx PAVING): tiles, slabs.</summary>
        public const byte PAVING = 15;

        /// <summary>The <see cref="Material"/> of statues: cloth's, told from it by <see cref="SnowHold.Little"/>, which no cloth has (WorldShading.fxh IsStatue).</summary>
        public const byte STATUE = 9;

        /// <summary>Added to w once for each step of <see cref="Material"/> (IsometricWorld.fx W_MATERIAL): over all a wall's w holds.</summary>
        public const int W_MATERIAL = 16384;

        /// <summary>How snow lies on it.</summary>
        public SnowHold Snow;

        // Stairs are told by a material and a kind of snow no other thing has together (WorldShading.fxh IsStair): those of
        // lava, which snow never lies on, with these.
        private const byte LAVA = 14;
        private const int WOOD_STAIR = LAVA + 16 * 1, STONE_STAIR = LAVA + 16 * 3;
        private const byte STONE = 1, WOOD = 2;

        /// <summary>Added to w once for each step of <see cref="Snow"/>, over the materials (IsometricWorld.fx W_SNOW).</summary>
        public const int W_SNOW = W_MATERIAL * 16;

        /// <summary>Added to w for a <see cref="Column"/>, over the snow (IsometricWorld.fx W_COLUMN_SNOWS).</summary>
        public const int W_COLUMN = W_SNOW * 4;

        /// <summary>The w of flat ground made of <paramref name="material"/>.</summary>
        public static float GroundW(byte material, SnowHold snow = SnowHold.Deep) =>
            (int)WorldAnchorMode.Ground + W_MATERIAL * material + W_SNOW * (int)(material == 0 && snow == SnowHold.Little ? SnowHold.None : snow);

        /// <summary>How far over its z the middle of a roof piece lies: it goes up from there by a roof's usual 3 z.</summary>
        public const float ROOF_MIDDLE = 1.5f;

        // Lower things stay on one plane.
        private const float MIN_TALL = 3f;

        // How far under a wall's top its face is counted to reach, in z: what light is let over the
        // wall for its top does not spill down on its face.
        private const float FACE_TOP = 2.5f;

        // The top of a chimney that has none to tell from its face: over every wall's.
        private const int NO_TOP = 127;

        // What a wall's w holds beside its mode (IsometricWorld.fx WallSurface).
        private const int W_TOP = 8, W_COVERED = 2048, W_ODD = 4096, W_CHIMNEY = 8192;

        public WorldAnchor(WorldAnchorMode mode, float x, float y, float z, float screenX, float screenY)
        {
            Height = 0f;
            Slope = Vector2.Zero;
            Rise = 0f;
            Covered = false;
            Chimney = false;
            Column = false;
            Stair = false;
            Window = false;
            Material = 0;
            Snow = SnowHold.Deep;
            Mode = mode;
            X = x;
            Y = y;
            Z = z;
            ScreenX = screenX;
            ScreenY = screenY;
            Ceiling = NO_CEILING;
            Floor = NO_FLOOR;
        }

        /// <summary>No floor or roof over a light (see <see cref="Ceiling"/>).</summary>
        public const float NO_CEILING = float.MaxValue;

        /// <summary>No house floor under a light (see <see cref="Floor"/>).</summary>
        public const float NO_FLOOR = float.MinValue;

        /// <summary>
        /// A light's w with a storey band (Occlusion.fxh LIGHT_BAND_BASE): this plus
        /// 256 × (ceiling + 128) plus (floor + 128), ceiling 255 and floor 0 meaning none. Clear of
        /// the anchor modes; whole numbers well inside a float's exact range.
        /// </summary>
        public const float LIGHT_BAND_BASE = 1024f;

        /// <summary>
        /// Added to a light's w for a window's own light (Occlusion.fxh WINDOW_LIGHT): it shines out from
        /// the wall it is in and does not light that wall's face. Over every storey band.
        /// </summary>
        public const float WINDOW_LIGHT = 131072f;

        /// <summary>
        /// For a light: the height of a floor or roof over it that is drawn. It lights only what is
        /// lower (the floor hides the light from what is on it); <see cref="NO_CEILING"/> for none.
        /// With <see cref="HIDDEN"/> added, one that is not drawn: the walls up to it are lit to their very tops.
        /// </summary>
        public float Ceiling;

        /// <summary>Added to a <see cref="Ceiling"/> that is not drawn, and to the light's w (Occlusion.fxh Band).</summary>
        public const float HIDDEN = 0.25f;

        /// <summary>
        /// For a light: the height of the house floor it stands on. It does not light what is a storey
        /// or more below (Occlusion.fxh STOREY_DROP); <see cref="NO_FLOOR"/> for none.
        /// </summary>
        public float Floor;

        /// <summary>For a light: it is a window's own (see <see cref="WINDOW_LIGHT"/>).</summary>
        public bool Window;

        public static WorldAnchor ForLight(float x, float y, float z, float ceiling = NO_CEILING, float floor = NO_FLOOR, bool window = false) =>
            new WorldAnchor(WorldAnchorMode.Light, x, y, z, 0f, 0f) { Ceiling = ceiling, Floor = floor, Window = window };

        /// <summary>A light's w: its anchor mode, or with a ceiling or floor its storey band over <see cref="LIGHT_BAND_BASE"/>, and <see cref="WINDOW_LIGHT"/> for a <paramref name="window"/>'s.</summary>
        public static float LightW(float ceiling, float floor = NO_FLOOR, bool window = false)
        {
            bool hasCeiling = ceiling < sbyte.MaxValue;
            bool hasFloor = floor > sbyte.MinValue;

            if (!hasCeiling && !hasFloor && !window)
            {
                return (float)WorldAnchorMode.Light;
            }

            int c = hasCeiling ? (int)MathF.Round(Math.Max(ceiling, sbyte.MinValue)) + 128 : 255;
            int f = hasFloor ? (int)MathF.Round(Math.Min(floor, sbyte.MaxValue)) + 128 : 0;

            return LIGHT_BAND_BASE + c * 256 + f + (window ? WINDOW_LIGHT : 0f) + (hasCeiling && ceiling > MathF.Floor(ceiling) + HIDDEN * 0.5f ? HIDDEN : 0f);
        }

        /// <summary>
        /// The mode, and for a wall with a height what <see cref="Surface"/> needs: 8 times its top
        /// (z plus 128), 2048 when covered, 4096 when x - y is odd, and 8192 for a chimney. Of an upright
        /// thing with a height only its top. Over it all, <see cref="W_MATERIAL"/> times the material <see cref="W_SNOW"/> times <see cref="Snow"/>, and <see cref="W_COLUMN"/> for a <see cref="Column"/>.
        /// </summary>
        private readonly float ModeW() => ShapeW() + W_MATERIAL * MadeOf() + (Column ? W_COLUMN : 0) + (IsBack && Height >= MIN_TALL ? W_BACK : 0f);

        private readonly bool IsBack => Back && Rise <= 0f && (Mode is WorldAnchorMode.SouthEdge or WorldAnchorMode.EastEdge or WorldAnchorMode.Corner);

        private readonly int MadeOf()
        {
            if (Stair && !Column && Snow != SnowHold.None && Material is WOOD or STONE or PAVING)
            {
                return Material == WOOD ? WOOD_STAIR : STONE_STAIR;
            }

            // That of no known material with snow on its leaves is where a wet character shines (WorldShading.fxh IsWetBody).
            return Material + 16 * (int)(Material == LAVA || Material == 0 && Snow == SnowHold.Leaves ? SnowHold.None : Snow);
        }

        private readonly int ShapeW()
        {
            if (Mode == WorldAnchorMode.Corner && Rise > 0f)
            {
                // No mode of its own: the shader tells it by that (IsometricWorld.fx OnStairs).
                return W_TOP * (1 + (((int)MathF.Round(X - Y) & 1) != 0 ? 2 : 0) + (Slope.Y < 0f ? 4 : 0) + (Slope.X < 0f ? 8 : 0));
            }

            bool upright = Mode == WorldAnchorMode.Upright;

            bool plane = !upright && Height < MIN_TALL;

            if (upright ? Height <= 0f : plane && !Chimney)
            {
                return (int)Mode;
            }

            int top = plane ? NO_TOP + 128 : Math.Clamp((int)MathF.Round(Z + Height) + 128, 1, NO_TOP + 127);

            if (upright)
            {
                return (int)Mode + W_TOP * top;
            }

            return (int)Mode + W_TOP * top + (Chimney ? W_CHIMNEY : 0) + (Covered ? W_COVERED : 0) + (((int)MathF.Round(X - Y) & 1) != 0 ? W_ODD : 0);
        }

        /// <summary>
        /// The place a pixel of a sprite really is, from what <see cref="At"/> gives there, as the world
        /// shader works it out (IsometricWorld.fx WallSurface): of a wall, on its south or east face
        /// or its top. The mode in w is that face's, <see cref="WorldAnchorMode.Ground"/> for the top.
        /// <paramref name="cutZ"/> is the height floors are cut away from. (The shader also puts all of a
        /// box's top at its height, by its relief, which is not known here.)
        /// </summary>
        public static Vector4 Surface(Vector4 at, out bool covered, float cutZ = float.MaxValue)
        {
            int w = (int)MathF.Round(at.W);
            bool behind = at.W - w > W_BACK * 0.5f;
            w %= W_MATERIAL;
            covered = false;

            if (w < W_TOP)
            {
                return new Vector4(at.X, at.Y, at.Z, w);
            }

            int mode = w % W_TOP;

            if (mode == 0)
            {
                return new Vector4(at.X, at.Y, at.Z, (float)WorldAnchorMode.Corner);
            }

            if (mode == (int)WorldAnchorMode.Upright)
            {
                return new Vector4(at.X, at.Y, Math.Min(at.Z, w / W_TOP - 128), mode);
            }

            int odd = (w & W_ODD) != 0 ? 1 : 0;
            covered = (w & W_COVERED) != 0;
            float top = (w % W_COVERED) / W_TOP - 128;

            if (top >= NO_TOP)
            {
                return new Vector4(at.X, at.Y, Math.Min(at.Z, cutZ - FACE_TOP), mode);
            }

            // How far right of the wall's front corner, in tiles across the screen.
            float d = at.X - at.Y;
            float right = d - (2f * MathF.Floor((d - odd) * 0.5f + 0.5f) + odd);

            if (behind)
            {
                // That corner is half a tile back along one side; a piece with two sides has two of them.
                right -= mode == (int)WorldAnchorMode.Corner ? (right > 0f ? 0.5f : -0.5f) : mode == (int)WorldAnchorMode.SouthEdge ? 0.5f : -0.5f;
            }

            float back = mode == (int)WorldAnchorMode.Corner ? MathF.Abs(right) - FRONT
                : mode == (int)WorldAnchorMode.SouthEdge ? 2f * Math.Max(right, 0f)
                : 2f * Math.Max(-right, 0f);
            mode = right > 0f ? (int)WorldAnchorMode.EastEdge : (int)WorldAnchorMode.SouthEdge;

            var p = new Vector3(at.X - back * 0.5f, at.Y - back * 0.5f, at.Z - back * 5.5f);
            float over = p.Z - top;
            float end = (w & W_CHIMNEY) != 0 ? Math.Min(top, cutZ) : top;

            if (over > 0f)
            {
                covered |= end < top - 0.5f;

                return new Vector4(p.X - over / 11f, p.Y - over / 11f, end, (float)WorldAnchorMode.Ground);
            }

            covered = false;

            return new Vector4(p.X, p.Y, Math.Min(p.Z, end - FACE_TOP), mode);
        }

        /// <summary>The world position (x, y, z) of a vertex drawn at (<paramref name="vx"/>, <paramref name="vy"/>), and the mode in w (see <see cref="ModeW"/>); all 0 without an anchor.</summary>
        public readonly Vector4 At(float vx, float vy)
        {
            if (Mode == WorldAnchorMode.None)
            {
                return Vector4.Zero;
            }

            if (Mode == WorldAnchorMode.Light)
            {
                return new Vector4(X, Y, Z, LightW(Ceiling, Floor, Window));
            }

            if (Mode == WorldAnchorMode.Upright)
            {
                // Its foot is its lowest pixel, drawn a little below the tile's centre.
                return new Vector4(X, Y, Z + Math.Max(0f, (ScreenY - vy) / 4f), ModeW());
            }

            // Screen x gives x - y; on the ground screen y gives x + y; upright, screen y gives height.
            float d = X - Y + (vx - ScreenX) / 22f;
            float sum0 = X + Y;
            float s;

            switch (Mode)
            {
                case WorldAnchorMode.Unoccluded:
                case WorldAnchorMode.Corner when Rise > 0f:
                {
                    // On screen a place is drawn 22 pixels down for each step of x + y and 4 up for each
                    // z, which here itself follows x and y: solve both together.
                    float middle = Rise > 0f ? Rise : Slope == Vector2.Zero ? 0f : ROOF_MIDDLE;
                    float across = (Slope.X - Slope.Y) * 0.5f * (d - (X - Y));
                    float along = (Slope.X + Slope.Y) * 0.5f;
                    float t = (vy - ScreenY + (middle + across) * 4f) / (22f - along * 4f);
                    s = sum0 + t;

                    return new Vector4((s + d) * 0.5f, (s - d) * 0.5f, Z + middle + across + along * t, ModeW());
                }

                case WorldAnchorMode.Ground:
                    s = sum0 + (vy - ScreenY) / 22f;

                    return new Vector4((s + d) * 0.5f, (s - d) * 0.5f, Z, ModeW());

                case WorldAnchorMode.SouthEdge:
                {
                    float c = Y + (IsBack ? 0f : 0.5f) + FRONT;
                    s = d + 2f * c;

                    break;
                }

                case WorldAnchorMode.EastEdge:
                {
                    float c = X + (IsBack ? 0f : 0.5f) + FRONT;
                    s = 2f * c - d;

                    break;
                }

                default: // Corner
                    s = sum0 + (IsBack ? 0.5f : 1f) + FRONT;

                    break;
            }

            // Height above the ground point under this pixel.
            float groundY = ScreenY + (s - sum0) * 22f;
            float up = (groundY - vy) / 4f;

            return new Vector4((s + d) * 0.5f, (s - d) * 0.5f, Z + up, ModeW());
        }
    }
}
