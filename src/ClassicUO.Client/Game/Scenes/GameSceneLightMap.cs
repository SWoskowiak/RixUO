// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using ClassicUO.Renderer.Particles;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    // The light map is drawn after the world so walls can stop light. While the world is drawn,
    // each pixel's world position goes to a second target (RenderTargets.WorldInfoRenderTarget);
    // the lights are then drawn walking from each light to the world under each pixel through
    // the wall grid (TileGrid, uploaded as three small textures). Shape lighting, drawn with the
    // world, uses the lights of the frame before. The light of the sky and the sun comes first,
    // see GameSceneSkyLight.
    internal partial class GameScene
    {
        private enum LightPass : byte
        {
            /// <summary>Daylight, nothing glowing: the light map is left empty.</summary>
            None,

            /// <summary>Daylight with effect lights: only they are drawn.</summary>
            DaylightGlow,

            /// <summary>Daylight with the sky and sun drawn (shadows, dimmer rooms), and effect lights.</summary>
            Day,

            /// <summary>Night or dungeon: ambient, classic and effect lights.</summary>
            Dark
        }

        private const int LIGHT_GRID = TileGrid.GRID;

        // Height above its tile at which light meets a window, and a lit sprite's middle.
        private const float WINDOW_HEIGHT = 8f;
        private const float SPRITE_HEIGHT = 8f;

        // Tiles beyond a light's reach in which the walls still count (pixels on tall walls).
        private const int REACH_MARGIN = 2;

        private LightPass _lightPass;
        private bool _writeWorldInfo;
        private Vector2 _gridCentre;
        private Texture2D _edgeLightTexture, _edgeHeightTexture, _centreHeightTexture, _openingTexture;
        private readonly byte[] _openingBytes = new byte[LIGHT_GRID * LIGHT_GRID * 4];
        private readonly byte[] _edgeLightBytes = new byte[LIGHT_GRID * LIGHT_GRID * 4];
        private readonly byte[] _edgeHeightBytes = new byte[LIGHT_GRID * LIGHT_GRID * 4];
        private readonly byte[] _centreHeightBytes = new byte[LIGHT_GRID * LIGHT_GRID * 4];
        private readonly LightOcclusion _occlusion = new LightOcclusion();
        private readonly LampMaps _lampMaps = new LampMaps();
        private Func<int, int, int, int> _floorUnder;

        // Adds a light at the strength it was drawn with. BlendState.Additive multiplies by its alpha,
        // which the shader already did: a light at 0.6 came out at 0.36.
        internal static readonly BlendState LightBlend = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            Name = "GameScene.AddLight"
        };

        private LightInstance[] _dynamicWorlds = Array.Empty<LightInstance>();
        private ParticleInstance[] _joined = Array.Empty<ParticleInstance>();
        private ParticleInstance[] _uncovered = Array.Empty<ParticleInstance>();

        // With ClassicUO lighting: its fixed shadow under everyone.
        private static readonly ShadowSettings _classicShadows = new ShadowSettings { Enabled = false };

        // This frame's classic lights, handed to shape lighting next frame (it draws with the world).
        private readonly List<Vector4> _shapeFeed = new List<Vector4>();
        private readonly List<(float Strength, float Ceiling)> _shapeFeedStrength = new List<(float Strength, float Ceiling)>();

        /// <summary>A classic light drawn last frame, for -tile.</summary>
        internal readonly record struct DrawnLight(int TileX, int TileY, int TileZ, bool OnWall, bool IsWindow, float OriginX, float OriginY, float Z, float RadiusPixels, float Strength, float Ceiling);

        private readonly List<DrawnLight> _drawnLights = new List<DrawnLight>();

        /// <summary>The classic lights of the last light map drawn.</summary>
        internal IReadOnlyList<DrawnLight> DrawnLights => _drawnLights;

        /// <summary>Whether walls stop light (materials.json wallsStopLight), on the CPU too.</summary>
        private static bool WallsStopLightSetting => MaterialLibrary.Instance.Settings.WallsStopLight;

        /// <summary>Share of a light still arriving behind a wall (materials.json shadowFill).</summary>
        private static float ShadowFill => Math.Clamp(MaterialLibrary.Instance.Settings.ShadowFill, 0f, 1f);

        /// <summary>How wide a light is in tiles, softening the edges of wall shadows (materials.json shadowSoftness).</summary>
        private static float ShadowSoftness => Math.Clamp(MaterialLibrary.Instance.Settings.ShadowSoftness, 0f, 4f);

        /// <summary>
        /// Before the world: decides what the light map will hold, sets the grid the world pass
        /// writes positions against, and gives shape lighting its lights.
        /// </summary>
        private void PrepareLightsRendering(UltimaBatcher2D batcher, RenderTargets renderTargets)
        {
            bool grayscaleDeath = _world.Player.IsDead && ProfileManager.CurrentProfile.EnableBlackWhiteEffect;
            bool dark = (UseLights || UseAltLights) && !grayscaleDeath;

            ShapeLighting shapes = ShapeLighting.Instance;
            shapes.BeginFrame(false, 1f);
            PrepareWorldLight(renderTargets, !grayscaleDeath);

            // Shadows: from the sun by day (by the hour when the time-of-day preview gives one), and
            // from the lights below at night.
            ObjectShadows shadows = ObjectShadows.Instance;
            Profile profile = ProfileManager.CurrentProfile;
            float clear = _drawSky ? 1f - SkyAmbient.ShadowCut(shapes.Settings.World, _weatherCover) : 1f;
            shadows.BeginFrame(DynamicLighting ? shapes.Settings.Shadows : _classicShadows, Daylight(), profile.FixedHour, PrepareSunShade(batcher), clear);

            // Dynamic lights from particle effects. At night they join the normal light map; in
            // daylight they are drawn alone and composited as world * (1 + light), which is exactly
            // neutral where no light falls. They are built now for shape lighting, drawn later.
            int dynamicCount = 0;

            if (!grayscaleDeath && _particleRenderer != null && _particleRenderer.IsAvailable && ParticleLibrary.Instance.Atlas != null)
            {
                float multiplier = dark ? 1f : ParticleLibrary.Instance.Config.DaylightIntensity;
                dynamicCount = _world.Particles.BuildLights(multiplier).Length;
            }
            else
            {
                _world.Particles.BuildLights(0f);
            }

            bool daylightGlow = !dark && dynamicCount != 0;
            InitializeRenderTargets(renderTargets, daylightGlow);
            _lightPass = dark ? LightPass.Dark : _drawSky ? LightPass.Day : daylightGlow ? LightPass.DaylightGlow : LightPass.None;

            _writeWorldInfo = _lightPass != LightPass.None && DynamicLighting && (WallsStopLightSetting || _shapeLights || _drawSky) && renderTargets.WorldInfoRenderTarget != null;
            _gridCentre = new Vector2(_world.Player.X, _world.Player.Y);
            batcher.SetWorldGrid(_gridCentre, LIGHT_GRID);

            if (_lightPass != LightPass.Dark)
            {
                _shapeFeed.Clear();
                _shapeFeedStrength.Clear();

                return;
            }

            // With relief on, round things are shaded with everything else.
            shapes.BeginFrame(DynamicLighting && !(_shapeLights && _relief > 0f), Vector3.Dot(AmbientLight(), new Vector3(1f / 3f)));

            for (int i = 0; i < _shapeFeed.Count; i++)
            {
                Vector4 f = _shapeFeed[i];
                (float strength, float ceiling) = _shapeFeedStrength[i];
                shapes.AddLight(f.X, f.Y, f.Z, f.W, strength, ceiling);
                shadows.AddLight(f.X, f.Y, f.Z, f.W, strength, ceiling);
            }

            _shapeFeed.Clear();
            _shapeFeedStrength.Clear();

            foreach (LightPoint p in _world.Particles.LightPoints)
            {
                float x = p.X, y = p.Y;
                _world.Tiles.LightOrigin(ParticleSystem.Tile(p.X), ParticleSystem.Tile(p.Y), p.Z, ref x, ref y);
                shapes.AddLight(x, y, p.Z, p.RadiusPixels, p.Intensity, p.Ceiling);
                shadows.AddLight(x, y, p.Z, p.RadiusPixels, p.Intensity, p.Ceiling);
            }
        }

        /// <summary>How much of the day's light there is, 0 at night (or in a dungeon) to 1 at full day.</summary>
        private float Daylight()
        {
            int level = _world.Light.HasTimeOfDayOverride ? _world.Light.TimeOfDayLevel : _world.Light.Overall;

            return Math.Clamp(1f - level / (float)TimeOfDayLight.NIGHT_LEVEL, 0f, 1f);
        }

        /// <summary>Share of a light reaching a shadow caster: walls in between stop its shadow too.</summary>
        private float ShadowTransmission(Vector3 light, Vector3 at)
        {
            if (!WallsStopLightSetting || _world?.Map == null)
            {
                return 1f;
            }

            return _world.Tiles.Transmission(light.X, light.Y, light.Z, at.X, at.Y, at.Z);
        }

        /// <summary>
        /// The light everywhere while it is not full day: the hour's, moonlight and what rain leaves of
        /// them, or without world lighting (and in dungeons) the light level alone.
        /// </summary>
        private Vector3 AmbientLight()
        {
            if (!DynamicLighting)
            {
                return new Vector3(_world.Light.IsometricLevel - (ProfileManager.CurrentProfile.DarkNightsOn ? 0.04f : 0f));
            }

            if (IsUnderground)
            {
                return new Vector3(_world.Light.IsometricLevel);
            }

            return _drawSky
                ? SkyAmbient.At(ShapeLighting.Instance.Settings.World, _world.Light.SkyLevel, _world.Light.PersonalLevel, Daylight(), _rainCover, SkyStrength)
                : new Vector3(Math.Max(_world.Light.SkyLevel * SkyStrength, _world.Light.PersonalLevel));
        }

        /// <summary>The light everywhere when the world is drawn fully lit, less by day under rain.</summary>
        private Vector3 FullLight() =>
            IsUnderground ? Vector3.One : SkyAmbient.FullDay(ShapeLighting.Instance.Settings.World, Daylight(), _rainCover, SkyStrength, _world.Light.PersonalLevel);

        /// <summary>After the world: draws this frame's lights into the light map.</summary>
        private void DrawLightMap(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets)
        {
            GraphicsDevice device = batcher.GraphicsDevice;
            DrawStains(renderTargets);
            device.SetRenderTarget(renderTargets.LightRenderTarget);

            switch (_lightPass)
            {
                case LightPass.None:
                    device.Clear(ClearOptions.Target, Color.Transparent, 0f, 0);

                    break;

                case LightPass.DaylightGlow:
                    device.Clear(ClearOptions.Target, Color.Black, 0f, 0);
                    DrawDaylightGlow(ref matrix, renderTargets);

                    break;

                case LightPass.Day:
                    if (!DrawSkyLight(renderTargets, FullLight()))
                    {
                        device.Clear(ClearOptions.Target, Color.White, 0f, 0);
                    }

                    DrawDaylightGlow(ref matrix, renderTargets);

                    break;

                case LightPass.Dark:
                    DrawDarkLights(batcher, ref matrix, renderTargets);

                    break;
            }

            device.SetRenderTarget(null);
            _lightCount = 0;
            _lightSources.Clear();

            if (_lightPass != LightPass.None && _compose)
            {
                renderTargets.ComposeLit(device, _worldLight, _lightPass == LightPass.DaylightGlow, _drawWet, _gleam, _drawSnow, PrepareWater(), WorldRenderers.CutFade, _cutFade.View, _mirror);
            }
        }

        private void DrawDaylightGlow(ref Matrix matrix, RenderTargets renderTargets)
        {
            var bounds = new LightBounds(_gridCentre);
            AddDynamicBounds(ref bounds);
            bool occlude = _writeWorldInfo && FillWallTextures(bounds, renderTargets);
            DrawDynamicLights(ref matrix, occlude, renderTargets);
        }

        /// <summary>The lights as ClassicUO draws them: their sprites added to one flat light level.</summary>
        private void DrawClassicLights(UltimaBatcher2D batcher, ref Matrix matrix)
        {
            using PassTimes.Scope times = PassTimes.Measure(FramePass.Lamps);
            _drawnLights.Clear();
            batcher.Begin(null, matrix);
            batcher.SetBlendState(BlendState.Additive);

            for (int i = 0; i < _lightCount; i++)
            {
                ref LightData l = ref _lights[i];
                ref readonly var info = ref Client.Game.UO.Lights.GetLight(l.ID);

                if (info.Texture == null)
                {
                    continue;
                }

                var position = new Vector2(l.DrawX - info.UV.Width * 0.5f, l.DrawY - info.UV.Height * 0.5f);
                batcher.Draw(info.Texture, position, info.UV, LightHue(l, 1f), 0f);
                _drawnLights.Add(new DrawnLight(l.TileX, l.TileY, l.TileZ, l.OnWall, l.IsWindow, l.WorldX, l.WorldY, l.TileZ, info.UV.Width * 0.5f, 1f, l.Ceiling));
            }

            batcher.SetBlendState(null);
            batcher.End();
        }

        private static Vector3 LightHue(in LightData l, float strength) => new Vector3
        (
            l.Color,
            l.Color <= 1 ? ShaderHueTranslator.SHADER_NONE : l.IsHue ? ShaderHueTranslator.SHADER_HUED : ShaderHueTranslator.SHADER_LIGHTS,
            strength
        );

        private void DrawDarkLights(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets)
        {
            GraphicsDevice device = batcher.GraphicsDevice;
            device.Clear(ClearOptions.Target, Color.Black, 0f, 0);

            if (!UseAltLights)
            {
                device.Clear(ClearOptions.Target, new Vector4(AmbientLight(), 1f), 0f, 0);
            }

            if (!DynamicLighting)
            {
                DrawClassicLights(batcher, ref matrix);

                return;
            }

            ShapeLighting shapes = ShapeLighting.Instance;
            float lightHeight = shapes.Settings.ClassicLightHeight;
            float carriedHeight = shapes.Settings.CarriedLightHeight;

            // Item and held effects' lights inside count for windows too, by their own reach and live intensity.
            _effectLights.Clear();
            _world.ParticleItems.AppendLights(_effectLights);

            foreach (LightPoint e in _effectLights)
            {
                if (_lightSources.Count < 4096 && IsUnderCover(ParticleSystem.Tile(e.X), ParticleSystem.Tile(e.Y), (int)MathF.Floor(e.Z)))
                {
                    _lightSources.Add(e);
                }
            }

            _drawnLights.Clear();

            // How strongly each light shines, where from, and the tiles all of them reach.
            var bounds = new LightBounds(_gridCentre);

            // Indoors a light also fills its room: a second pool, wider and dimmer (particle config
            // interiorScale and interiorIntensity, as for effect lights without their own).
            ParticleConfig particles = ParticleLibrary.Instance.Config;
            float interiorScale = particles.InteriorScale;
            float interiorShare = particles.InteriorIntensity;

            for (int i = 0; i < _lightCount; i++)
            {
                ref LightData l = ref _lights[i];
                ref readonly var info = ref Client.Game.UO.Lights.GetLight(l.ID);

                // A window glows by the light reaching it from inside, and not at all when something covers it.
                l.Strength = info.Texture == null ? 0f : 1f;

                if (l.IsWindow && l.Strength > 0f)
                {
                    l.Strength = WindowCovered(l.TileX, l.TileY, l.TileZ) ? 0f : WindowGlowAt(l.TileX, l.TileY, l.TileZ);

                    if (l.Strength < WindowGlow.MIN_GLOW)
                    {
                        l.Strength = 0f;
                    }
                }

                l.OriginX = l.WorldX;
                l.OriginY = l.WorldY;

                if (l.Strength <= 0f)
                {
                    continue;
                }

                if (!l.Carried && !l.IsWindow)
                {
                    _world.Tiles.LightOrigin(l.TileX, l.TileY, l.TileZ + 1, ref l.OriginX, ref l.OriginY, l.OnWall);
                }

                // A window shines out of the building, not into it.
                l.Indoors = !_spreadLight && !l.IsWindow && interiorScale > 0f && interiorShare > 0f && _world.Tiles.HasCover(l.TileX, l.TileY, FloorUnder(l.TileX, l.TileY, l.TileZ));
                bounds.Add(l.OriginX, l.OriginY, info.UV.Width * 0.5f * (l.Indoors ? Math.Max(1f, interiorScale) : 1f));
            }

            AddDynamicBounds(ref bounds);

            if (_drawSky)
            {
                DrawSkyLight(renderTargets, AmbientLight());
            }

            bool occlude = _writeWorldInfo && FillWallTextures(bounds, renderTargets);

            PassTimes.Scope times = PassTimes.Measure(FramePass.Lamps);
            batcher.Begin(null, matrix);
            batcher.SetBlendState(shapes.Settings.World.TrueStrength ? LightBlend : BlendState.Additive);

            if (occlude)
            {
                batcher.SetLightOcclusion(_occlusion);
            }

            for (int i = 0; i < _lightCount; i++)
            {
                ref LightData l = ref _lights[i];

                if (l.Strength <= 0f)
                {
                    continue;
                }

                // Under a floor that is drawn the light needs the per-pixel heights to stay off it.
                if (!occlude && l.Ceiling < _maxZ)
                {
                    continue;
                }

                ref readonly var lightInfo = ref Client.Game.UO.Lights.GetLight(l.ID);

                Vector3 hue = LightHue(l, l.Strength);
                float z = l.TileZ + (l.Carried ? carriedHeight : lightHeight);

                if (occlude)
                {
                    batcher.SetWorldAnchor(WorldAnchor.ForLight(l.OriginX, l.OriginY, z, l.Ceiling, _world.Tiles.HouseFloorUnder(l.TileX, l.TileY, z), l.IsWindow));
                }

                bool shaped = occlude && _occlusion.Shaped;

                // Where the light's ground point is drawn: a wall light's is in front of its wall.
                float ox = l.OriginX - l.WorldX, oy = l.OriginY - l.WorldY;
                var centre = new Vector2(l.DrawX + (ox - oy) * 22f, l.DrawY + (ox + oy) * 22f);

                if (shaped)
                {
                    batcher.DrawWorldLight(lightInfo.Texture, centre, lightInfo.UV, hue);
                }
                else
                {
                    batcher.Draw(
                        lightInfo.Texture,
                        new Vector2(
                            l.DrawX - lightInfo.UV.Width * 0.5f,
                            l.DrawY - lightInfo.UV.Height * 0.5f
                        ),
                        lightInfo.UV,
                        hue,
                        0f
                    );
                }

                if (l.Indoors && shaped)
                {
                    hue.Z = Math.Min(1f, l.Strength * interiorShare);
                    batcher.DrawWorldLight(lightInfo.Texture, centre, lightInfo.UV, hue, interiorScale);
                }
                else if (l.Indoors)
                {
                    int width = (int)MathF.Round(lightInfo.UV.Width * interiorScale);
                    int height = (int)MathF.Round(lightInfo.UV.Height * interiorScale);
                    hue.Z = Math.Min(1f, l.Strength * interiorShare); // over 1 means something else to the shader

                    batcher.Draw(lightInfo.Texture, new Rectangle(l.DrawX - width / 2, l.DrawY - height / 2, width, height), lightInfo.UV, hue, 0f);
                }

                _shapeFeed.Add(new Vector4(l.OriginX, l.OriginY, z, lightInfo.UV.Width * 0.5f));
                _shapeFeedStrength.Add((l.Strength, l.Ceiling));
                _drawnLights.Add(new DrawnLight(l.TileX, l.TileY, l.TileZ, l.OnWall, l.IsWindow, l.OriginX, l.OriginY, z, lightInfo.UV.Width * 0.5f, l.Strength, l.Ceiling));
            }

            batcher.ClearWorldAnchor();

            if (occlude)
            {
                batcher.SetLightOcclusion(null);
            }

            batcher.SetBlendState(null);
            batcher.End();
            times.Dispose();

            DrawDynamicLights(ref matrix, occlude, renderTargets);
        }

        private void AddDynamicBounds(ref LightBounds bounds)
        {
            foreach (LightPoint p in _world.Particles.LightPoints)
            {
                bounds.Add(p.X, p.Y, p.RadiusPixels, LampMaps.Reach(p.RadiusPixels) + 1);
            }
        }

        /// <summary>The light instances built before the world, drawn into the bound light map.</summary>
        private void DrawDynamicLights(ref Matrix matrix, bool occlude, RenderTargets renderTargets)
        {
            ReadOnlySpan<ParticleInstance> lights = _world.Particles.LastLights;

            if (lights.IsEmpty || _particleRenderer == null || ParticleLibrary.Instance.Atlas == null)
            {
                return;
            }

            using PassTimes.Scope times = PassTimes.Measure(FramePass.EffectLights);
            Point offset = ComputeDrawOffset();
            Matrix transform = _particleRenderer.BuildTransform(matrix, offset.X, offset.Y);
            bool pixelSnap = ParticleLibrary.Instance.Config.PixelSnap;

            ReadOnlySpan<LightPoint> points = _world.Particles.LightPoints;

            if (!occlude)
            {
                // Lights under a floor that is drawn need the per-pixel heights to stay off it.
                if (_uncovered.Length < lights.Length)
                {
                    _uncovered = new ParticleInstance[Math.Max(lights.Length, _uncovered.Length * 2)];
                }

                int open = 0;

                for (int i = 0; i < lights.Length; i++)
                {
                    if (i >= points.Length || points[i].Ceiling >= _maxZ)
                    {
                        _uncovered[open++] = lights[i];
                    }
                }

                if (open != 0)
                {
                    _particleRenderer.Draw(ParticleLibrary.Instance.Atlas, _uncovered.AsSpan(0, open), transform, ParticleBlend.Additive, DepthStencilState.None, pixelSnap);
                }

                return;
            }

            if (_dynamicWorlds.Length < points.Length)
            {
                _dynamicWorlds = new LightInstance[Math.Max(points.Length, _dynamicWorlds.Length * 2)];
                _joined = new ParticleInstance[_dynamicWorlds.Length];
            }

            int drawn = 0;
            _lampMaps.Begin(_edgeLightBytes, _edgeHeightBytes, _centreHeightBytes, _openingBytes, (int)_gridCentre.X - LIGHT_GRID / 2, (int)_gridCentre.Y - LIGHT_GRID / 2, LIGHT_GRID, (_occlusion.ShadowFill, _occlusion.ShadowSoftness), Time.Delta);

            for (int i = 0; i < points.Length; i++)
            {
                LightPoint p = points[i];
                Vector2 core = default;
                float reach = p.RadiusPixels;

                // Indoors a light has two pools, one after the other: drawn as one.
                if (_occlusion.Shaped && i + 1 < points.Length && points[i + 1].IsPoolOf(in p) && lights[i + 1].UV.Equals(lights[i].UV))
                {
                    core = new Vector2(points[i + 1].RadiusPixels / p.RadiusPixels, p.Intensity);
                    reach = Math.Max(reach, points[i + 1].RadiusPixels);
                    i++;
                }

                _joined[drawn] = lights[i];
                float x = p.X, y = p.Y;
                _world.Tiles.LightOrigin(ParticleSystem.Tile(p.X), ParticleSystem.Tile(p.Y), p.Z, ref x, ref y);
                // A flame sways where it is drawn from only: what else goes by it (spread light, characters' shadows) stays calm.
                float w = WorldAnchor.LightW(p.Ceiling, _world.Tiles.HouseFloorUnder(ParticleSystem.Tile(p.X), ParticleSystem.Tile(p.Y), p.Z));
                _dynamicWorlds[drawn++] = new LightInstance { World = new Vector4(x + p.Flame.SwayX, y + p.Flame.SwayY, p.Z, w), Flame = new Vector4(p.Flame.Rim, p.Flame.Width), Core = core, Map = _lampMaps.Find(new Vector3(x, y, p.Z), p.Flame.Width, p.Flame.Sways, reach, _gridCentre) };
            }

            _particleRenderer.SetOcclusion(_gridCentre, LIGHT_GRID, _occlusion);

            if (_lampMaps.TryMake(_gridCentre, _floorUnder ??= FloorUnder, out LampMapPage.Square square))
            {
                // For the next frame.
                _particleRenderer.DrawLampMap(square, renderTargets.LightRenderTarget);
            }

            _particleRenderer.DrawOccludedLights(ParticleLibrary.Instance.Atlas, _joined.AsSpan(0, drawn), _dynamicWorlds.AsSpan(0, drawn), transform, pixelSnap);
            _particleRenderer.SetOcclusion(_gridCentre, LIGHT_GRID, null);
        }

        /// <summary>
        /// Writes the walls of the tiles the lights reach into the wall-grid textures (none when walls
        /// do not stop light) and sets what lights are drawn against. False when no light falls
        /// inside the grid (nothing to stop).
        /// </summary>
        private bool FillWallTextures(in LightBounds bounds, RenderTargets renderTargets)
        {
            using PassTimes.Scope times = PassTimes.Measure(FramePass.LightPrepare);

            if (bounds.IsEmpty)
            {
                return false;
            }

            if (_edgeLightTexture == null || _edgeLightTexture.IsDisposed)
            {
                GraphicsDevice device = Client.Game.GraphicsDevice;
                _edgeLightTexture = new Texture2D(device, LIGHT_GRID, LIGHT_GRID, false, SurfaceFormat.Color);
                _edgeHeightTexture = new Texture2D(device, LIGHT_GRID, LIGHT_GRID, false, SurfaceFormat.Color);
                _centreHeightTexture = new Texture2D(device, LIGHT_GRID, LIGHT_GRID, false, SurfaceFormat.Color);
                _openingTexture = new Texture2D(device, LIGHT_GRID, LIGHT_GRID, false, SurfaceFormat.Color);
            }

            bool walls = WallsStopLightSetting;

            _world.Tiles.FillTextures(
                bounds.OriginX,
                bounds.OriginY,
                LIGHT_GRID,
                _edgeLightBytes,
                _edgeHeightBytes,
                _centreHeightBytes,
                _openingBytes,
                walls ? bounds.MinX : int.MaxValue,
                walls ? bounds.MinY : int.MaxValue,
                bounds.MaxX,
                bounds.MaxY,
                _maxZ >= sbyte.MaxValue ? int.MaxValue : Math.Max(_maxZ, sbyte.MinValue)
            );

            _edgeLightTexture.SetData(_edgeLightBytes);
            _edgeHeightTexture.SetData(_edgeHeightBytes);
            _centreHeightTexture.SetData(_centreHeightBytes);
            _openingTexture.SetData(_openingBytes);

            WorldLightSettings world = ShapeLighting.Instance.Settings.World;
            _occlusion.WorldInfo = renderTargets.WorldInfoRenderTarget;
            _occlusion.WorldNormals = renderTargets.WorldNormalRenderTarget;
            _occlusion.EdgeLights = _edgeLightTexture;
            _occlusion.EdgeHeights = _edgeHeightTexture;
            _occlusion.CentreHeights = _centreHeightTexture;
            _occlusion.Openings = _openingTexture;
            _occlusion.Wet = _gleam ? renderTargets.WetRenderTarget : null;
            _occlusion.ShadowFill = _spreadLight ? 0f : ShadowFill; // spread light is what gets behind things
            _occlusion.ShadowSoftness = ShadowSoftness;
            _occlusion.Shaped = _shapeLights;
            _occlusion.Shape = new Vector3(Math.Clamp(world.Wrap, 0f, 1f), Math.Clamp(world.Darkest, 0f, 1f), Math.Max(1f, world.Brightest));

            return true;
        }

        private void DisposeLightMap()
        {
            _edgeLightTexture?.Dispose();
            _edgeLightTexture = null;
            _edgeHeightTexture?.Dispose();
            _edgeHeightTexture = null;
            _centreHeightTexture?.Dispose();
            _centreHeightTexture = null;
            _openingTexture?.Dispose();
            _openingTexture = null;
            DisposeWorldLight();
        }

        /// <summary>The top of the floor under tile (x, y) at z, or z when there is none: indoors is judged from there.</summary>
        private int FloorUnder(int x, int y, int z)
        {
            float ground = _world.ParticleTerrain.GetGroundZ(x, y, z);

            return ground > ParticleTerrainConstants.NO_GROUND + 1f ? (int)MathF.Floor(ground) : z;
        }

        /// <summary>Share of a light reaching a shaded sprite's tile (shape lighting), walls in between.</summary>
        private float ShapeTransmission(Vector3 light, Vector3 sprite)
        {
            if (!WallsStopLightSetting || _world?.Map == null)
            {
                return 1f;
            }

            float through = _world.Tiles.Transmission(light.X, light.Y, light.Z, sprite.X, sprite.Y, sprite.Z + SPRITE_HEIGHT);

            // Shaded like the light map around it: a little light gets behind walls.
            return ShadowFill + (1f - ShadowFill) * through;
        }

        /// <summary>Share of a light inside reaching a window (on tile x, y at z), walls in between.</summary>
        private float WindowTransmission(in LightPoint source, int x, int y, int z)
        {
            if (!WallsStopLightSetting)
            {
                return 1f;
            }

            return _world.Tiles.TransmissionToWindow(source.X, source.Y, source.Z + WINDOW_HEIGHT, x, y, z + WINDOW_HEIGHT);
        }

        /// <summary>The tiles the lights reach, within the wall grid around the player.</summary>
        private struct LightBounds
        {
            public readonly int OriginX, OriginY;
            public int MinX, MinY, MaxX, MaxY;

            public LightBounds(Vector2 gridCentre)
            {
                OriginX = (int)gridCentre.X - LIGHT_GRID / 2;
                OriginY = (int)gridCentre.Y - LIGHT_GRID / 2;
                MinX = MinY = int.MaxValue;
                MaxX = MaxY = int.MinValue;
            }

            public readonly bool IsEmpty => MinX > MaxX || MinY > MaxY;

            /// <summary>A light at world (x, y) whose sprite reaches <paramref name="radiusPixels"/> on screen.</summary>
            /// <param name="least">The fewest tiles to take in on each side.</param>
            public void Add(float x, float y, float radiusPixels, int least = 0)
            {
                // A tile step moves 22 pixels across or down the screen.
                int reach = Math.Max(least, (int)MathF.Ceiling(radiusPixels / 22f) + REACH_MARGIN);
                int cx = (int)MathF.Round(x), cy = (int)MathF.Round(y);

                int minX = Math.Max(cx - reach, OriginX);
                int minY = Math.Max(cy - reach, OriginY);
                int maxX = Math.Min(cx + reach, OriginX + LIGHT_GRID - 1);
                int maxY = Math.Min(cy + reach, OriginY + LIGHT_GRID - 1);

                if (minX > maxX || minY > maxY)
                {
                    return;
                }

                MinX = Math.Min(MinX, minX);
                MinY = Math.Min(MinY, minY);
                MaxX = Math.Max(MaxX, maxX);
                MaxY = Math.Max(MaxY, maxY);
            }
        }
    }
}
