// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>One corner of something that casts a sun shadow (shaders/WorldLight.fx CASTER).</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct CasterVertex : IVertexType
    {
        /// <summary>World tile x and y, and height in tiles (z times <see cref="SunView.Z_TILES"/>).</summary>
        public Vector3 World;

        public Vector2 Uv;

        /// <summary>
        /// X: tiles sideways, turned to face the sun. Y, Z: place on a window, 0..1 across and up. W:
        /// how it casts, one of <see cref="ART"/>, <see cref="SOLID"/> and <see cref="WINDOW"/>.
        /// </summary>
        public Vector4 Shape;

        /// <summary>By the outline of its art, all of its quad, or all but the panes of a window.</summary>
        public const float ART = 0f, SOLID = 1f, WINDOW = 2f;

        private static readonly VertexDeclaration Declaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(20, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1)
        );

        VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    /// <summary>The world as the sun sees it: what its shadow map covers.</summary>
    public struct SunView
    {
        /// <summary>One z in tiles: 4 pixels of a tile step's 31.1.</summary>
        public const float Z_TILES = 4f / 31.112698f;

        /// <summary>To the sun, across and up its view, unit length; x and y world tiles, z in tiles.</summary>
        public Vector3 Toward, Right, Up;

        /// <summary>The middle of the view, relative to <see cref="Origin"/>.</summary>
        public Vector3 Centre;

        /// <summary>The world tile everything here is relative to.</summary>
        public Vector2 Origin;

        /// <summary>Half the view's side, and half the depth it holds, in tiles.</summary>
        public float Extent, Range;

        /// <summary>
        /// The view from direction <paramref name="toward"/> of <paramref name="extent"/> tiles around
        /// <paramref name="centre"/> (absolute), moved in whole steps of its map's texels so shadow
        /// edges stay put while the view follows the player.
        /// </summary>
        public static SunView Around(Vector3 toward, Vector2 origin, Vector3 centre, float extent, float range, int mapSize)
        {
            toward.Normalize();
            var right = Vector3.Normalize(new Vector3(-toward.Y, toward.X, 0f));
            Vector3 up = Vector3.Cross(toward, right);

            if (up.Z < 0f)
            {
                up = -up;
            }

            float texel = 2f * extent / mapSize;
            float a = Vector3.Dot(centre, right), b = Vector3.Dot(centre, up);
            centre += right * (MathF.Round(a / texel) * texel - a) + up * (MathF.Round(b / texel) * texel - b);

            return new SunView
            {
                Toward = toward,
                Right = right,
                Up = up,
                Centre = centre - new Vector3(origin, 0f),
                Origin = origin,
                Extent = extent,
                Range = range
            };
        }
    }

    /// <summary>What <see cref="WorldLightRenderer.DrawSky"/> draws.</summary>
    public struct SkyLight
    {
        public Texture2D WorldInfo, WorldNormals;

        /// <summary>The hour's light, 1 at full day.</summary>
        public Vector3 Ambient;

        /// <summary>The sun: its colour, its share of the light, the way to it on screen (WorldShading.fxh), and how surfaces take it.</summary>
        public Vector3 SunColour, SunDirection, SunShape;
        public float SunShare, SunSoftness;

        /// <summary>The sun's shadow map and what it covers; null for no shadows.</summary>
        public Texture2D SunMap;
        public SunView View;

        /// <summary>Light spread through the tiles (Game.Lighting.LightVolume): values and links; null for none.</summary>
        public Texture2D Volume, Links;
        public Vector2 VolumeOffset;
        public float VolumeSize, VolumeLevels, VolumeBase, LevelHeight, IndoorSky, Bounce, BounceIndoor;
    }

    /// <summary>
    /// Draws the light that comes from no lamp (sky, sun, light spread around rooms), the sun's
    /// shadow map, and the world joined with its light (shaders/WorldLight.fx).
    /// </summary>
    public sealed class WorldLightRenderer : IDisposable
    {
        public const int SUN_MAP_SIZE = 2048;

        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectTechnique _sky, _composite, _caster;
        private readonly QuadVertex[] _quad =
        {
            new QuadVertex(-1f, 1f, 0f, 0f), new QuadVertex(1f, 1f, 1f, 0f), new QuadVertex(-1f, -1f, 0f, 1f), new QuadVertex(1f, -1f, 1f, 1f)
        };
        private RenderTarget2D _sunMap;
        private DynamicVertexBuffer _casters;
        private IndexBuffer _casterIndices;
        private int _casterQuads;
        private bool _failed, _sunFailed;

        // Quads one draw call can reach with 16-bit indices.
        private const int MAX_QUADS = 16384;

        public WorldLightRenderer(GraphicsDevice device)
        {
            _device = device;
            _effect = new Effect(device, Resources.GetWorldLightShader().ToArray());
            _sky = _effect.Techniques["SkyTechnique"];
            _composite = _effect.Techniques["CompositeTechnique"];
            _caster = _effect.Techniques["CasterTechnique"];
        }

        public bool IsAvailable => !_failed;

        /// <summary>The sun's shadow map as last drawn, null when there is none.</summary>
        public Texture2D SunMap => _sunFailed ? null : _sunMap;

        private void Set(string name, float value) => _effect.Parameters[name]?.SetValue(value);
        private void Set(string name, Vector2 value) => _effect.Parameters[name]?.SetValue(value);
        private void Set(string name, Vector3 value) => _effect.Parameters[name]?.SetValue(value);

        private bool DrawQuad(EffectTechnique technique)
        {
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _effect.CurrentTechnique = technique;
            technique.Passes[0].Apply();

            try
            {
                _device.DrawUserPrimitives(PrimitiveType.TriangleStrip, _quad, 0, 2);
            }
            catch (NoSuitableGraphicsDeviceException)
            {
                _failed = true;
            }

            return !_failed;
        }

        private void Bind(int slot, Texture2D texture)
        {
            _device.Textures[slot] = texture;
            _device.SamplerStates[slot] = SamplerState.PointClamp;
        }

        private void SetView(in SunView v)
        {
            Set("SunRight", v.Right);
            Set("SunUp", v.Up);
            Set("SunToward", v.Toward);
            Set("SunCentre", v.Centre);
            Set("SunExtent", v.Extent);
            Set("SunRange", v.Range);
        }

        /// <summary>Fills the bound light map with the light of the sky, the sun and rooms.</summary>
        public bool DrawSky(in SkyLight s)
        {
            if (_failed)
            {
                return false;
            }

            Set("Ambient", s.Ambient);
            Set("SunColour", s.SunColour);
            Set("SunDirection", s.SunDirection);
            Set("SunShape", s.SunShape);
            Set("SunShare", s.SunShare);
            Set("UseSunMap", s.SunMap != null ? 1f : 0f);
            Set("SunTexel", 1f / SUN_MAP_SIZE);
            Set("SunSoftness", s.SunSoftness);
            SetView(s.View);

            bool volume = s.Volume != null && s.Links != null;
            Set("UseVolume", volume ? 1f : 0f);
            Set("VolumeOffset", s.VolumeOffset);
            Set("VolumeSize", Math.Max(1f, s.VolumeSize));
            Set("VolumeLevels", Math.Max(1f, s.VolumeLevels));
            Set("VolumeBase", s.VolumeBase);
            Set("LevelHeight", Math.Max(1f, s.LevelHeight));
            Set("IndoorSky", s.IndoorSky);
            Set("Bounce", s.Bounce);
            Set("BounceIndoor", s.BounceIndoor);

            Bind(3, s.WorldInfo);
            Bind(4, volume ? s.Volume : null);
            Bind(5, volume ? s.Links : null);
            Bind(6, s.SunMap);
            Bind(7, s.WorldNormals);
            bool drawn = DrawQuad(_sky);

            for (int i = 3; i <= 7; i++)
            {
                _device.Textures[i] = null;
            }

            return drawn;
        }

        /// <summary>Draws the world times its light into the bound target (see RenderTargets.ComposeLit).</summary>
        internal bool Compose(Texture2D world, Texture2D light, bool highRange, bool addWorld)
        {
            if (_failed)
            {
                return false;
            }

            Set("HighRange", highRange ? 1f : 0f);
            Set("AddWorld", addWorld ? 1f : 0f);
            Bind(0, world);
            Bind(3, light);
            bool drawn = DrawQuad(_composite);
            _device.Textures[0] = null;
            _device.Textures[3] = null;

            return drawn;
        }

        /// <summary>Takes the casters the sun's shadow map is drawn with from now on: four corners each, in the order of a Z.</summary>
        public unsafe void SetCasters(ReadOnlySpan<CasterVertex> corners)
        {
            _casterQuads = corners.Length / 4;

            if (_casterQuads == 0)
            {
                return;
            }

            if (_casters == null || _casters.VertexCount < corners.Length)
            {
                _casters?.Dispose();
                _casters = new DynamicVertexBuffer(_device, typeof(CasterVertex), Math.Max(corners.Length * 3 / 2, 4096), BufferUsage.WriteOnly);
            }

            if (_casterIndices == null)
            {
                var indices = new ushort[MAX_QUADS * 6];

                for (int i = 0, j = 0; i < indices.Length; i += 6, j += 4)
                {
                    indices[i] = (ushort)j;
                    indices[i + 1] = indices[i + 3] = (ushort)(j + 1);
                    indices[i + 2] = indices[i + 5] = (ushort)(j + 2);
                    indices[i + 4] = (ushort)(j + 3);
                }

                _casterIndices = new IndexBuffer(_device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
                _casterIndices.SetData(indices);
            }

            fixed (CasterVertex* p = corners)
            {
                _casters.SetDataPointerEXT(0, (IntPtr)p, corners.Length * sizeof(CasterVertex), SetDataOptions.Discard);
            }
        }

        /// <summary>
        /// Draws the shadow map: the casters given to <see cref="SetCasters"/> as the sun sees them,
        /// <paramref name="runs"/> giving each texture and how many quads in a row use it. Leaves no
        /// render target bound.
        /// </summary>
        public void DrawSunMap(in SunView view, List<(Texture2D Texture, int Quads)> runs)
        {
            if (_failed || _sunFailed)
            {
                return;
            }

            try
            {
                _sunMap ??= new RenderTarget2D(_device, SUN_MAP_SIZE, SUN_MAP_SIZE, false, SurfaceFormat.Single, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            }
            catch (Exception)
            {
                // No such target on this device: no shadows from the sun.
                _sunFailed = true;

                return;
            }

            _device.SetRenderTarget(_sunMap);
            _device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Vector4.Zero, 1f, 0);

            if (_casterQuads != 0)
            {
                SetView(view);
                Set("CasterOrigin", view.Origin);
                _device.BlendState = BlendState.Opaque;
                _device.DepthStencilState = DepthStencilState.Default;
                _device.RasterizerState = RasterizerState.CullNone;
                _device.SetVertexBuffer(_casters);
                _device.Indices = _casterIndices;
                _effect.CurrentTechnique = _caster;
                int first = 0;

                foreach ((Texture2D texture, int quads) in runs)
                {
                    Bind(0, texture);
                    _caster.Passes[0].Apply();

                    for (int done = 0; done < quads; done += MAX_QUADS)
                    {
                        int n = Math.Min(MAX_QUADS, quads - done);
                        _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, (first + done) * 4, 0, n * 4, 0, n * 2);
                    }

                    first += quads;
                }

                _device.Textures[0] = null;
            }

            _device.SetRenderTarget(null);
        }

        public void Dispose()
        {
            _effect?.Dispose();
            _sunMap?.Dispose();
            _casters?.Dispose();
            _casterIndices?.Dispose();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct QuadVertex : IVertexType
        {
            public Vector4 Position;
            public Vector2 Uv;

            public QuadVertex(float x, float y, float u, float v)
            {
                Position = new Vector4(x, y, 0f, 1f);
                Uv = new Vector2(u, v);
            }

            private static readonly VertexDeclaration Declaration = new VertexDeclaration
            (
                new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
                new VertexElement(16, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0)
            );

            VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }
    }
}

namespace ClassicUO.Renderer
{
    public partial class Resources
    {
        [FileEmbed.FileEmbed("shaders/WorldLight.fxc")]
        public static partial ReadOnlySpan<byte> GetWorldLightShader();
    }
}
