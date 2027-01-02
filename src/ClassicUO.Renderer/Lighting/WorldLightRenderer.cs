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

        /// <summary>How far round the crystals of snow have turned that glitter by lamps, 0..1.</summary>
        public float Twinkle;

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

        /// <summary>
        /// Roads the snow is walked thin on (Game.Materials.RoadMap): how far in from the edge of one each tile is, whether of
        /// cobbles or planks, and its height; and what to add to a position to get to it, in tiles. Null for none.
        /// </summary>
        public Texture2D Roads;

        /// <summary>How the land around truly lies (Game.Materials.LandMap), for where snow ends at banks. It begins where <see cref="Roads"/> does.</summary>
        public Texture2D Lands;

        /// <summary>How high up its mountain rock is (Game.Materials.RockMap), or null for no mountain around. It begins where <see cref="Roads"/> does.</summary>
        public Texture2D Rocks;

        /// <summary>Where planks meet the ground beside them (Game.Materials.JointMap), or null for nowhere around. It begins where <see cref="Roads"/> does.</summary>
        public Texture2D Joints;

        /// <summary>How far up the slope where a mountain begins the snow beside it reaches, 0..1.</summary>
        public float RockClimb;
        public Vector2 RoadOffset;

        /// <summary>The steps before doors that are kept clear of snow (Game.Materials.DoorMap), and what to add to a position to get to it, in tiles. Null for none.</summary>
        public Texture2D Doors;

        /// <summary>Whether there may be a swamp around, into whose edge snow thins out: looking for that takes time.</summary>
        public bool MaySwamp;
        public Vector2 DoorOffset;
    }

    /// <summary>What moves the water in the world (shaders/Water.fxh, Swamp.fxh), all positions relative to <see cref="GridCentre"/>.</summary>
    public struct WaterLight
    {
        /// <summary>
        /// Where the shores are (Game.Water.ShoreMap) and what kind of water is where and which way it flows, all <see cref="ShoreTiles"/> tiles wide, and
        /// what to add to a position to get to them; and a patch of waves as it is now (Game.Water.WaveField) and one of the bands on rivers (Game.Water.RiverBands).
        /// </summary>
        public Texture2D Shore, Kinds, Flows, Waves, Bands;
        public float ShoreTiles;
        public Vector2 ShoreOffset, GridCentre;

        /// <summary>As those of <see cref="SkyLight"/>.</summary>
        public Vector2 PixelOrigin;
        public float Scale;

        /// <summary>In seconds, from 0 to Game.Water.WaterView.LOOP.</summary>
        public float Time;

        /// <summary>0..1: how far a storm drives the sea, and how thick mist lies over swamps.</summary>
        public float Storm, Mist;

        /// <summary>
        /// For swamps: rings on the water (x, y, seconds since, how strong), <see cref="WorldLightRenderer.RINGS"/> of them; the ways people
        /// waded (x, y, seconds since, 1: on to the next), <see cref="WorldLightRenderer.PATHS"/>; and where they are (x, y, z, 1), <see cref="WorldLightRenderer.WADERS"/>.
        /// </summary>
        public bool HasSwamp, HasPaths;

        /// <summary>Whether there are fountains in view (Fountain.fxh). They need no shores: without any, <see cref="Shore"/> is null.</summary>
        public bool HasFountains;
        public Vector4[] Rings, Paths, Waders;
    }

    /// <summary>
    /// Draws the light that comes from no lamp (sky, sun, light spread around rooms), the sun's
    /// shadow map, and the world joined with its light (shaders/WorldLight.fx).
    /// </summary>
    /// <summary>What <see cref="WorldLightRenderer.DrawMirror"/> needs: the weather and the view as the world's wet was drawn with.</summary>
    public struct MirrorLight
    {
        public SkyLight Sky;

        /// <summary>How much water stands on stone in each area of the weather, 0..1.</summary>
        public Vector4 Pools;

        /// <summary>In seconds.</summary>
        public float Time;

        /// <summary>A bit for each material that is soft ground, and mirrors less (WorldAnchor's numbers for them).</summary>
        public uint Soft;
    }

    public sealed class WorldLightRenderer : IDisposable
    {
        public const int SUN_MAP_SIZE = 2048;

        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectTechnique _sky, _caster, _wet, _snow, _snowRocks, _prints, _caps, _stains, _stainsInSnow, _mirror, _mirrored;

        // By whether anything is wet (1) and there is water (2).
        private readonly EffectTechnique[] _composites;
        private Texture2D _wetTable, _swampTable, _noise;
        private readonly Vector4[] _swampLists = new Vector4[LIST * 3];
        private readonly Vector4[] _softGround = new Vector4[MATERIALS / 4];
        private readonly QuadVertex[] _quad =
        {
            new QuadVertex(-1f, 1f, 0f, 0f), new QuadVertex(1f, 1f, 1f, 0f), new QuadVertex(-1f, -1f, 0f, 1f), new QuadVertex(1f, -1f, 1f, 1f)
        };
        private RenderTarget2D _sunMap;
        private DynamicVertexBuffer _casters;
        private DynamicVertexBuffer _printCorners, _capCorners, _stainCorners;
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
            _composites = new[] { _effect.Techniques["CompositeTechnique"], _effect.Techniques["CompositeWetTechnique"], _effect.Techniques["CompositeWaterTechnique"], _effect.Techniques["CompositeWetWaterTechnique"] };
            _caster = _effect.Techniques["CasterTechnique"];
            _wet = _effect.Techniques["WetTechnique"];
            _mirror = _effect.Techniques["MirrorTechnique"];
            _mirrored = _effect.Techniques["MirroredTechnique"];
            _snow = _effect.Techniques["SnowTechnique"];
            _snowRocks = _effect.Techniques["SnowRocksTechnique"];
            _prints = _effect.Techniques["PrintTechnique"];
            _caps = _effect.Techniques["CapTechnique"];
            _stains = _effect.Techniques["StainTechnique"];
            _stainsInSnow = _effect.Techniques["StainInSnowTechnique"];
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

        // centre: the world tile positions are relative to.
        private void SetView(in SunView v, Vector2 centre)
        {
            Set("SunRight", v.Right);
            Set("SunUp", v.Up);
            Set("SunToward", v.Toward);
            Set("SunCentre", v.Centre + new Vector3(v.Origin - centre, 0f));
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

        // The map of roads' sampler (WorldLight.fx RoadSampler).
        private const int ROADS = 12;

        // The map of the land's (LandSampler).
        private const int LANDS = 13;

        // The map of mountains (RockSampler).
        private const int ROCKS = 14;

        // The map of where planks meet the ground (JointSampler).
        private const int JOINTS = 9;

        // And of the doors kept clear of snow.
        private const int DOORS = 15;

        private void SetShares(in SkyLight s)
        {
            Set("GridCentre", s.GridCentre);
            Set("Mixed", s.Shares != null ? 1f : 0f);
            Set("ShareOffset", s.ShareOffset);
            _effect.Parameters["OneArea"]?.SetValue(new Vector4(s.Area == 0 ? 1f : 0f, s.Area == 1 ? 1f : 0f, s.Area == 2 ? 1f : 0f, s.Area == 3 ? 1f : 0f));
            Bind(SHARES, s.Shares);
            _device.SamplerStates[SHARES] = SamplerState.LinearClamp;
        }

        // The sampler of the table of noise, which nothing but the sky's light has another use for, and its size (WorldLight.fx Noise).
        private const int NOISE = 6, NOISE_SIZE = 512;

        private void BindNoise()
        {
            if (_noise == null)
            {
                _noise = new Texture2D(_device, NOISE_SIZE, NOISE_SIZE, false, SurfaceFormat.Color);
                _noise.SetData(NoiseTable());
            }

            Bind(NOISE, _noise);
        }

        /// <summary>For each place the shader's Hash of it, of the one to its right, the one below, and the one below that to the right.</summary>
        internal static Color[] NoiseTable()
        {
            var hashes = new byte[NOISE_SIZE * NOISE_SIZE];

            for (int y = 0; y < NOISE_SIZE; y++)
            {
                for (int x = 0; x < NOISE_SIZE; x++)
                {
                    float px = Fraction(x * 0.1031f), py = Fraction(y * 0.1031f), pz = px;
                    float more = px * (py + 33.33f) + py * (pz + 33.33f) + pz * (px + 33.33f);
                    hashes[y * NOISE_SIZE + x] = (byte)(Fraction((px + py + 2f * more) * (pz + more)) * 255f + 0.5f);
                }
            }

            var table = new Color[NOISE_SIZE * NOISE_SIZE];

            for (int i = 0; i < table.Length; i++)
            {
                int row = i / NOISE_SIZE * NOISE_SIZE, right = row + (i + 1) % NOISE_SIZE;
                table[i] = new Color(hashes[i], hashes[right], hashes[(i + NOISE_SIZE) % table.Length], hashes[(right + NOISE_SIZE) % table.Length]);
            }

            return table;
        }

        private static float Fraction(float of) => of - MathF.Floor(of);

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

            // What shines in a way of its own, in alpha: all of it what grows, none stone, half all else (WorldLight.fx KindOf, GroundMade).
            for (int i = 0; i < MATERIALS * AREAS; i++)
            {
                table[i].A = (i % MATERIALS) switch { 1 or 15 => 0, 5 or 11 => 255, _ => 128 };
            }

            _wetTable.SetData(table, 0, MATERIALS * AREAS);
            SetVolume(s);
            SetShares(s);
            Set("PixelOrigin", new Vector2(Within(s.PixelOrigin.X), Within(s.PixelOrigin.Y)));
            Set("WetTexel", new Vector2(s.Scale / s.WorldInfo.Width, s.Scale / s.WorldInfo.Height));
            Bind(8, _wetTable);
            BindNoise();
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
        /// spread light of <paramref name="s"/> tells. <paramref name="prints"/>: of feet in it.
        /// <paramref name="caps"/>: the street lamps it lies on. <paramref name="stains"/>: blood that has soaked through it. False when it can't be told or drawn.
        /// </summary>
        public bool DrawSnow(in SkyLight s, Texture2D world, Vector4 depth, Vector4[] warm, SnowPrints prints = null, SnowCaps caps = null, BloodStains stains = null)
        {
            if (_failed || s.Volume == null || s.Links == null)
            {
                return false;
            }

            SetVolume(s);
            SetShares(s);
            Set("ArtOrigin", s.PixelOrigin);
            Set("PixelOrigin", new Vector2(Within(s.PixelOrigin.X), Within(s.PixelOrigin.Y)));
            Set("Twinkle", s.Twinkle);
            Set("WetTexel", new Vector2(s.Scale / s.WorldInfo.Width, s.Scale / s.WorldInfo.Height));
            _effect.Parameters["SnowDepths"]?.SetValue(depth);
            int places = 0;

            for (int i = 0; i < warm.Length; i++)
            {
                places = warm[i].W != 0f ? i + 1 : places;
            }

            Set("WarmPlaces", places);
            Set("UseBogs", s.MaySwamp ? 1f : 0f);
            _effect.Parameters["Warm"]?.SetValue(warm);
            Set("UseRoads", s.Roads != null ? 1f : 0f);
            Set("RoadOffset", s.RoadOffset);
            Bind(ROADS, s.Roads);
            Set("UseLands", s.Lands != null ? 1f : 0f);
            Bind(LANDS, s.Lands);
            _device.SamplerStates[LANDS] = SamplerState.LinearClamp;
            Set("RockClimb", s.RockClimb);
            Bind(ROCKS, s.Rocks);
            _device.SamplerStates[ROCKS] = SamplerState.LinearClamp;
            _device.SamplerStates[ROADS] = SamplerState.LinearClamp;
            Set("UseJoints", s.Joints != null ? 1f : 0f);
            Bind(JOINTS, s.Joints);
            _device.SamplerStates[JOINTS] = SamplerState.LinearClamp;
            Set("UseDoors", s.Doors != null ? 1f : 0f);
            Set("DoorOffset", s.DoorOffset);
            Bind(DOORS, s.Doors);
            _device.SamplerStates[DOORS] = SamplerState.LinearClamp;
            Bind(0, world);
            BindNoise();
            bool drawn = DrawQuad(s.Rocks != null ? _snowRocks : _snow);

            if (drawn && prints is { IsEmpty: false })
            {
                DrawPrints(prints);
            }

            if (drawn && stains is { IsEmpty: false })
            {
                DrawStains(stains, _stainsInSnow, Least);
            }

            if (drawn && caps is { Count: > 0 })
            {
                DrawCaps(caps);
            }

            _device.Textures[0] = null;
            Unbind(3, 7);
            _device.Textures[JOINTS] = null;
            Unbind(SHARES, DOORS);

            return drawn;
        }

        // With all set as for the snow.
        private void DrawPrints(SnowPrints prints)
        {
            Set("Filled", prints.Filled);
            DrawRing(prints, ref _printCorners, _prints, Least);
        }

        private void DrawStains(BloodStains stains, EffectTechnique technique, BlendState blend)
        {
            Set("StainNow", stains.Now);
            Set("StainLasts", new Vector2(BloodStains.POOL_LASTS, BloodStains.PRINT_LASTS));
            DrawRing(stains, ref _stainCorners, technique, blend);
        }

        private void DrawRing<T>(QuadRing<T> ring, ref DynamicVertexBuffer corners, EffectTechnique technique, BlendState blend) where T : unmanaged, IVertexType
        {
            _device.BlendState = blend;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SetVertexBuffer(ring.Send(_device, ref corners));
            _device.Indices = QuadIndices();
            _effect.CurrentTechnique = technique;
            technique.Passes[0].Apply();
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, ring.Count * 4, 0, ring.Count * 2);
            _device.BlendState = BlendState.Opaque;
        }

        /// <summary>
        /// Draws blood over the ground in the bound target, which holds the colours of the world, before any light falls on it. Of
        /// <paramref name="s"/> it takes where the view is, and what is where in it.
        /// </summary>
        public void DrawStains(in SkyLight s, BloodStains stains)
        {
            if (_failed)
            {
                return;
            }

            Set("GridCentre", s.GridCentre);
            Set("ArtOrigin", s.PixelOrigin);
            Set("WetTexel", new Vector2(s.Scale / s.WorldInfo.Width, s.Scale / s.WorldInfo.Height));
            Bind(3, s.WorldInfo);
            Bind(7, s.WorldNormals);
            BindNoise();
            DrawStains(stains, _stains, OverColours);
            Unbind(3, 7);
        }

        // Over the colours of the world, and not its alpha.
        private static readonly BlendState OverColours = new BlendState
        {
            ColorSourceBlend = Blend.SourceAlpha,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One
        };

        private void DrawCaps(SnowCaps caps)
        {
            _capCorners ??= new DynamicVertexBuffer(_device, typeof(PrintVertex), SnowCaps.MOST * 4, BufferUsage.WriteOnly);
            _capCorners.SetData(caps.Corners, 0, caps.Count * 4, SetDataOptions.Discard);
            _device.BlendState = BlendState.Opaque;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SetVertexBuffer(_capCorners);
            _device.Indices = QuadIndices();
            _effect.CurrentTechnique = _caps;
            _caps.Passes[0].Apply();
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, caps.Count * 4, 0, caps.Count * 2);
        }

        // Each channel the least of what is there and what is drawn.
        private static readonly BlendState Least = new BlendState
        {
            ColorBlendFunction = BlendFunction.Min,
            AlphaBlendFunction = BlendFunction.Min,
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One
        };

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
            SetView(s.View, s.GridCentre);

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

        /// <summary>How much <see cref="WaterLight"/> has room for (Swamp.fxh).</summary>
        public const int RINGS = 24, PATHS = 64, WADERS = 12;

        // The places in each of a swamp's lists, and the sampler of these (Swamp.fxh).
        private const int LIST = 64, SWAMP = 5;

        // The samplers of the bands on rivers, of the maps of kinds of water, of rivers, of shores and of waves (Water.fxh).
        private const int BANDS = 11, KINDS = 12, FLOWS = 13, SHORES = 14, WAVES = 15;

        private void SetWater(in WaterLight w, Texture2D world)
        {
            Set("GridCentre", w.GridCentre);
            Set("WetTexel", new Vector2(w.Scale / world.Width, w.Scale / world.Height));
            Set("WaterOrigin", w.PixelOrigin);
            Set("WaterTime", w.Time);
            Set("UseFountains", w.HasFountains ? 1f : 0f);
            Set("UseSea", w.Shore != null ? 1f : 0f);

            if (w.Shore == null)
            {
                return;
            }

            Set("WaterStorm", w.Storm);
            Set("ShoreTiles", w.ShoreTiles);
            Set("ShoreOffset", w.ShoreOffset);

            if (w.HasSwamp)
            {
                Set("Mist", w.Mist);
                Set("UsePaths", w.HasPaths ? 1f : 0f);
                w.Paths.AsSpan(0, PATHS).CopyTo(_swampLists);
                w.Rings.AsSpan(0, RINGS).CopyTo(_swampLists.AsSpan(LIST));
                w.Waders.AsSpan(0, WADERS).CopyTo(_swampLists.AsSpan(LIST * 2));
                _swampTable ??= new Texture2D(_device, LIST, 3, false, SurfaceFormat.Vector4);
                _swampTable.SetData(_swampLists);
                Bind(SWAMP, _swampTable);
            }

            Bind(KINDS, w.Kinds);
            _device.SamplerStates[KINDS] = SamplerState.LinearClamp;
            Bind(BANDS, w.Bands);
            _device.SamplerStates[BANDS] = SamplerState.LinearWrap;
            Bind(FLOWS, w.Flows);
            _device.SamplerStates[FLOWS] = SamplerState.LinearClamp;
            Bind(SHORES, w.Shore);
            _device.SamplerStates[SHORES] = SamplerState.LinearClamp;
            Bind(WAVES, w.Waves);
            _device.SamplerStates[WAVES] = SamplerState.LinearWrap;
        }

        // The sampler of what is in the air (AirSampler).
        private const int AIR = 4;

        /// <summary>Draws the world times its light into the bound target (see RenderTargets.ComposeLit).</summary>
        internal bool Compose(Texture2D world, Texture2D light, bool highRange, bool addWorld, Texture2D wet, bool gleam, Texture2D snow, Texture2D info, Texture2D normals, in WaterLight? water, Texture2D air = null)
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
            Set("UseAir", air != null ? 1f : 0f);

            if (water != null)
            {
                SetWater(water.Value, world);
            }

            bool surfaces = wet != null || water != null;
            Bind(0, world);
            Bind(3, light);
            Bind(7, surfaces ? normals : null);
            Bind(8, wet);
            Bind(9, surfaces ? info : null);
            Bind(10, snow);
            Bind(AIR, air);

            if (surfaces)
            {
                BindNoise();
            }

            bool drawn = DrawQuad(_composites[(wet != null ? 1 : 0) + (water != null ? 2 : 0)]);
            _device.Textures[0] = null;
            Unbind(3, AIR);
            Unbind(NOISE, 10);
            _device.Textures[SWAMP] = null;
            Unbind(BANDS, FLOWS);
            Unbind(SHORES, WAVES);

            return drawn;
        }

        /// <summary>
        /// Draws into the bound target what of the finished picture <paramref name="lit"/> the water mirrors that rain leaves on the ground,
        /// for <see cref="DrawMirrored"/>. <paramref name="wet"/>: as <see cref="DrawWet"/> made it.
        /// </summary>
        internal bool DrawMirror(Texture2D lit, Texture2D wet, Texture2D info, Texture2D normals, in MirrorLight m)
        {
            if (_failed)
            {
                return false;
            }

            SetShares(m.Sky);
            _effect.Parameters["Pools"]?.SetValue(m.Pools);
            Set("Ripple", new Vector2(Within(m.Time * 1.7f), Within(-m.Time * 2.3f)));
            Set("PixelOrigin", new Vector2(Within(m.Sky.PixelOrigin.X), Within(m.Sky.PixelOrigin.Y)));
            Set("WetTexel", new Vector2(m.Sky.Scale / lit.Width, m.Sky.Scale / lit.Height));
            Bind(0, lit);
            Bind(7, normals);
            Bind(8, wet);
            Bind(9, info);
            BindNoise();

            for (int i = 0; i < _softGround.Length; i++)
            {
                uint four = m.Soft >> i * 4;
                _softGround[i] = new Vector4(four & 1, four >> 1 & 1, four >> 2 & 1, four >> 3 & 1);
            }

            _effect.Parameters["SoftGround"]?.SetValue(_softGround);
            bool drawn = DrawQuad(_mirror);
            _device.Textures[0] = null;
            Unbind(NOISE, 9);
            Unbind(SHARES, SHARES);

            return drawn;
        }

        /// <summary>
        /// Right after <see cref="DrawMirror"/>, with the same pictures: draws the finished one into the bound target, with what that made
        /// (<paramref name="mirrored"/>) on its ground.
        /// </summary>
        internal bool DrawMirrored(Texture2D lit, Texture2D mirrored, Texture2D wet, Texture2D info, in MirrorLight m)
        {
            if (_failed)
            {
                return false;
            }

            SetShares(m.Sky);
            Bind(0, lit);
            Bind(8, wet);
            Bind(9, info);
            Bind(10, mirrored);
            BindNoise();
            bool drawn = DrawQuad(_mirrored);
            _device.Textures[0] = null;
            Unbind(NOISE, SHARES);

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

            QuadIndices();

            fixed (CasterVertex* p = corners)
            {
                _casters.SetDataPointerEXT(0, (IntPtr)p, corners.Length * sizeof(CasterVertex), SetDataOptions.Discard);
            }
        }

        private IndexBuffer QuadIndices()
        {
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

            return _casterIndices;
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
                SetView(view, view.Origin);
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
            _swampTable?.Dispose();
            _noise?.Dispose();
            _casters?.Dispose();
            _printCorners?.Dispose();
            _capCorners?.Dispose();
            _stainCorners?.Dispose();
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
