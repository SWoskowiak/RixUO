// SPDX-License-Identifier: BSD-2-Clause

using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Renderer.Particles
{
    /// <summary>
    /// One instanced sprite: a particle or a dynamic light. 36 bytes.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct ParticleInstance : IVertexType
    {
        /// <summary>Draw-space x, y (UO screen pixels before camera), depth, rotation in radians.</summary>
        public Vector4 PosRot;

        /// <summary>Atlas source rectangle in pixels.</summary>
        public Short4 UV;

        /// <summary>Scale x, scale y, flags (see <see cref="FLAG_DITHER"/>), brightness multiplier.</summary>
        public HalfVector4 SizeFlags;

        /// <summary>Straight (non-premultiplied) RGBA tint.</summary>
        public Color Color;

        public const float FLAG_NONE = 0f;
        public const float FLAG_DITHER = 1f;

        /// <summary>Falls from the sky all over the view: not drawn over the inside of houses (<see cref="ParticleRenderer.DrawAir"/>).</summary>
        public const float FLAG_WEATHER = 2f;

        public const int SIZE_IN_BYTES = 16 + 8 + 8 + 4;

        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(16, VertexElementFormat.Short4, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(24, VertexElementFormat.HalfVector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(32, VertexElementFormat.Color, VertexElementUsage.Color, 0)
        );

        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
    }

    /// <summary>What a light drawn with walls stopping it has besides its <see cref="ParticleInstance"/>.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct LightInstance
    {
        /// <summary>Where it is: x and y in tiles, z, and the storey it keeps to (WorldAnchor.LightW).</summary>
        public Vector4 World;

        /// <summary>
        /// For a flame: how its rim wavers, to one side (x, y) and all round (z), as a share of its reach, and how
        /// wide it is (w), in tiles, for softer shadows. All 0 for other lights.
        /// </summary>
        public Vector4 Flame;

        /// <summary>
        /// For a light drawn with its smaller, brighter pool in it, which saves looking twice for what stands in its way: how many times
        /// smaller that is, and its strength. 0 for one pool alone.
        /// </summary>
        public Vector2 Core;

        /// <summary>
        /// Where its map is (<see cref="LampMapPage"/>), all 0 for none: what to add to a place over the wall grid's centre, times z, for its
        /// cell (x, y), cells a tile (z), and 256 times the number of its square plus the height of its lowest layer plus 128 (w).
        /// </summary>
        public Vector4 Map;

        internal const int SIZE_IN_BYTES = 56;

        internal static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 4),
            new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 5),
            new VertexElement(40, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 6)
        );
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct ParticleCorner : IVertexType
    {
        public Vector2 Corner;

        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0)
        );

        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
    }
}
