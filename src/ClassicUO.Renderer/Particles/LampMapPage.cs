// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Particles
{
    /// <summary>
    /// A picture with a square for each lamp that stays where it is: for every cell around it, and four layers of height (the
    /// colour channels), whether all of its light gets there (1), none (0), or some or not all over the cell (between). See Occlusion.fxh KnownLight.
    /// </summary>
    public sealed class LampMapPage : IDisposable
    {
        /// <summary>A square's side in cells, and how many squares there are (Occlusion.fxh LAMP_CELLS, LAMP_PAGE).</summary>
        public const int CELLS = 64, SQUARES = ACROSS * DOWN;

        private const int ACROSS = 16, DOWN = 8;

        // Times a cell is looked at, for all four layers of height (Particles.fx LAMP_A_LEVEL).
        private const int LOOKS = 15 * 4;

        /// <summary>One lamp's square to draw.</summary>
        /// <param name="Index">Which one, less than <see cref="SQUARES"/>.</param>
        /// <param name="At">Where the lamp is, over the wall grid's centre, and how wide its flame is.</param>
        /// <param name="Cells">The corner of the first cell, over the same, tiles a cell, and the z the lowest layer starts at.</param>
        /// <param name="Sway">How far the flame sways to any side, in tiles.</param>
        public readonly record struct Square(int Index, Vector4 At, Vector4 Cells, float Sway);

        private static readonly VertexDeclaration Corner = new VertexDeclaration(new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0));

        // Each look leaves its part of 1.
        private static readonly BlendState AddUp = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            Name = "LampMapPage.AddUp"
        };

        private readonly GraphicsDevice _device;
        private readonly VertexBuffer _corners;
        private readonly IndexBuffer _indices;
        private readonly RenderTarget2D _page;

        internal LampMapPage(GraphicsDevice device)
        {
            _device = device;
            _page = new RenderTarget2D(device, CELLS * ACROSS, CELLS * DOWN, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);

            var corners = new Vector3[LOOKS * 4];
            var indices = new short[LOOKS * 6];

            for (int i = 0; i < LOOKS; i++)
            {
                for (int c = 0; c < 4; c++)
                {
                    corners[i * 4 + c] = new Vector3(c & 1, c >> 1, i);
                }

                ReadOnlySpan<short> quad = stackalloc short[] { 0, 1, 2, 1, 3, 2 };

                for (int c = 0; c < 6; c++)
                {
                    indices[i * 6 + c] = (short)(i * 4 + quad[c]);
                }
            }

            _corners = new VertexBuffer(device, Corner, corners.Length, BufferUsage.WriteOnly);
            _corners.SetData(corners);
            _indices = new IndexBuffer(device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
            _indices.SetData(indices);
        }

        internal Texture2D Texture => _page;

        /// <summary>Draws a square anew with the pass given. Leaves the page bound as the render target.</summary>
        internal void Draw(int index, EffectPass pass)
        {
            _device.SetRenderTarget(_page);
            _device.Viewport = new Viewport(index % ACROSS * CELLS, index / ACROSS * CELLS, CELLS, CELLS);
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SetVertexBuffer(_corners);
            _device.Indices = _indices;

            // The first look takes the place of what was there.
            _device.BlendState = BlendState.Opaque;
            pass.Apply();
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, LOOKS * 4, 0, 2);
            _device.BlendState = AddUp;
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, LOOKS * 4, 6, (LOOKS - 1) * 2);
        }

        public void Dispose()
        {
            _page.Dispose();
            _corners.Dispose();
            _indices.Dispose();
        }
    }
}
