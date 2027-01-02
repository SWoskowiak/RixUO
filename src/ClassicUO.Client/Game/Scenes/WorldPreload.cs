// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using ClassicUO.Renderer.Particles;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    /// <summary>
    /// What draws the world's light, weather and particles. Made once and kept until the client closes, so that shaders made
    /// ready at the login screen (<see cref="WorldPreload"/>) still are in the game, and after logging in again.
    /// </summary>
    internal static class WorldRenderers
    {
        private static bool _made;

        public static ParticleRenderer Particles { get; private set; }

        /// <summary>Null where the device can't have it, as is <see cref="Light"/>.</summary>
        public static ShapeLightRenderer Shapes { get; private set; }
        public static WorldLightRenderer Light { get; private set; }
        public static CutFadeRenderer CutFade { get; private set; }

        public static void Make(GraphicsDevice device)
        {
            if (_made)
            {
                return;
            }

            Particles = new ParticleRenderer(device);
            _made = true;

            try
            {
                Shapes = new ShapeLightRenderer(device);
            }
            catch (Exception ex)
            {
                Log.Warn($"shape lighting unavailable: {ex.Message}");
            }

            try
            {
                Light = new WorldLightRenderer(device);
            }
            catch (Exception ex)
            {
                Log.Warn($"world lighting unavailable: {ex.Message}");
            }

            try
            {
                CutFade = new CutFadeRenderer(device);
            }
            catch (Exception ex)
            {
                Log.Warn($"fading roofs as one unavailable: {ex.Message}");
            }
        }

        public static void Dispose()
        {
            Particles?.Dispose();
            Shapes?.Dispose();
            Light?.Dispose();
            CutFade?.Dispose();
            Particles = null;
            Shapes = null;
            Light = null;
            CutFade = null;
            _made = false;
        }
    }

    /// <summary>
    /// Does at the login screen, a little each frame, what would otherwise hold up the first moments in the game. Graphics drivers
    /// only make a shader ready once something is drawn with it, for each kind of target and blending anew, so each step draws
    /// a dot the way the game will, where nobody sees it. Whatever is not done when the player enters the game is done there.
    /// </summary>
    internal static class WorldPreload
    {
        // Frames of the login screen drawn before the first step, for it to be there at once.
        private const int WAIT = 10;

        // Side of the targets drawn to, in pixels.
        private const int SIDE = 32;

        private static int _frames;
        private static Queue<Action<UltimaBatcher2D>> _steps;
        private static RenderTargets _targets;
        private static Texture2D _dot;

        /// <summary>Whether there is nothing left to do.</summary>
        public static bool IsDone { get; private set; }

        /// <summary>Does the next step. Call it once a frame, outside of a batch; it leaves no render target bound.</summary>
        public static void Step(UltimaBatcher2D batcher)
        {
            if (IsDone || _frames++ < WAIT)
            {
                return;
            }

            _steps ??= Steps(batcher.GraphicsDevice);

            if (_steps.TryDequeue(out Action<UltimaBatcher2D> step))
            {
                try
                {
                    step(batcher);
                }
                catch (Exception ex)
                {
                    // The game will find out for itself what does not work here.
                    Log.Warn($"preloading: {ex.Message}");
                    Finish();
                }

                batcher.GraphicsDevice.SetRenderTarget(null);
            }
            else
            {
                Finish();
            }
        }

        private static void Finish()
        {
            IsDone = true;
            _steps = null;
            _targets?.Dispose();
            _targets = null;
            _dot?.Dispose();
            _dot = null;
        }

        private static Queue<Action<UltimaBatcher2D>> Steps(GraphicsDevice device)
        {
            var steps = new Queue<Action<UltimaBatcher2D>>();
            var all = new Rectangle(0, 0, SIDE, SIDE);

            steps.Enqueue(_ => ParticleLibrary.Instance.Start(device));

            steps.Enqueue(_ =>
            {
                MaterialLibrary.Instance.Update(0f);
                MaterialLibrary.Instance.KnowLand();
            });

            steps.Enqueue(_ => Plants.TreeParts.Prepare());

            steps.Enqueue(_ =>
            {
                WorldRenderers.Make(device);
                _dot = new Texture2D(device, 1, 1, false, SurfaceFormat.Color);
                _dot.SetData(new[] { Color.White });
                _targets = new RenderTargets { WantHighRange = true };
                _targets.InitializeBackground(_dot);
                _targets.EnsureSizes(device, all, all, 1f);
            });

            AddWorld(steps, device);
            AddLight(steps, device);
            AddParticles(steps, device);

            // All of it on the screen, which the login screen is drawn over.
            void Show() => steps.Enqueue(b =>
            {
                device.SetRenderTarget(null);
                _targets.Draw(b);
            });

            Show();

            // And that fading out, as when going indoors.
            steps.Enqueue(_ =>
            {
                if (WorldRenderers.Light is { } light && WorldRenderers.CutFade is { } fade)
                {
                    var view = new CutFadeView { Scale = Vector2.One, Strength = 1f };
                    _targets.KeepShown(device, fade, view, false);
                    _targets.BeginEmissive(device);
                    _targets.ComposeLit(device, light, false, fadeBy: fade, fade: view);
                }
            });

            Show();

            return steps;
        }

        /// <summary>The world itself, with where each pixel of it is and without; shadows on it, shading, and weather in front of it.</summary>
        private static void AddWorld(Queue<Action<UltimaBatcher2D>> steps, GraphicsDevice device)
        {
            void Dot(UltimaBatcher2D b, DepthStencilState depth, Action<UltimaBatcher2D> set = null)
            {
                b.Begin();
                b.SetStencil(depth);
                set?.Invoke(b);
                b.Draw(_dot, Vector2.Zero, new Rectangle(0, 0, 1, 1), Vector3.UnitZ, 0f);
                b.SetBlendState(null);
                b.SetStencil(null);
                b.End();
            }

            steps.Enqueue(b =>
            {
                _targets.BeginWorld(device, true);
                Dot(b, DepthStencilState.Default);
            });

            steps.Enqueue(b =>
            {
                _targets.RestoreWorld(device);
                Dot(b, DepthStencilState.DepthRead);
            });

            steps.Enqueue(b =>
            {
                _targets.WorldOnly(device);
                Dot(b, DepthStencilState.Default);
            });

            steps.Enqueue(b =>
            {
                _targets.BeginAir(device, alone: true);
                Dot(b, DepthStencilState.Default);
            });

            steps.Enqueue(b =>
            {
                if (_targets.BeginOutlines(device))
                {
                    Dot(b, DepthStencilState.None, x => x.SetBlendState(BlendState.Opaque));
                    _targets.LightOutlines(device, 0.5f);
                }
            });

            steps.Enqueue(b =>
            {
                device.SetRenderTarget(_targets.LightRenderTarget);
                Dot(b, null, x =>
                {
                    x.SetBlendState(GameScene.LightBlend);
                    x.SetLightOcclusion(Occlusion());
                });
                b.SetLightOcclusion(null);
            });

            steps.Enqueue(_ =>
            {
                if (WorldRenderers.Shapes is { } shapes)
                {
                    _targets.WorldOnly(device);
                    shapes.Begin(shapes.BuildTransform(Matrix.Identity), Vector4.One);
                    shapes.Draw(_dot, Vector2.Zero, 0f, 0f, default, default);
                }
            });
        }

        /// <summary>The sun's shadows, snow, wetness, the light of the sky, and all of these put together.</summary>
        private static void AddLight(Queue<Action<UltimaBatcher2D>> steps, GraphicsDevice device)
        {
            SkyLight Sky() => new SkyLight { Volume = _dot, Links = _dot, WorldInfo = _dot, WorldNormals = _dot, Scale = 1f };

            void With(Action<WorldLightRenderer> draw) => steps.Enqueue(_ =>
            {
                if (WorldRenderers.Light is { } light)
                {
                    draw(light);
                }
            });

            With(light =>
            {
                light.SetCasters(new CasterVertex[4]);
                light.DrawSunMap(SunView.Around(Vector3.Normalize(new Vector3(0f, 1f, 1f)), Vector2.Zero, Vector3.Zero, 16f, 16f, WorldLightRenderer.SUN_MAP_SIZE), new List<(Texture2D, int)> { (_dot, 1) });
                light.SetCasters(default);
            });

            // Snow away from mountains, and by them, with a print in it and some on a lamp.
            var prints = new SnowPrints();
            prints.Add(Vector3.Zero, Vector2.UnitX, PrintKind.Foot, 1f);

            var caps = new SnowCaps();
            caps.Add(Vector3.Zero, new LampRoof(0f, 0f, 8f, 4f, 8f));

            var stains = new BloodStains();
            stains.AddPool(Vector3.Zero, 1f, Color.Red, -1f);

            With(light =>
            {
                _targets.WorldOnly(device);
                light.DrawStains(Sky(), stains);
            });

            foreach (Texture2D rocks in new[] { null, _dot })
            {
                With(light =>
                {
                    if (_targets.BeginSnow(device, out Texture2D world))
                    {
                        SkyLight sky = Sky();
                        sky.Rocks = rocks;
                        light.DrawSnow(sky, world, Vector4.One, new Vector4[WorldLightRenderer.WARM_PLACES], prints, caps, stains);
                    }
                });
            }

            With(light =>
            {
                if (_targets.BeginWet(device))
                {
                    light.DrawWet(Sky(), new Color[WorldLightRenderer.MATERIALS * WorldLightRenderer.AREAS]);
                }
            });

            With(light =>
            {
                device.SetRenderTarget(_targets.LightRenderTarget);
                light.DrawSky(Sky());
            });

            // Put together dry, wet, by the water, and both, each its own shader.
            foreach ((bool wet, WaterLight? water) in new (bool, WaterLight?)[] { (true, new WaterLight()), (false, new WaterLight()), (true, null), (false, null) })
            {
                With(light => _targets.ComposeLit(device, light, false, wet, water: water));
            }

            With(light => _targets.ComposeLit(device, light, false, true, mirror: new MirrorLight { Sky = Sky() }));
        }

        /// <summary>Smoke and snow in the air, what glows, and the light that gives.</summary>
        private static void AddParticles(Queue<Action<UltimaBatcher2D>> steps, GraphicsDevice device)
        {
            var one = new ParticleInstance[1];

            void With(Action<ParticleRenderer, Matrix> draw) => steps.Enqueue(_ => draw(WorldRenderers.Particles, WorldRenderers.Particles.BuildTransform(Matrix.Identity, 0, 0)));

            With((particles, at) =>
            {
                _targets.WorldOnly(device);
                particles.Draw(_dot, one, at, ParticleBlend.Alpha, DepthStencilState.DepthRead, false);
            });

            With((particles, at) =>
            {
                _targets.BeginAir(device);
                particles.DrawAir(_dot, one, at, DepthStencilState.DepthRead, false);
            });

            // With rooms in view.
            With((particles, at) =>
            {
                _targets.BeginAir(device);
                particles.DrawAir(_dot, one, at, DepthStencilState.DepthRead, false, new SkyLight { WorldInfo = _dot, WorldNormals = _dot, Volume = _dot, Links = _dot, VolumeSize = 1f, VolumeLevels = 1f, LevelHeight = 1f });
            });

            With((particles, at) =>
            {
                _targets.BeginEmissive(device);
                particles.DrawEmissive(_dot, one, at, DepthStencilState.DepthRead, false);
            });

            With((particles, at) =>
            {
                device.SetRenderTarget(_targets.LightRenderTarget);
                particles.Draw(_dot, one, at, ParticleBlend.Additive, DepthStencilState.None, false);
            });

            With((particles, at) =>
            {
                device.SetRenderTarget(_targets.LightRenderTarget);
                particles.SetOcclusion(Vector2.Zero, 1f, Occlusion());
                particles.DrawLampMap(default, _targets.LightRenderTarget);
                particles.DrawOccludedLights(_dot, one, new LightInstance[1], at, false);
                particles.SetOcclusion(Vector2.Zero, 1f, null);
                particles.ResetStats();
            });
        }

        private static LightOcclusion Occlusion() => new LightOcclusion
        {
            WorldInfo = _dot,
            WorldNormals = _dot,
            EdgeLights = _dot,
            EdgeHeights = _dot,
            CentreHeights = _dot,
            Openings = _dot,
            Shaped = true
        };
    }
}
