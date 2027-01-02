// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>What a foot presses into the snow (WorldLight.fx PrintPixelShader).</summary>
    public enum PrintKind : byte
    {
        None = 0,
        Foot = 1,
        Hoof = 2,
        Cloven = 3,
        Paw = 4,
        Claw = 5
    }

    /// <summary>One corner of a print (WorldLight.fx PRINT).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct PrintVertex : IVertexType
    {
        /// <summary>World tile, z, and <see cref="SnowPrints.Filled"/> when it was made.</summary>
        public Vector4 World;

        /// <summary>Which way it points on the screen, its kind and its size.</summary>
        public Vector4 Shape;

        public Vector2 Corner;

        private static readonly VertexDeclaration Declaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1)
        );

        VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    /// <summary>The last prints feet left in the snow. The graphics card works out how far each has filled up.</summary>
    public sealed class SnowPrints : QuadRing<PrintVertex>
    {
        /// <summary>Of more than this the oldest go.</summary>
        public const int MOST = 2048;

        private float _last = float.NegativeInfinity;

        public SnowPrints() : base(MOST)
        {
        }

        /// <summary>Goes up by 1 in the time it takes a print to fill up.</summary>
        public float Filled { get; private set; }

        /// <summary>Lets them fill up by so much of a whole print.</summary>
        public void Fill(float by)
        {
            if (IsEmpty)
            {
                return;
            }

            Filled += by;

            if (Filled - _last >= 1f)
            {
                Clear();
            }
        }

        /// <summary>Adds one. <paramref name="way"/>: where it points on the screen, 1 long.</summary>
        public void Add(Vector3 at, Vector2 way, PrintKind kind, float size)
        {
            Span<PrintVertex> corners = Next();

            for (int i = 0; i < 4; i++)
            {
                corners[i] = new PrintVertex { World = new Vector4(at, Filled), Shape = new Vector4(way, (float)kind, size), Corner = Around[i] };
            }

            _last = Filled;
        }

        public override void Clear()
        {
            base.Clear();
            (Filled, _last) = (0f, float.NegativeInfinity);
        }
    }
}
