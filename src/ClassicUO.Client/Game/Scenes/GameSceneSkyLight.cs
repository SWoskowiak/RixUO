// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.Lighting;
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
    // The light that comes from no lamp, drawn over the whole view before the lamps: the sky (less
    // indoors, coming in through doors and windows), the sun or moon (stopped by what stands in its
    // way) and lamp light carried round corners. What of it is on: "world" in shape-lighting.json.
    internal partial class GameScene
    {
        private WorldLightRenderer _worldLight;
        private SunShadows _sunShadows;
        private LightVolume _lightVolume;
        private LightVolume.Job _volume;
        private Texture2D _volumeTexture, _linkTexture;
        private readonly List<LightVolume.Source> _lightSpread = new List<LightVolume.Source>();

        // This frame's, from the settings and what the device can do.
        private bool _shapeLights, _drawSky, _spreadLight, _compose;
        private float _relief;

        // How far clouds have gathered (WeatherCover's steps), following the weather over a few seconds.
        // Rain apart: snow softens shadows as rain does, but leaves the light as bright as it was.
        private float _weatherCover, _rainCover;
        private uint _weatherCoverAt;

        // The lost lands' corner of the first two maps holds every dungeon.
        private const int DUNGEONS_X = 5120, DUNGEONS_Y = 2304;

        private void CreateWorldLight()
        {
            try
            {
                _worldLight = new WorldLightRenderer(Client.Game.GraphicsDevice);
            }
            catch (Exception ex)
            {
                Log.Warn($"world lighting unavailable: {ex.Message}");
            }

            _sunShadows = new SunShadows(_world);
            _lightVolume = new LightVolume(_world.Tiles);
            _world.Tiles.Touched = _lightVolume.Touch;
        }

        private void DisposeWorldLight()
        {
            _world.Tiles.Touched = null;
            _worldLight?.Dispose();
            _worldLight = null;
            _volumeTexture?.Dispose();
            _volumeTexture = null;
            _linkTexture?.Dispose();
            _linkTexture = null;
            _volume = null;
        }

        /// <summary>Whether buildings and trees cast shadows from the sun and moon: the Shadows option, and shape-lighting.json.</summary>
        private static bool SkyCastsShadows(WorldLightSettings s) => s.SunShadows && (ProfileManager.CurrentProfile?.ShadowsEnabled ?? true);

        /// <summary>Decides what of the world lighting is drawn this frame; <paramref name="allowed"/> is false for the dead's grey world.</summary>
        private void PrepareWorldLight(RenderTargets renderTargets, bool allowed)
        {
            WorldLightSettings s = ShapeLighting.Instance.Settings.World;
            bool on = allowed && DynamicLighting && s.Enabled && _worldLight != null && _worldLight.IsAvailable
                && renderTargets.WorldInfoRenderTarget != null && renderTargets.WorldNormalRenderTarget != null;

            _shapeLights = on && s.Shading;
            _relief = on && s.ArtNormals ? Math.Clamp(s.Relief, 0f, 2f) : 0f;
            _spreadLight = on && s.Spread;
            _drawSky = on && (s.Spread || s.SunShadows || s.Moonlight || s.WeatherLight);

            uint now = Time.Ticks;
            float passed = (now - _weatherCoverAt) / 1000f;
            WeatherCover weather = _world.CurrentWeatherCover(out bool snow);
            _weatherCover = SkyAmbient.Ease(_weatherCover, weather, passed);
            _rainCover = SkyAmbient.Ease(_rainCover, snow ? WeatherCover.None : weather, passed);
            _weatherCoverAt = now;
            renderTargets.WantHighRange = on && s.HighRange;
            _compose = on && (_drawSky || renderTargets.IsHighRange);
        }

        /// <summary>
        /// Gives the batcher the sun's shadow map, as last drawn, for the shadows of characters to end
        /// at. How much of the sun is out, 0..1, or null when buildings cast no shadows.
        /// </summary>
        private float? PrepareSunShade(UltimaBatcher2D batcher)
        {
            WorldLightSettings s = ShapeLighting.Instance.Settings.World;

            if (!_drawSky || !SkyCastsShadows(s) || IsUnderground)
            {
                batcher.SetSunShade(null, default, Vector2.Zero, 0f);

                return null;
            }

            // The moon's map, by night, is no use to the sun's shadows.
            float sunlight = Math.Max(0f, Daylight() * 2f - 1f);
            bool drawn = sunlight > 0f && _sunShadows.IsDrawn;
            batcher.SetSunShade(drawn ? _worldLight.SunMap : null, _sunShadows.View, new Vector2(_world.Player.X, _world.Player.Y), SkyAmbient.ShadowSoftness(s, _weatherCover));

            return sunlight;
        }

        private bool IsUnderground => _world.MapIndex <= 1 && _world.Player.X >= DUNGEONS_X && _world.Player.Y < DUNGEONS_Y;

        /// <summary>
        /// Draws the light of the sky, the sun and rooms into the bound light map, in place of one flat
        /// <paramref name="ambient"/> (1 = full day). False when it could not be drawn.
        /// </summary>
        private bool DrawSkyLight(RenderTargets renderTargets, Vector3 ambient)
        {
            WorldLightSettings s = ShapeLighting.Instance.Settings.World;
            Profile profile = ProfileManager.CurrentProfile;
            float daylight = Daylight();
            bool underground = IsUnderground;

            // Halfway through dusk the sun has gone and the moon is not yet out: neither casts.
            bool moon = daylight < 0.5f;
            float share = !SkyCastsShadows(s) || underground ? 0f
                : moon ? s.MoonShare * (1f - daylight * 2f)
                : s.SunShare * (daylight * 2f - 1f);
            share *= 1f - SkyAmbient.ShadowCut(s, _weatherCover);
            Vector3 toward = SunShadows.Toward(profile.FixedHour, moon);

            var light = new SkyLight
            {
                WorldInfo = renderTargets.WorldInfoRenderTarget,
                WorldNormals = renderTargets.WorldNormalRenderTarget,
                Ambient = ambient,
                SunShare = Math.Clamp(share, 0f, 0.9f),
                SunColour = moon ? new Vector3(0.85f, 0.95f, 1.15f) : Vector3.Lerp(new Vector3(1.12f, 0.94f, 0.72f), Vector3.One, Math.Clamp((toward.Z - 0.45f) / 0.25f, 0f, 1f)),
                SunDirection = SunShadows.OnScreen(toward),
                SunShape = new Vector3(0.3f, 0.15f, 1.25f),
                SunSoftness = SkyAmbient.ShadowSoftness(s, _weatherCover),
                IndoorSky = 1f
            };

            if (light.SunShare > 0.005f)
            {
                UpdateSunShadows(renderTargets, toward);
                light.SunMap = _worldLight.SunMap;
                light.View = _sunShadows.View;
            }

            if (s.Spread)
            {
                UpdateLightVolume(s);
                light.IndoorSky = underground ? 1f : Math.Clamp(MathHelper.Lerp(s.IndoorNight, s.IndoorDay, daylight), 0f, 1f);
                light.Bounce = Math.Max(0f, s.Bounce);
                light.BounceIndoor = Math.Max(0f, s.BounceIndoor);

                if (_volume != null)
                {
                    light.Volume = _volumeTexture;
                    light.Links = _linkTexture;
                    light.VolumeOffset = _gridCentre - new Vector2(_volume.OriginX, _volume.OriginY);
                    light.VolumeSize = LightVolume.SIZE;
                    light.VolumeLevels = LightVolume.LEVELS;
                    light.VolumeBase = _volume.Base;
                    light.LevelHeight = LightVolume.LEVEL_HEIGHT;
                }
            }

            return _worldLight.DrawSky(light);
        }

        private void UpdateSunShadows(RenderTargets renderTargets, Vector3 toward)
        {
            Point a = Camera.ScreenToWorld(Point.Zero);
            Point b = Camera.ScreenToWorld(new Point(Camera.Bounds.Width, Camera.Bounds.Height));
            float reach = new Vector2(b.X - a.X, b.Y - a.Y).Length() * 0.5f / 31.1f;

            // The shadow map is a target of its own, so the light map is bound again after it.
            if (_sunShadows.Update(_worldLight, toward, _gridCentre, _world.Player.Z, reach))
            {
                Client.Game.GraphicsDevice.SetRenderTarget(renderTargets.LightRenderTarget);
            }
        }

        private void UpdateLightVolume(WorldLightSettings settings)
        {
            _lightSpread.Clear();

            for (int i = 0; i < _lightCount && _lightPass == LightPass.Dark; i++)
            {
                ref LightData l = ref _lights[i];

                // A window passes on the light inside, which spreads through it by itself.
                if (l.Strength <= 0f || l.IsWindow)
                {
                    continue;
                }

                Vector3 colour = l.IsHue || l.Color <= 1 ? Vector3.One : LightColors.Tint(l.Color - 1);
                AddSpread(l.OriginX, l.OriginY, l.TileZ + 4f, colour * l.Strength, Client.Game.UO.Lights.GetLight(l.ID).UV.Width * 0.5f);
            }

            ReadOnlySpan<ParticleInstance> effects = _world.Particles.LastLights;
            ReadOnlySpan<LightPoint> points = _world.Particles.LightPoints;

            for (int i = 0; i < points.Length && i < effects.Length; i++)
            {
                LightPoint p = points[i];
                float x = p.X, y = p.Y;
                _world.Tiles.LightOrigin(ParticleSystem.Tile(p.X), ParticleSystem.Tile(p.Y), p.Z, ref x, ref y);
                AddSpread(x, y, p.Z, effects[i].Color.ToVector3() * Math.Min(1f, p.Intensity), p.RadiusPixels);
            }

            int px = _world.Player.X, py = _world.Player.Y, pz = _world.Player.Z;
            float house = _world.Tiles.HouseFloorUnder(px, py, pz + 1);
            int? floor = null;

            if (house > sbyte.MinValue)
            {
                floor = (int)house;
            }
            else if (_volume == null || Math.Abs(pz - (_volume.Base + LightVolume.LEVELS_BELOW * LightVolume.LEVEL_HEIGHT)) > 20)
            {
                floor = (int)MathF.Round(pz / 10f) * 10;
            }

            if (!_lightVolume.Update(px, py, floor, _lightSpread, settings.Carry, out LightVolume.Job result))
            {
                return;
            }

            if (_volumeTexture == null || _volumeTexture.IsDisposed)
            {
                GraphicsDevice device = Client.Game.GraphicsDevice;
                _volumeTexture = new Texture2D(device, LightVolume.SIZE, LightVolume.SIZE * LightVolume.LEVELS, false, SurfaceFormat.Color);
                _linkTexture = new Texture2D(device, LightVolume.SIZE, LightVolume.SIZE * LightVolume.LEVELS, false, SurfaceFormat.Color);
            }

            _volume = result;
            _volumeTexture.SetData(result.Values);
            _linkTexture.SetData(result.Links);
        }

        /// <summary>A light carried on through the tiles: the wider its sprite, the more of it there is to carry.</summary>
        private void AddSpread(float x, float y, float z, Vector3 colour, float radiusPixels)
        {
            colour *= Math.Clamp(radiusPixels / 176f, 0f, 1f);
            _lightSpread.Add(new LightVolume.Source((int)MathF.Round(x), (int)MathF.Round(y), z, new System.Numerics.Vector3(colour.X, colour.Y, colour.Z)));
        }
    }
}
