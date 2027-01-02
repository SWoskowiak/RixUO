using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;


namespace ClassicUO.Renderer
{
    public class RenderTargets : IDisposable
    {
        private RenderTarget2D _uiRenderTarget;
        private RenderTarget2D _lightRenderTarget;
        private RenderTarget2D _worldRenderTarget;
        private RenderTarget2D _emissiveRenderTarget;
        private RenderTarget2D _worldInfoRenderTarget;
        private RenderTarget2D _worldNormalRenderTarget;
        private RenderTarget2D _litRenderTarget;
        private RenderTarget2D _airRenderTarget;
        private bool _worldInfoFailed;
        private bool _highRangeFailed;
        private bool _litUsed;

        // The same with what wet stone mirrors: made when first needed, then takes turns with it.
        private RenderTarget2D _mirrorRenderTarget;

        // What stands over the top of the picture, for that to mirror: colours, positions and normals as the world's.
        private RenderTarget2D _overRenderTarget, _overInfoRenderTarget, _overNormalRenderTarget;
        private bool _overUsed;
        private bool _emissiveUsed;
        private bool _airUsed;

        // The picture that fades out (CutFadeRenderer) and one to make the next in; the one last shown, and whether what glows was put over it.
        private RenderTarget2D _keptRenderTarget, _nextKeptRenderTarget, _shownRenderTarget;
        private bool _glowShown;

        private Rectangle _gameWindowOnScreen;
        private Rectangle _gameWindowAfterDPI;
        private Rectangle _gameWorldSceneOnScreen;
        private Rectangle _gameWorldSceneAfterDPI;

        private Func<Vector3> _lightsHue;
        private Func<BlendState> _lightsBlendState;

        // Adds the emissive target on top of the lit world: dst + src.
        private static readonly BlendState _emissiveBlend = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
            Name = "RenderTargets.Emissive"
        };

        private Texture2D _background;
        private SamplerState _defaultSamplerState;

        public RenderTarget2D UiRenderTarget { get => _uiRenderTarget; }
        public RenderTarget2D LightRenderTarget { get => _lightRenderTarget; }
        public RenderTarget2D WorldRenderTarget { get => _worldRenderTarget; }

        /// <summary>
        /// Light-emitting world content (additive particles). It is drawn while sharing the world
        /// target's depth buffer and composited after the light map, so darkness does not dim it.
        /// </summary>
        public RenderTarget2D EmissiveRenderTarget { get => _emissiveRenderTarget; }

        /// <summary>
        /// Binds the emissive target, clears it the first time this frame, then binds
        /// (world, emissive) together so draws depth-test against the world.
        /// Returns false when the targets are missing; the caller should then draw into the world.
        /// </summary>
        public bool BeginEmissive(GraphicsDevice device)
        {
            if (_worldRenderTarget == null || _emissiveRenderTarget == null)
            {
                return false;
            }

            if (!_emissiveUsed)
            {
                device.SetRenderTarget(_emissiveRenderTarget);
                device.Clear(ClearOptions.Target, Color.Transparent, 0f, 0);
                _emissiveUsed = true;
            }

            device.SetRenderTargets(_worldBindings);

            return true;
        }

        /// <summary>Returns to drawing into the world target (with the world-position target, see <see cref="BeginWorld"/>).</summary>
        public void EndEmissive(GraphicsDevice device)
        {
            RestoreWorld(device);
        }

        /// <summary>
        /// For what is in the air before the world: falling snow and rain, smoke. In a picture of its own, laid over the world once its
        /// water has moved and snow lies on it (<see cref="ComposeLit"/>), or the waves would bend it with the water behind it. Binds
        /// (world, air) together, for the world's depth to hide what is behind walls, or with <paramref name="alone"/> only the air.
        /// False when it is missing; the caller should then draw into the world.
        /// </summary>
        public bool BeginAir(GraphicsDevice device, bool alone = false)
        {
            if (_worldRenderTarget == null || _airRenderTarget == null)
            {
                return false;
            }

            if (!_airUsed || alone)
            {
                device.SetRenderTarget(_airRenderTarget);

                if (!_airUsed)
                {
                    device.Clear(ClearOptions.Target, Color.Transparent, 0f, 0);
                    _airUsed = true;
                }
            }

            if (!alone)
            {
                device.SetRenderTargets(_airBindings);
            }

            return true;
        }

        private readonly RenderTargetBinding[] _airBindings = new RenderTargetBinding[2];
        private readonly RenderTargetBinding[] _worldBindings = new RenderTargetBinding[2];
        private readonly RenderTargetBinding[] _worldInfoBindings = new RenderTargetBinding[3], _overBindings = new RenderTargetBinding[3];
        private bool _worldInfoBound;

        /// <summary>
        /// Each world pixel's world position (x, y relative to the light grid's centre, z), alpha 1
        /// where something in the world was drawn. Written alongside the world so lights can be
        /// stopped by walls; null where half-float targets are not available.
        /// </summary>
        public RenderTarget2D WorldInfoRenderTarget => _worldInfoRenderTarget;

        /// <summary>Which way each world pixel faces (WorldShading.fxh DecodeNormal), written with <see cref="WorldInfoRenderTarget"/>.</summary>
        public RenderTarget2D WorldNormalRenderTarget => _worldNormalRenderTarget;

        private RenderTarget2D _wetRenderTarget;

        /// <summary>How wet each world pixel is, once <see cref="BeginWet"/> has been called.</summary>
        public RenderTarget2D WetRenderTarget => _wetRenderTarget;

        /// <summary>Binds the target for how wet each world pixel is (WorldLightRenderer.DrawWet), made when first needed.</summary>
        public bool BeginWet(GraphicsDevice device)
        {
            if (_worldRenderTarget == null)
            {
                return false;
            }

            EnsureSize(device, ref _wetRenderTarget, _worldRenderTarget.Width, _worldRenderTarget.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);
            device.SetRenderTarget(_wetRenderTarget);

            return true;
        }

        private RenderTarget2D _snowRenderTarget;

        /// <summary>
        /// Binds the target for how deep the snow lies on each world pixel (WorldLightRenderer.DrawSnow), made
        /// when first needed; <paramref name="world"/> is the world's colours, for that to go by.
        /// </summary>
        public bool BeginSnow(GraphicsDevice device, out Texture2D world)
        {
            world = _worldRenderTarget;

            if (_worldRenderTarget == null)
            {
                return false;
            }

            EnsureSize(device, ref _snowRenderTarget, _worldRenderTarget.Width, _worldRenderTarget.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);
            device.SetRenderTarget(_snowRenderTarget);

            return true;
        }

        /// <summary>
        /// Ask for a light map that holds light brighter than 1 (from the next frame on), so lamps
        /// over each other can roll off softly (see <see cref="ComposeLit"/>) instead of clipping.
        /// </summary>
        public bool WantHighRange { get; set; }

        /// <summary>Whether the light map holds light brighter than 1 now.</summary>
        public bool IsHighRange => _lightRenderTarget != null && _lightRenderTarget.Format == SurfaceFormat.HalfVector4;

        /// <summary>
        /// Joins the world and its light map into one picture that <see cref="Draw"/> shows this
        /// frame, in place of blending the light map over the world: the world times its light, or
        /// with <paramref name="addWorld"/> times one plus its light. <paramref name="wet"/>: as the rain
        /// has left it (<see cref="WetRenderTarget"/>), with the <paramref name="gleam"/> in the light map's alpha;
        /// <paramref name="snow"/>: under the snow last drawn (<see cref="BeginSnow"/>); <paramref name="water"/>: with its water moving.
        /// Over all of it goes what is in the air (<see cref="BeginAir"/>), and by <paramref name="fade"/> what is left of the picture
        /// <see cref="KeepShown"/> kept. <paramref name="mirror"/>: wet stone mirrors what stands behind it.
        /// </summary>
        public void ComposeLit(GraphicsDevice device, Lighting.WorldLightRenderer renderer, bool addWorld, bool wet = false, bool gleam = false, bool snow = false, in Lighting.WaterLight? water = null, Lighting.CutFadeRenderer fadeBy = null, in Lighting.CutFadeView? fade = null, in Lighting.MirrorLight? mirror = null)
        {
            if (_litRenderTarget == null || _worldRenderTarget == null || _lightRenderTarget == null)
            {
                return;
            }

            PassTimes.Scope times = PassTimes.Measure(FramePass.Compose);
            device.SetRenderTarget(_litRenderTarget);
            _litUsed = renderer.Compose(_worldRenderTarget, _lightRenderTarget, IsHighRange, addWorld, wet ? _wetRenderTarget : null, gleam, snow ? _snowRenderTarget : null, _worldInfoRenderTarget, _worldNormalRenderTarget, water, _airUsed ? _airRenderTarget : null);
            times.Dispose();

            if (_litUsed && wet && mirror != null)
            {
                using PassTimes.Scope mirroring = PassTimes.Measure(FramePass.Mirror);
                EnsureSize(device, ref _mirrorRenderTarget, _litRenderTarget.Width, _litRenderTarget.Height, null, DepthFormat.None);
                device.SetRenderTarget(_mirrorRenderTarget);

                if (renderer.DrawMirror(_litRenderTarget, _wetRenderTarget, _worldInfoRenderTarget, _worldNormalRenderTarget, mirror.Value,
                    _overUsed ? new Lighting.OverTop(_overRenderTarget, _overInfoRenderTarget, _overNormalRenderTarget, _lightRenderTarget) : null))
                {
                    (_litRenderTarget, _mirrorRenderTarget) = (_mirrorRenderTarget, _litRenderTarget);
                }
                else
                {
                    _litUsed = false;
                }
            }

            if (_litUsed && fade != null && fadeBy != null && IsLike(_keptRenderTarget, _litRenderTarget))
            {
                using PassTimes.Scope fading = PassTimes.Measure(FramePass.CutFade);

                // What glows belongs to the picture that comes, under the one that goes.
                if (_emissiveUsed)
                {
                    fadeBy.Glow(_emissiveRenderTarget);
                    _emissiveUsed = false;
                }

                fadeBy.Fade(_keptRenderTarget, _worldInfoRenderTarget, _worldNormalRenderTarget, fade.Value);
            }

            device.SetRenderTarget(null);
        }

        /// <summary>
        /// Before a frame is drawn: keeps the picture last shown, to fade out by <see cref="ComposeLit"/> where <paramref name="view"/> says,
        /// and where one kept before was <paramref name="stillFading"/>, without the <paramref name="people"/> in it. False when it is not there any more.
        /// </summary>
        public bool KeepShown(GraphicsDevice device, Lighting.CutFadeRenderer renderer, in Lighting.CutFadeView view, bool stillFading, Vector4[] people = null)
        {
            if (_shownRenderTarget == null || _shownRenderTarget != _litRenderTarget || _worldInfoRenderTarget == null)
            {
                return false;
            }

            using PassTimes.Scope times = PassTimes.Measure(FramePass.CutFade);
            EnsureSize(device, ref _nextKeptRenderTarget, _litRenderTarget.Width, _litRenderTarget.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);
            device.SetRenderTarget(_nextKeptRenderTarget);
            renderer.Keep(_shownRenderTarget, _worldInfoRenderTarget, _worldNormalRenderTarget, _glowShown ? _emissiveRenderTarget : null, stillFading && IsLike(_keptRenderTarget, _litRenderTarget) ? _keptRenderTarget : null, view, people);
            device.SetRenderTarget(null);
            (_keptRenderTarget, _nextKeptRenderTarget) = (_nextKeptRenderTarget, _keptRenderTarget);

            return true;
        }

        private static bool IsLike(RenderTarget2D a, RenderTarget2D b) => a != null && !a.IsDisposed && a.Width == b.Width && a.Height == b.Height;

        /// <summary>
        /// Clears and binds the world target, and with it the world-position target when
        /// <paramref name="withInfo"/> is set and it exists, for drawing the world.
        /// </summary>
        public void BeginWorld(GraphicsDevice device, bool withInfo)
        {
            _worldInfoBound = withInfo && _worldInfoRenderTarget != null && _worldNormalRenderTarget != null;

            if (_worldInfoBound)
            {
                device.SetRenderTarget(_worldInfoRenderTarget);
                device.Clear(ClearOptions.Target, Vector4.Zero, 0f, 0);
                device.SetRenderTarget(_worldNormalRenderTarget);
                device.Clear(ClearOptions.Target, Vector4.Zero, 0f, 0);
            }

            device.SetRenderTarget(_worldRenderTarget);
            device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1f, 0);
            RestoreWorld(device);
        }

        /// <summary>Binds the world target alone, for drawing that must not touch world positions (shading overlays).</summary>
        public void WorldOnly(GraphicsDevice device)
        {
            device.SetRenderTarget(_worldRenderTarget);
        }

        /// <summary>Binds the world target again, with the world-position target if the world pass uses it.</summary>
        public void RestoreWorld(GraphicsDevice device)
        {
            if (_worldInfoBound)
            {
                device.SetRenderTargets(_worldInfoBindings);
            }
            else
            {
                device.SetRenderTarget(_worldRenderTarget);
            }
        }

        /// <summary>
        /// Binds targets for what stands right over the top of the world's picture, at least <paramref name="height"/> pixels of it, to be
        /// mirrored by <see cref="ComposeLit"/>. Gives the height they have, 0 when there are none.
        /// </summary>
        public int BeginOverTop(GraphicsDevice device, int height)
        {
            if (_worldRenderTarget == null || _worldInfoRenderTarget == null || _worldNormalRenderTarget == null)
            {
                return 0;
            }

            // Zooming in and out makes them only ever larger.
            int width = _worldRenderTarget.Width;
            height = Math.Max((height + 63) / 64 * 64, _overRenderTarget is { IsDisposed: false } o ? o.Height : 0);
            EnsureSize(device, ref _overRenderTarget, width, height, RenderTargetUsage.PreserveContents);
            EnsureSize(device, ref _overInfoRenderTarget, width, height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.HalfVector4);
            EnsureSize(device, ref _overNormalRenderTarget, width, height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);
            device.SetRenderTarget(_overInfoRenderTarget);
            device.Clear(ClearOptions.Target, Vector4.Zero, 0f, 0);
            device.SetRenderTarget(_overNormalRenderTarget);
            device.Clear(ClearOptions.Target, Vector4.Zero, 0f, 0);
            device.SetRenderTarget(_overRenderTarget);
            device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1f, 0);
            _overBindings[0] = new RenderTargetBinding(_overRenderTarget);
            _overBindings[1] = new RenderTargetBinding(_overInfoRenderTarget);
            _overBindings[2] = new RenderTargetBinding(_overNormalRenderTarget);
            device.SetRenderTargets(_overBindings);
            _overUsed = true;

            return height;
        }

        /// <summary>Ends the world pass: nothing is bound.</summary>
        public void EndWorld(GraphicsDevice device)
        {
            device.SetRenderTarget(null);
            _worldInfoBound = false;
        }

        public void SetLightsConfiguration(Func<BlendState> lightsBlendState, Func<Vector3> lightsHue)
        {
            _lightsBlendState = lightsBlendState;
            _lightsHue = lightsHue;
        }

        public void EnsureSizes(GraphicsDevice graphicsDevice, Rectangle gameWindowOnScreen, Rectangle gameWorldSceneAfterDPI, float dpiScale)
        {
            _gameWindowOnScreen = gameWindowOnScreen;
            _gameWindowAfterDPI = ScaleRectangle(gameWindowOnScreen, dpiScale);
            _gameWorldSceneOnScreen = ScaleRectangle(gameWorldSceneAfterDPI, 1/dpiScale);
            _gameWorldSceneAfterDPI = gameWorldSceneAfterDPI;

            EnsureSize(graphicsDevice, ref _uiRenderTarget, _gameWindowAfterDPI.Width, _gameWindowAfterDPI.Height);
            EnsureLightTarget(graphicsDevice);
            EnsureSize(graphicsDevice, ref _litRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, null, DepthFormat.None);
            // The world target keeps its contents when re-bound (see BeginEmissive), so GameScene
            // clears it explicitly at the start of each frame.
            EnsureSize(graphicsDevice, ref _worldRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents);
            EnsureSize(graphicsDevice, ref _emissiveRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents, DepthFormat.None);

            if (_worldRenderTarget != null && _emissiveRenderTarget != null)
            {
                _worldBindings[0] = new RenderTargetBinding(_worldRenderTarget);
                _worldBindings[1] = new RenderTargetBinding(_emissiveRenderTarget);
            }

            EnsureSize(graphicsDevice, ref _airRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);

            if (_worldRenderTarget != null && _airRenderTarget != null)
            {
                _airBindings[0] = new RenderTargetBinding(_worldRenderTarget);
                _airBindings[1] = new RenderTargetBinding(_airRenderTarget);
            }

            if (!_worldInfoFailed)
            {
                try
                {
                    EnsureSize(graphicsDevice, ref _worldInfoRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.HalfVector4);
                    EnsureSize(graphicsDevice, ref _worldNormalRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents, DepthFormat.None, SurfaceFormat.Color);
                }
                catch (Exception)
                {
                    // No half-float targets here: lights are not stopped by walls.
                    _worldInfoFailed = true;
                    _worldInfoRenderTarget = null;
                }
            }

            if (_worldRenderTarget != null && _worldInfoRenderTarget != null && _worldNormalRenderTarget != null)
            {
                _worldInfoBindings[0] = new RenderTargetBinding(_worldRenderTarget);
                _worldInfoBindings[1] = new RenderTargetBinding(_worldInfoRenderTarget);
                _worldInfoBindings[2] = new RenderTargetBinding(_worldNormalRenderTarget);
            }

            if (dpiScale == Math.Floor(dpiScale))
            {
                // Use PointClamp for integer DPI scaling to avoid blurriness
                _defaultSamplerState = SamplerState.PointClamp;
            }
            else
            {
                // Use LinearClamp for non-integer DPI scaling for smoother results
                _defaultSamplerState = SamplerState.LinearClamp;
            }
        }

        // It keeps what is in it: a lamp's map may be drawn in between (ParticleRenderer.DrawLampMap).
        private void EnsureLightTarget(GraphicsDevice device)
        {
            if (WantHighRange && !_highRangeFailed)
            {
                try
                {
                    EnsureSize(device, ref _lightRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents, null, SurfaceFormat.HalfVector4);

                    return;
                }
                catch (Exception)
                {
                    _highRangeFailed = true;
                    _lightRenderTarget = null;
                }
            }

            EnsureSize(device, ref _lightRenderTarget, _gameWorldSceneAfterDPI.Width, _gameWorldSceneAfterDPI.Height, RenderTargetUsage.PreserveContents);
        }

        private static Rectangle ScaleRectangle(Rectangle gameWindowOnScreen, float dpiScale) => new(
                (int)(gameWindowOnScreen.X / dpiScale),
                (int)(gameWindowOnScreen.Y / dpiScale),
                (int)(gameWindowOnScreen.Width / dpiScale),
                (int)(gameWindowOnScreen.Height / dpiScale)
            );

        private static void EnsureSize
        (
            GraphicsDevice graphicsDevice,
            ref RenderTarget2D renderTarget,
            int width,
            int height,
            RenderTargetUsage? usage = null,
            DepthFormat? depth = null,
            SurfaceFormat? format = null
        )
        {
            if (width <= 0 || height <= 0)
                return;

            PresentationParameters pp = graphicsDevice.PresentationParameters;
            RenderTargetUsage wantUsage = usage ?? pp.RenderTargetUsage;
            DepthFormat wantDepth = depth ?? pp.DepthStencilFormat;
            SurfaceFormat wantFormat = format ?? pp.BackBufferFormat;

            if (renderTarget == null || renderTarget.IsDisposed || renderTarget.Width != width || renderTarget.Height != height
                || renderTarget.RenderTargetUsage != wantUsage || renderTarget.DepthStencilFormat != wantDepth || renderTarget.Format != wantFormat)
            {
                renderTarget?.Dispose();

                renderTarget = new RenderTarget2D(
                    graphicsDevice,
                    width,
                    height,
                    false,
                    wantFormat,
                    wantDepth,
                    pp.MultiSampleCount,
                    wantUsage
                    );
            }
        }

        /// <summary>Lets go of the targets; the background is not theirs.</summary>
        public void Dispose()
        {
            foreach (RenderTarget2D target in new[] { _uiRenderTarget, _lightRenderTarget, _worldRenderTarget, _emissiveRenderTarget, _worldInfoRenderTarget, _worldNormalRenderTarget, _litRenderTarget, _mirrorRenderTarget, _overRenderTarget, _overInfoRenderTarget, _overNormalRenderTarget, _airRenderTarget, _wetRenderTarget, _snowRenderTarget, _keptRenderTarget, _nextKeptRenderTarget })
            {
                target?.Dispose();
            }
        }

        public void InitializeBackground(Texture2D background)
        {
            _background = background ?? throw new ArgumentNullException(nameof(background));
        }

        public void Draw(UltimaBatcher2D batcher)
        {
            // draw world
            Vector3 fullAlphaNoColor = Vector3.UnitZ;

            batcher.Begin();
            batcher.GraphicsDevice.Clear(ClearOptions.Target, Color.Black, 0f, 0);

            var rect = new Rectangle(
                0,
                0,
                _gameWindowOnScreen.Width,
                _gameWindowOnScreen.Height
            );
            batcher.DrawTiled(
                _background,
                rect,
                _background.Bounds,
                new Vector3(0, 0, 0.1f),
                0f
            );

            batcher.SetSampler(_defaultSamplerState);

            batcher.Draw(
                _litUsed ? _litRenderTarget : WorldRenderTarget,
                _gameWorldSceneOnScreen,
                fullAlphaNoColor,
                0f
            );

            if (!_litUsed)
            {
                if (_airUsed)
                {
                    batcher.Draw(_airRenderTarget, _gameWorldSceneOnScreen, fullAlphaNoColor, 0f);
                }

                // draw lights
                batcher.SetBlendState(_lightsBlendState?.Invoke());

                batcher.Draw(
                    LightRenderTarget,
                    _gameWorldSceneOnScreen,
                    _lightsHue?.Invoke() ?? Vector3.Up,
                    0f
                );
            }

            _shownRenderTarget = _litUsed ? _litRenderTarget : null;
            _glowShown = _emissiveUsed;
            _litUsed = _airUsed = _overUsed = false;

            // Light-emitting particles go on top of the lit world, so night does not dim them.
            if (_emissiveUsed && _emissiveRenderTarget != null)
            {
                batcher.SetBlendState(_emissiveBlend);

                batcher.Draw(
                    EmissiveRenderTarget,
                    _gameWorldSceneOnScreen,
                    fullAlphaNoColor,
                    0f
                );

                _emissiveUsed = false;
            }

            batcher.SetBlendState(null);

            // Draw UI at original window size (render target is DPI-scaled but destination is not)
            batcher.Draw(
                UiRenderTarget,
                _gameWindowOnScreen,
                fullAlphaNoColor,
                0f
            );
            
            // Reset sampler to default
            batcher.SetSampler(null);
            batcher.End();
        }
    }
}
