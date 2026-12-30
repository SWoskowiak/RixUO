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

        /// <summary>The world tile the positions in <see cref="WorldInfo"/> are relative to.</summary>
        public Vector2 GridCentre;

        /// <summary>
        /// Where the view's corner is on the endless map of art pixels, on which a tile's centre is at
        /// ((x - y) * 22, (x + y) * 22 - z * 4): what is drawn on single pixels then stays on them.
        /// </summary>
        public Vector2 PixelOrigin;

        /// <summary>Pixels of the targets for one of the art: over 1 zoomed in.</summary>
        public float Scale;

        /// <summary>How wet each world pixel is (<see cref="WorldLightRenderer.DrawWet"/>): wet surfaces gleam. Null when nothing is.</summary>
        public Texture2D Wet;

        /// <summary>
        /// Where the weather is what (Game.Biomes.WeatherBlend): a map of the share each of up to <see cref="WorldLightRenderer.AREAS"/> areas
        /// has in it, a channel each, and what to add to a position to get to it, in tiles. Null when only <see cref="Area"/> is in view.
        /// </summary>
        public Texture2D Shares;
        public Vector2 ShareOffset;
        public int Area;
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
        private readonly EffectTechnique _sky, _composite, _caster, _wet, _snow;
        private Texture2D _wetTable;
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
            _wet = _effect.Techniques["WetTechnique"];
            _snow = _effect.Techniques["SnowTechnique"];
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

        private bool SetVolume(in SkyLight s)
        {
            bool volume = s.Volume != null && s.Links != null;
            Set("UseVolume", volume ? 1f : 0f);
            Set("VolumeOffset", s.VolumeOffset);
            Set("VolumeSize", Math.Max(1f, s.VolumeSize));
            Set("VolumeLevels", Math.Max(1f, s.VolumeLevels));
            Set("VolumeBase", s.VolumeBase);
            Set("LevelHeight", Math.Max(1f, s.LevelHeight));
            Bind(3, s.WorldInfo);
            Bind(4, volume ? s.Volume : null);
            Bind(5, volume ? s.Links : null);
            Bind(7, s.WorldNormals);

            return volume;
        }

        // The map of weather's sampler (WorldLight.fx ShareSampler).
        private const int SHARES = 11;

        private void SetShares(in SkyLight s)
        {
            Set("GridCentre", s.GridCentre);
            Set("Mixed", s.Shares != null ? 1f : 0f);
            Set("ShareOffset", s.ShareOffset);
            _effect.Parameters["OneArea"]?.SetValue(new Vector4(s.Area == 0 ? 1f : 0f, s.Area == 1 ? 1f : 0f, s.Area == 2 ? 1f : 0f, s.Area == 3 ? 1f : 0f));
            Bind(SHARES, s.Shares);
            _device.SamplerStates[SHARES] = SamplerState.LinearClamp;
        }

        private void Unbind(int first, int last)
        {
            for (int i = first; i <= last; i++)
            {
                _device.Textures[i] = null;
            }
        }

        // Into the map of drops, which repeats (WorldLight.fx DROP_MAP).
        private static float Within(float at) => at - MathF.Floor(at / DROP_MAP) * DROP_MAP;
        private const float DROP_MAP = 512f;

        /// <summary>Materials the table given to <see cref="DrawWet"/> has room for (WorldShading.fxh MATERIALS).</summary>
        public const int MATERIALS = 16;

        /// <summary>Areas of weather told apart: rows of that table, and depths of snow.</summary>
        public const int AREAS = 4;

        /// <summary>
        /// Works out into the bound target how the rain has left each pixel of the world: red how much
        /// darker, green how much it gleams, blue how sharply. <paramref name="table"/> says so for each
        /// material (<see cref="WorldAnchor.Material"/>), a row for each area of the weather, out in the rain; under a roof, which only the spread
        /// light of <paramref name="s"/> tells, all is dry. False when it can't be told or drawn.
        /// </summary>
        public bool DrawWet(in SkyLight s, Color[] table)
        {
            if (_failed || s.Volume == null || s.Links == null)
            {
                return false;
            }

            _wetTable ??= new Texture2D(_device, MATERIALS, AREAS, false, SurfaceFormat.Color);
            _wetTable.SetData(table, 0, MATERIALS * AREAS);
            SetVolume(s);
            SetShares(s);
            Set("PixelOrigin", new Vector2(Within(s.PixelOrigin.X), Within(s.PixelOrigin.Y)));
            Set("WetTexel", new Vector2(s.Scale / s.WorldInfo.Width, s.Scale / s.WorldInfo.Height));
            Bind(8, _wetTable);
            bool drawn = DrawQuad(_wet);
            Unbind(3, 8);
            Unbind(SHARES, SHARES);

            return drawn;
        }

        /// <summary>Warm places <see cref="DrawSnow"/> has room for (WorldLight.fx WARM).</summary>
        public const int WARM_PLACES = 12;

        /// <summary>
        /// Works out into the bound target how deep the snow lies on each pixel of <paramref name="world"/>, the
        /// world's colours: it takes to their light and dark. <paramref name="depth"/>: how much of it there is in each area
        /// of the weather, 0..1.
        /// <paramref name="warm"/>: where it melts, as many as <see cref="WARM_PLACES"/>: x and y from
        /// <see cref="SkyLight.GridCentre"/>, z, and how many tiles around. Under a roof there is none, which the
        /// spread light of <paramref name="s"/> tells. False when it can't be told or drawn.
        /// </summary>
        public bool DrawSnow(in SkyLight s, Texture2D world, Vector4 depth, Vector4[] warm)
        {
            if (_failed || s.Volume == null || s.Links == null)
            {
                return false;
            }

            SetVolume(s);
            SetShares(s);
            Set("ArtOrigin", s.PixelOrigin);
            Set("WetTexel", new Vector2(s.Scale / s.WorldInfo.Width, s.Scale / s.WorldInfo.Height));
            _effect.Parameters["SnowDepths"]?.SetValue(depth);
            Set("WarmPlaces", Array.Exists(warm, w => w.W > 0f) ? 1f : 0f);
            _effect.Parameters["Warm"]?.SetValue(warm);
            Bind(0, world);
            bool drawn = DrawQuad(_snow);
            _device.Textures[0] = null;
            Unbind(3, 7);
            Unbind(SHARES, SHARES);

            return drawn;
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

            SetVolume(s);
            Set("IndoorSky", s.IndoorSky);
            Set("Bounce", s.Bounce);
            Set("BounceIndoor", s.BounceIndoor);

            Set("UseWet", s.Wet != null ? 1f : 0f);
            Bind(6, s.SunMap);
            Bind(8, s.Wet);
            bool drawn = DrawQuad(_sky);
            Unbind(3, 8);

            return drawn;
        }

        /// <summary>Draws the world times its light into the bound target (see RenderTargets.ComposeLit).</summary>
        internal bool Compose(Texture2D world, Texture2D light, bool highRange, bool addWorld, Texture2D wet, bool gleam, Texture2D snow, Texture2D info, Texture2D normals)
        {
            if (_failed)
            {
                return false;
            }

            Set("HighRange", highRange ? 1f : 0f);
            Set("AddWorld", addWorld ? 1f : 0f);
            Set("UseWet", wet != null ? 1f : 0f);
            Set("UseGleam", gleam ? 1f : 0f);
            Set("UseSnow", snow != null ? 1f : 0f);

            Bind(0, world);
            Bind(3, light);
            Bind(7, wet != null ? normals : null);
            Bind(8, wet);
            Bind(9, wet != null ? info : null);
            Bind(10, snow);
            bool drawn = DrawQuad(_composite);
            _device.Textures[0] = null;
            _device.Textures[3] = null;
            Unbind(7, 10);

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
            _wetTable?.Dispose();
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
