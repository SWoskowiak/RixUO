// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Particles
{
    public enum ParticleBlend : byte
    {
        Additive,
        Alpha
    }

    /// <summary>
    /// Draws large numbers of sprites with one instanced draw call per batch.
    /// Knows nothing about the game: callers hand it a texture and a span of instances.
    /// </summary>
    public sealed class ParticleRenderer : IDisposable
    {
        private const int INITIAL_CAPACITY = 8192;

        private static readonly BlendState _additive = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            Name = "Particles.Additive"
        };

        // Emissive pass: targets are (world, emissive), and the emissive one accumulates additively.
        // The world target only lends its depth buffer: the shader adds zero to it. Masking its colour
        // writes instead hides the particles altogether on OpenGL and Direct3D 11.
        private static readonly BlendState _emissive = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            Name = "Particles.Emissive"
        };

        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectParameter _matrixParam, _viewportParam, _atlasSizeParam, _pixelSnapParam;
        private readonly EffectParameter _gridCentreParam, _gridSizeParam, _shadowFillParam, _shadowSoftnessParam, _lightShapeParam, _useWetParam;
        private readonly EffectParameter _useVolumeParam, _volumeOffsetParam, _volumeSizeParam, _volumeLevelsParam, _volumeBaseParam, _levelHeightParam;
        private readonly EffectTechnique _technique, _emissiveTechnique, _airTechnique, _occludedLightTechnique, _worldLightTechnique, _lampMapTechnique;
        private readonly EffectParameter _lampAtParam, _lampCellsParam, _lampSwaysParam;
        private LampMapPage _lampMaps;
        private readonly VertexBufferBinding[] _lightBindings = new VertexBufferBinding[3];
        private DynamicVertexBuffer _worldBuffer;
        private int _worldCapacity;
        private Lighting.LightOcclusion _occlusion;
        private readonly VertexBuffer _cornerBuffer;
        private readonly IndexBuffer _indexBuffer;
        private readonly VertexBufferBinding[] _bindings = new VertexBufferBinding[2];
        private DynamicVertexBuffer _instanceBuffer;
        private int _instanceCapacity;
        private int _instancePosition;
        private bool _failed;

        public ParticleRenderer(GraphicsDevice device)
        {
            _device = device;
            _effect = new Effect(device, Resources.GetParticleShader().ToArray());
            _matrixParam = _effect.Parameters["MatrixTransform"];
            _viewportParam = _effect.Parameters["Viewport"];
            _atlasSizeParam = _effect.Parameters["AtlasSize"];
            _pixelSnapParam = _effect.Parameters["PixelSnap"];
            _technique = _effect.Techniques["ParticleTechnique"];
            _emissiveTechnique = _effect.Techniques["EmissiveTechnique"];
            _airTechnique = _effect.Techniques["AirTechnique"];
            _useVolumeParam = _effect.Parameters["UseVolume"];
            _volumeOffsetParam = _effect.Parameters["VolumeOffset"];
            _volumeSizeParam = _effect.Parameters["VolumeSize"];
            _volumeLevelsParam = _effect.Parameters["VolumeLevels"];
            _volumeBaseParam = _effect.Parameters["VolumeBase"];
            _levelHeightParam = _effect.Parameters["LevelHeight"];
            _occludedLightTechnique = _effect.Techniques["OccludedLightTechnique"];
            _worldLightTechnique = _effect.Techniques["WorldLightTechnique"];
            _lampMapTechnique = _effect.Techniques["LampMapTechnique"];
            _lampAtParam = _effect.Parameters["LampAt"];
            _lampCellsParam = _effect.Parameters["LampCells"];
            _lampSwaysParam = _effect.Parameters["LampSways"];
            _lightShapeParam = _effect.Parameters["LightShape"];
            _useWetParam = _effect.Parameters["UseWet"];
            _gridCentreParam = _effect.Parameters["GridCentre"];
            _gridSizeParam = _effect.Parameters["GridSize"];
            _shadowFillParam = _effect.Parameters["ShadowFill"];
            _shadowSoftnessParam = _effect.Parameters["ShadowSoftness"];
            _effect.CurrentTechnique = _technique;

            _cornerBuffer = new VertexBuffer(device, ParticleCorner.VertexDeclaration, 4, BufferUsage.WriteOnly);
            _cornerBuffer.SetData(new[]
            {
                new ParticleCorner { Corner = new Vector2(0, 0) },
                new ParticleCorner { Corner = new Vector2(1, 0) },
                new ParticleCorner { Corner = new Vector2(0, 1) },
                new ParticleCorner { Corner = new Vector2(1, 1) }
            });

            _indexBuffer = new IndexBuffer(device, IndexElementSize.SixteenBits, 6, BufferUsage.WriteOnly);
            _indexBuffer.SetData(new short[] { 0, 1, 2, 1, 3, 2 });

            EnsureCapacity(INITIAL_CAPACITY);
        }

        /// <summary>False once the device has refused instanced drawing; callers can skip work.</summary>
        public bool IsAvailable => !_failed;

        /// <summary>Instances drawn since the last <see cref="ResetStats"/>.</summary>
        public int InstancesDrawn { get; private set; }
        public int DrawCalls { get; private set; }

        public void ResetStats()
        {
            InstancesDrawn = 0;
            DrawCalls = 0;
        }

        /// <summary>
        /// Builds the transform used by <see cref="Draw"/>: draw space -> world offset -> camera -> clip.
        /// Mirrors UltimaBatcher2D so particles line up with world sprites exactly.
        /// </summary>
        public Matrix BuildTransform(Matrix camera, int worldOffsetX, int worldOffsetY)
        {
            Viewport vp = _device.Viewport;
            Matrix.CreateOrthographicOffCenter(0f, vp.Width, vp.Height, 0, short.MinValue, short.MaxValue, out Matrix ortho);
            Matrix result = Matrix.CreateTranslation(-worldOffsetX, -worldOffsetY, 0f) * camera * ortho;

            return result;
        }

        public void Draw
        (
            Texture2D texture,
            ReadOnlySpan<ParticleInstance> instances,
            in Matrix transform,
            ParticleBlend blend,
            DepthStencilState depth,
            bool pixelSnap
        )
        {
            BlendState state = blend == ParticleBlend.Additive ? _additive : BlendState.AlphaBlend;
            DrawCore(texture, instances, transform, state, _technique, depth, pixelSnap);
        }

        /// <summary>
        /// Draws additive instances into the second of two bound render targets (world, emissive).
        /// The first target supplies the depth test and is left untouched, so the caller can add
        /// the emissive target on top after the light map and keep the glow out of the darkness.
        /// </summary>
        public void DrawEmissive
        (
            Texture2D texture,
            ReadOnlySpan<ParticleInstance> instances,
            in Matrix transform,
            DepthStencilState depth,
            bool pixelSnap
        )
        {
            DrawCore(texture, instances, transform, _emissive, _emissiveTechnique, depth, pixelSnap);
        }

        /// <summary>
        /// Draws see-through instances into the second of two bound render targets (world, air: RenderTargets.BeginAir).
        /// The first lends its depth and stays as it is: the shader gives it nothing, at no strength.
        /// <paramref name="open"/>: with the insides of houses in view, what tells how open to the sky each pixel is (its volume);
        /// what falls from the sky (<see cref="ParticleInstance.FLAG_WEATHER"/>) is not drawn over what is indoors then.
        /// </summary>
        public void DrawAir(Texture2D texture, ReadOnlySpan<ParticleInstance> instances, in Matrix transform, DepthStencilState depth, bool pixelSnap, in Lighting.SkyLight? open = null)
        {
            if (open is not { Volume: not null, Links: not null, WorldInfo: not null, WorldNormals: not null } sky || _airTechnique == null)
            {
                DrawCore(texture, instances, transform, BlendState.AlphaBlend, _emissiveTechnique, depth, pixelSnap);

                return;
            }

            _useVolumeParam?.SetValue(1f);
            _volumeOffsetParam?.SetValue(sky.VolumeOffset);
            _volumeSizeParam?.SetValue(sky.VolumeSize);
            _volumeLevelsParam?.SetValue(sky.VolumeLevels);
            _volumeBaseParam?.SetValue(sky.VolumeBase);
            _levelHeightParam?.SetValue(sky.LevelHeight);

            void Bind(int slot, Texture2D what)
            {
                _device.Textures[slot] = what;
                _device.SamplerStates[slot] = SamplerState.PointClamp;
            }

            Bind(INFO, sky.WorldInfo);
            Bind(NORMALS, sky.WorldNormals);
            Bind(VOLUME, sky.Volume);
            Bind(LINKS, sky.Links);
            DrawCore(texture, instances, transform, BlendState.AlphaBlend, _airTechnique, depth, pixelSnap);
            _device.Textures[INFO] = _device.Textures[NORMALS] = _device.Textures[VOLUME] = _device.Textures[LINKS] = null;
        }

        // Particles.fx: WorldInfoSampler, WorldNormalSampler, VolumeSampler, LinkSampler.
        private const int INFO = 3, NORMALS = 7, VOLUME = 11, LINKS = 12;

        /// <summary>
        /// Sets what <see cref="DrawOccludedLights"/> stops light with, its wall grid
        /// <paramref name="gridSize"/> tiles a side centred on tile <paramref name="gridCentre"/>. Null
        /// turns it off.
        /// </summary>
        public void SetOcclusion(Vector2 gridCentre, float gridSize, Lighting.LightOcclusion occlusion)
        {
            _gridCentreParam?.SetValue(gridCentre);
            _gridSizeParam?.SetValue(gridSize);
            _occlusion = occlusion;

            if (occlusion != null)
            {
                _shadowFillParam?.SetValue(occlusion.ShadowFill);
                _shadowSoftnessParam?.SetValue(occlusion.ShadowSoftness);
                _lightShapeParam?.SetValue(occlusion.Shape);
                _useWetParam?.SetValue(occlusion.Wet != null ? 1f : 0f);
            }
        }

        /// <summary>
        /// Draws the map of one lamp (<see cref="LightInstance.Map"/>), its light stopped by what <see cref="SetOcclusion"/> set. The
        /// render target bound before is bound again after; its content has to last.
        /// </summary>
        public void DrawLampMap(in LampMapPage.Square square, RenderTarget2D boundBefore)
        {
            if (_occlusion == null || !_occlusion.IsComplete || _lampMapTechnique == null)
            {
                return;
            }

            Viewport viewport = _device.Viewport;
            _lampMaps ??= new LampMapPage(_device);
            _lampAtParam.SetValue(square.At);
            _lampCellsParam.SetValue(square.Cells);
            _lampSwaysParam.SetValue(square.Sway);
            _effect.CurrentTechnique = _lampMapTechnique;
            _occlusion.Bind(_device);
            _lampMaps.Draw(square.Index, _lampMapTechnique.Passes[0]);
            Lighting.LightOcclusion.Unbind(_device);
            _device.SetRenderTarget(boundBefore);
            _device.Viewport = viewport;
        }

        // Occlusion.fxh LampMapSampler.
        private const int LAMP_MAPS = 13;

        /// <summary>
        /// Draws light instances additively, each stopped by walls between it and the world under
        /// each pixel. <paramref name="worlds"/> gives every light's world position, one per instance. Without occlusion set (see <see cref="SetOcclusion"/>) they are
        /// drawn plainly.
        /// </summary>
        public void DrawOccludedLights
        (
            Texture2D texture,
            ReadOnlySpan<ParticleInstance> instances,
            ReadOnlySpan<LightInstance> worlds,
            in Matrix transform,
            bool pixelSnap
        )
        {
            if (_occludedLightTechnique == null || _occlusion == null || !_occlusion.IsComplete || worlds.Length < instances.Length)
            {
                Draw(texture, instances, transform, ParticleBlend.Additive, DepthStencilState.None, pixelSnap);

                return;
            }

            _occlusion.Bind(_device);
            _device.Textures[LAMP_MAPS] = _lampMaps?.Texture;
            _device.SamplerStates[LAMP_MAPS] = SamplerState.PointClamp;
            EffectTechnique technique = _occlusion.Shaped && _worldLightTechnique != null ? _worldLightTechnique : _occludedLightTechnique;
            DrawCore(texture, instances, transform, _additive, technique, DepthStencilState.None, pixelSnap, worlds);
            Lighting.LightOcclusion.Unbind(_device);
            _device.Textures[LAMP_MAPS] = null;
        }

        private void DrawCore
        (
            Texture2D texture,
            ReadOnlySpan<ParticleInstance> instances,
            in Matrix transform,
            BlendState blend,
            EffectTechnique technique,
            DepthStencilState depth,
            bool pixelSnap,
            ReadOnlySpan<LightInstance> worlds = default
        )
        {
            if (_failed || texture == null || texture.IsDisposed || instances.IsEmpty)
            {
                return;
            }

            Viewport vp = _device.Viewport;
            _matrixParam.SetValue(transform);
            _viewportParam.SetValue(new Vector2(vp.Width, vp.Height));
            _atlasSizeParam.SetValue(new Vector2(texture.Width, texture.Height));
            _pixelSnapParam.SetValue(pixelSnap ? 1f : 0f);

            _device.BlendState = blend;
            _device.DepthStencilState = depth ?? DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _device.SamplerStates[0] = SamplerState.PointClamp;
            _device.Textures[0] = texture;
            _device.Indices = _indexBuffer;

            _effect.CurrentTechnique = technique;
            technique.Passes[0].Apply();

            while (!instances.IsEmpty)
            {
                int count = Math.Min(instances.Length, _instanceCapacity);
                int start = Upload(instances.Slice(0, count));

                if (worlds.IsEmpty)
                {
                    _bindings[0] = new VertexBufferBinding(_cornerBuffer, 0, 0);
                    _bindings[1] = new VertexBufferBinding(_instanceBuffer, start, 1);
                    _device.SetVertexBuffers(_bindings);
                }
                else
                {
                    UploadWorlds(worlds.Slice(0, count));
                    _lightBindings[0] = new VertexBufferBinding(_cornerBuffer, 0, 0);
                    _lightBindings[1] = new VertexBufferBinding(_instanceBuffer, start, 1);
                    _lightBindings[2] = new VertexBufferBinding(_worldBuffer, 0, 1);
                    _device.SetVertexBuffers(_lightBindings);
                    worlds = worlds.Slice(count);
                }

                try
                {
                    _device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 4, 0, 2, count);
                }
                catch (NoSuitableGraphicsDeviceException)
                {
                    _failed = true;

                    return;
                }

                InstancesDrawn += count;
                DrawCalls++;
                instances = instances.Slice(count);
            }
        }

        private unsafe int Upload(ReadOnlySpan<ParticleInstance> data)
        {
            if (data.Length > _instanceCapacity)
            {
                EnsureCapacity(data.Length);
            }

            SetDataOptions hint;
            int start;

            if (_instancePosition + data.Length > _instanceCapacity)
            {
                start = 0;
                hint = SetDataOptions.Discard;
            }
            else
            {
                start = _instancePosition;
                hint = SetDataOptions.NoOverwrite;
            }

            fixed (ParticleInstance* p = data)
            {
                _instanceBuffer.SetDataPointerEXT
                (
                    start * ParticleInstance.SIZE_IN_BYTES,
                    (IntPtr)p,
                    data.Length * ParticleInstance.SIZE_IN_BYTES,
                    hint
                );
            }

            _instancePosition = start + data.Length;

            return start;
        }

        // Few lights a frame: the world positions are rewritten from the start every batch.
        private unsafe void UploadWorlds(ReadOnlySpan<LightInstance> data)
        {
            if (data.Length > _worldCapacity)
            {
                _worldBuffer?.Dispose();
                _worldCapacity = Math.Max(256, _instanceCapacity);

                while (_worldCapacity < data.Length)
                {
                    _worldCapacity *= 2;
                }

                _worldBuffer = new DynamicVertexBuffer(_device, LightInstance.VertexDeclaration, _worldCapacity, BufferUsage.WriteOnly);
            }

            fixed (LightInstance* p = data)
            {
                _worldBuffer.SetDataPointerEXT(0, (IntPtr)p, data.Length * LightInstance.SIZE_IN_BYTES, SetDataOptions.Discard);
            }
        }

        /// <summary>Grows the instance buffer ahead of a large frame so it is not reallocated mid-draw.</summary>
        public void EnsureCapacity(int instances)
        {
            if (instances <= _instanceCapacity)
            {
                return;
            }

            int capacity = Math.Max(INITIAL_CAPACITY, _instanceCapacity);

            while (capacity < instances)
            {
                capacity *= 2;
            }

            _instanceBuffer?.Dispose();
            _instanceBuffer = new DynamicVertexBuffer(_device, ParticleInstance.VertexDeclaration, capacity, BufferUsage.WriteOnly);
            _instanceCapacity = capacity;
            _instancePosition = 0;
        }

        public void Dispose()
        {
            _effect?.Dispose();
            _cornerBuffer?.Dispose();
            _indexBuffer?.Dispose();
            _instanceBuffer?.Dispose();
            _worldBuffer?.Dispose();
            _lampMaps?.Dispose();
        }
    }
}

namespace ClassicUO.Renderer
{
    public partial class Resources
    {
        [FileEmbed.FileEmbed("shaders/Particles.fxc")]
        public static partial ReadOnlySpan<byte> GetParticleShader();
    }
}
