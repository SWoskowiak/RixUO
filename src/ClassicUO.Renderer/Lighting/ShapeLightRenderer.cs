// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>
    /// Shades sprites already drawn into the world target by the lights around them, using a
    /// normal map per sprite (see shaders/ShapeLight.fx). Each sprite is one quad at its own
    /// depth: the depth test keeps the shading on the sprite's visible pixels, and the blend
    /// multiplies the world by twice the shader's output. Knows nothing about the game.
    /// </summary>
    public sealed class ShapeLightRenderer : IDisposable
    {
        public const int MAX_LIGHTS = 8;

        // world = world * source * 2: an output of 0.5 leaves the pixel as it was.
        private static readonly BlendState _multiply2X = new BlendState
        {
            ColorSourceBlend = Blend.DestinationColor,
            ColorDestinationBlend = Blend.SourceColor,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
            Name = "ShapeLight.Multiply2X"
        };

        private static readonly short[] _indices = { 0, 1, 2, 1, 3, 2 };

        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectParameter _matrixParam, _lightPosParam, _lightPowerParam, _shadingParam;
        private readonly Vertex[] _vertices = new Vertex[4];
        private readonly Vector4[] _lightPos = new Vector4[MAX_LIGHTS];
        private readonly Vector4[] _lightPower = new Vector4[MAX_LIGHTS];
        private bool _failed;

        public ShapeLightRenderer(GraphicsDevice device)
        {
            _device = device;
            _effect = new Effect(device, Resources.GetShapeLightShader().ToArray());
            _matrixParam = _effect.Parameters["MatrixTransform"];
            _lightPosParam = _effect.Parameters["LightPos"];
            _lightPowerParam = _effect.Parameters["LightPower"];
            _shadingParam = _effect.Parameters["Shading"];
            _effect.CurrentTechnique = _effect.Techniques["ShapeLightTechnique"];
        }

        public bool IsAvailable => !_failed;

        public int DrawCalls { get; private set; }

        /// <summary>The batcher's transform for a camera matrix: draw space to clip space.</summary>
        public Matrix BuildTransform(Matrix camera)
        {
            Viewport vp = _device.Viewport;
            Matrix.CreateOrthographicOffCenter(0f, vp.Width, vp.Height, 0, short.MinValue, short.MaxValue, out Matrix ortho);

            return camera * ortho;
        }

        /// <summary>
        /// Sets up the device for a run of <see cref="Draw"/> calls into the bound world target.
        /// <paramref name="shading"/>: ambient light, shadow and highlight brightness, bands.
        /// </summary>
        public void Begin(in Matrix transform, Vector4 shading)
        {
            DrawCalls = 0;
            _matrixParam.SetValue(transform);
            _shadingParam.SetValue(shading);

            _device.BlendState = _multiply2X;
            _device.DepthStencilState = DepthStencilState.DepthRead;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SamplerStates[0] = SamplerState.PointClamp;
        }

        /// <summary>
        /// Shades one sprite. <paramref name="topLeft"/> is where its art was drawn (draw space),
        /// <paramref name="depth"/> the depth it was drawn at, <paramref name="baseX"/> its base's
        /// column in the art. <paramref name="lights"/>: position relative to the base (x right,
        /// y towards the viewer, z up, in pixels) and radius in pixels; <paramref name="powers"/>
        /// their intensities. At most <see cref="MAX_LIGHTS"/> are used.
        /// </summary>
        public void Draw(
            Texture2D normals,
            Vector2 topLeft,
            float depth,
            float baseX,
            ReadOnlySpan<Vector4> lights,
            ReadOnlySpan<float> powers
        )
        {
            if (_failed || normals == null || normals.IsDisposed)
            {
                return;
            }

            int n = Math.Min(Math.Min(lights.Length, powers.Length), MAX_LIGHTS);

            for (int i = 0; i < MAX_LIGHTS; i++)
            {
                _lightPos[i] = i < n ? lights[i] : new Vector4(0f, 0f, 0f, 1f);
                _lightPower[i] = new Vector4(i < n ? powers[i] : 0f, 0f, 0f, 0f);
            }

            _lightPosParam.SetValue(_lightPos);
            _lightPowerParam.SetValue(_lightPower);

            float w = normals.Width, h = normals.Height;

            _vertices[0] = new Vertex(new Vector3(topLeft.X, topLeft.Y, depth), new Vector2(0f, 0f), new Vector2(-baseX, 0f));
            _vertices[1] = new Vertex(new Vector3(topLeft.X + w, topLeft.Y, depth), new Vector2(1f, 0f), new Vector2(w - baseX, 0f));
            _vertices[2] = new Vertex(new Vector3(topLeft.X, topLeft.Y + h, depth), new Vector2(0f, 1f), new Vector2(-baseX, 0f));
            _vertices[3] = new Vertex(new Vector3(topLeft.X + w, topLeft.Y + h, depth), new Vector2(1f, 1f), new Vector2(w - baseX, 0f));

            _device.Textures[0] = normals;
            _effect.CurrentTechnique.Passes[0].Apply();

            try
            {
                _device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, 4, _indices, 0, 2);
                DrawCalls++;
            }
            catch (NoSuitableGraphicsDeviceException)
            {
                _failed = true;
            }
        }

        public void Dispose()
        {
            _effect?.Dispose();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct Vertex : IVertexType
        {
            public Vector3 Position;
            public Vector2 TexCoord;
            public Vector2 Local;

            public Vertex(Vector3 position, Vector2 texCoord, Vector2 local)
            {
                Position = position;
                TexCoord = texCoord;
                Local = local;
            }

            private static readonly VertexDeclaration Declaration = new VertexDeclaration
            (
                new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
                new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(20, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1)
            );

            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }
    }
}

namespace ClassicUO.Renderer
{
    public partial class Resources
    {
        [FileEmbed.FileEmbed("shaders/ShapeLight.fxc")]
        public static partial ReadOnlySpan<byte> GetShapeLightShader();
    }
}
