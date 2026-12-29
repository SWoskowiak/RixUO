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
