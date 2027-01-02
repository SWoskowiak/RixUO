// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>One corner of a stain (WorldLight.fx STAIN).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct StainVertex : IVertexType
    {
        /// <summary>World tile, z, and <see cref="BloodStains.Now"/> when it was made.</summary>
        public Vector4 World;

        /// <summary>Which way it points on the screen, its <see cref="PrintKind"/> (none: a pool) and its size.</summary>
        public Vector4 Shape;

        public Vector2 Corner;

        /// <summary>And how strong it is, in alpha.</summary>
        public Vector4 Colour;

        private static readonly VertexDeclaration Declaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(40, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2)
        );

        VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    /// <summary>Blood on the ground: pools, and the prints of feet that went through them.</summary>
    public sealed class BloodStains : QuadRing<StainVertex>
    {
        private const int MOST = 1024;

        /// <summary>How long a pool stays, and a print (seconds).</summary>
        public const float POOL_LASTS = 120f, PRINT_LASTS = 60f;

        private float _last;

        public BloodStains() : base(MOST)
        {
        }

        /// <summary>In seconds.</summary>
        public float Now { get; private set; }

        public void Update(float dt)
        {
            if (IsEmpty)
            {
                return;
            }

            Now += dt;

            if (Now - _last > POOL_LASTS)
            {
                Clear();
            }
        }

        /// <param name="radius">In tiles, once it has run out.</param>
        /// <param name="delay">Seconds until it starts to.</param>
        public void AddPool(Vector3 at, float radius, Color colour, float delay) => Add(at, Vector2.Zero, PrintKind.None, radius, colour, 1f, delay);

        /// <summary>As <see cref="SnowPrints.Add"/>. <paramref name="strength"/>: how bloody, 0..1.</summary>
        public void AddPrint(Vector3 at, Vector2 way, PrintKind kind, float size, Color colour, float strength) => Add(at, way, kind, size, colour, strength, 0f);

        private void Add(Vector3 at, Vector2 way, PrintKind kind, float size, Color colour, float strength, float delay)
        {
            Span<StainVertex> corners = Next();

            for (int i = 0; i < 4; i++)
            {
                corners[i] = new StainVertex
                {
                    World = new Vector4(at, Now + delay), Shape = new Vector4(way, (float)kind, size), Corner = Around[i], Colour = new Vector4(colour.ToVector3(), strength)
                };
            }

            _last = Now + delay;
        }

        public override void Clear()
        {
            base.Clear();
            (Now, _last) = (0f, 0f);
        }
    }
}
