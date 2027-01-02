// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Lighting;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Game.Water;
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
        private WaterView _water;
        private bool _waterMoves;
        private bool _shapeLights, _drawSky, _spreadLight, _compose;
        private float _relief;

        // What the rain has wet: whether that is drawn this frame, and whether the light map holds its gleam.
        private readonly Color[] _wetTable = new Color[WorldLightRenderer.MATERIALS * WorldLightRenderer.AREAS];
        private bool _drawWet, _gleam;

        // What is mirrored in the water on the ground, null for nothing.
        private MirrorLight? _mirror;

        // So far up the screen stands what is mirrored in a place, in the art's pixels: further up it has faded out (WorldLight.fx MIRROR_LAST).
        private const int MIRRORS_UP = 340;

        // That is rounded up to so many pixels of the screen, for the world's targets not to be made anew at every step of the zoom, and
        // kept for so long (milliseconds) after the last time anything was mirrored, for that not to happen over and over at the edge of rain.
        private const int HEADROOM_STEP = 128;
        private const uint HEADROOM_STAYS = 20_000;
        private uint _mirroredAt;

        /// <summary>
        /// While the ground mirrors things, the world is drawn as far over the top of the view as they reach, lit and all. So a street by the
        /// top of the screen mirrors what it does further down.
        /// </summary>
        private void UpdateHeadroom()
        {
            bool mirrors = _mirroredAt != 0 && Time.Ticks - _mirroredAt < HEADROOM_STAYS;
            Camera.Headroom = mirrors ? (int)MathF.Ceiling(MIRRORS_UP / Camera.Zoom / HEADROOM_STEP) * HEADROOM_STEP : 0;
        }

        // The snow and wet that lie, in each area of the weather around, and the map of where those are.
        private readonly SettledWeather _settled = new SettledWeather();
        private readonly Color[] _shares = new Color[WeatherBlend.MAP_SIZE * WeatherBlend.MAP_SIZE];
        private Texture2D _shareMap;
        private (int layout, Point corner) _shareMapOf;

        // Whether snow is drawn this frame, and the fires it melts around.
        private readonly Vector4[] _warm = new Vector4[WorldLightRenderer.WARM_PLACES];
        private readonly List<Vector4> _fires = new List<Vector4>();
        private float _sinceFires;
        private bool _drawSnow;

        // The street lamps in view it lies on.
        private readonly SnowCaps _snowCaps = new SnowCaps();

        private const ushort LAMP_FIRST = 0x0B20, LAMP_LAST = 0x0B25;

        // Their roofs, a lit and an unlit one each.
        private static readonly LampRoof[] _lampRoofs = { new LampRoof(-0.5f, 65f, 9.5f, 9f, 9f), new LampRoof(0.5f, 65f, 8.5f, 4f, 8f), new LampRoof(0.5f, 68f, 8.5f, 8f, 8f) };

        /// <summary>Lets snow lie on <paramref name="obj"/>, which is being drawn, where it is a street lamp.</summary>
        private void AddSnowCap(GameObject obj)
        {
            if (obj.Graphic is >= LAMP_FIRST and <= LAMP_LAST && _settled.SnowLies && obj is not Mobile)
            {
                _snowCaps.Add(new Vector3(obj.X, obj.Y, obj.Z), in _lampRoofs[(obj.Graphic - LAMP_FIRST) / 2]);
            }
        }

        // Where they are being looked for, a few rows of tiles at a time, and the row that is next.
        private Point _firesAround;
        private int _fireRow = FIRE_ROWS, _firesOn = -1;

        // The doorways kept clear of it, and where the odd doors, by serial, stood when they were last seen shut.
        private readonly DoorMap _doors = new DoorMap();
        private readonly HashSet<Doorway> _doorways = new HashSet<Doorway>();
        private Dictionary<uint, Doorway> _shutAt = new Dictionary<uint, Doorway>(), _shutAtBefore = new Dictionary<uint, Doorway>();
        private Texture2D _doorMap;

        // How often fires and doors are looked for, in seconds, and how far from the player, in tiles.
        private const float FIRES_EVERY = 0.5f;
        private const int FIRES_WITHIN = 28, FIRE_ROWS = FIRES_WITHIN * 2 + 1;

        // How far clouds have gathered (WeatherCover's steps), following the weather over a few seconds.
        // Rain apart: snow softens shadows as rain does, but leaves the light as bright as it was.
        private float _weatherCover, _rainCover;
        private uint _weatherCoverAt;

        private void CreateWorldLight()
        {
            _worldLight = WorldRenderers.Light;
            _water = new WaterView(_world);
            _sunShadows = new SunShadows(_world);
            _lightVolume = new LightVolume(_world.Tiles);
            _world.Tiles.Touched = _lightVolume.Touch;
        }

        private void DisposeWorldLight()
        {
            _world.Tiles.Touched = null;
            _worldLight = null;
            _water?.Dispose();
            _water = null;
            _volumeTexture?.Dispose();
            _volumeTexture = null;
            _linkTexture?.Dispose();
            _linkTexture = null;
            _shareMap?.Dispose();
            _shareMap = null;
            _snowMaps.Dispose();
            _doorMap?.Dispose();
            _doorMap = null;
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

            _drawWet = _gleam = _drawSnow = false;
            _mirror = null;

            uint now = Time.Ticks;
            float passed = (now - _weatherCoverAt) / 1000f;
            _weatherCover = SkyAmbient.Ease(_weatherCover, _world.WeatherBlend.Clouds(out float rain), passed);
            _rainCover = SkyAmbient.Ease(_rainCover, rain, passed);
            _weatherCoverAt = now;
            renderTargets.WantHighRange = on && s.HighRange;
            _compose = on && (_drawSky || renderTargets.IsHighRange);
            _waterMoves = on && _drawSky && ProfileManager.CurrentProfile.MovingWater;
            _water.Update(Client.Game.GraphicsDevice, _waterMoves, ViewReach());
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

        /// <summary>Whether snow settles at all: the option, and shape-lighting.json.</summary>
        private static bool SnowSettles => ShapeLighting.Instance.Settings.World.SnowSettles && (ProfileManager.CurrentProfile?.SnowSettles ?? true);

        /// <summary>
        /// Lets snow settle or melt and things get wet or dry, and looks for the fires it melts around and the doors it is cleared from. Where
        /// you arrive (you log in, recall, take a gate) or an area comes near, it is as the weather has left it so
        /// far, if that is the biomes': deep in snow it has snowed for a while, or still wet after rain.
        /// </summary>
        private void UpdateSettled()
        {
            _settled.Update(_world.WeatherBlend, _world.MapIndex, _world.Player.X, _world.Player.Y, DateTime.UtcNow, SnowSettles, Time.Delta, MaterialLibrary.Instance.Rules);
            _sinceFires += Time.Delta;

            if (_settled.SnowLies)
            {
                AddNewDoors();
            }

            if (!_settled.SnowLies || _world.Map == null)
            {
                _firesOn = -1;

                return;
            }

            // Where you arrive, or when it has just begun to snow, all at once.
            int px = _world.Player.X, py = _world.Player.Y;
            bool anew = _firesOn != _world.MapIndex || Math.Max(Math.Abs(px - _firesAround.X), Math.Abs(py - _firesAround.Y)) > FIRES_WITHIN / 2;
            int until = anew ? FIRE_ROWS : Math.Min(FIRE_ROWS, (int)(_sinceFires / FIRES_EVERY * FIRE_ROWS));

            if (anew || _fireRow == FIRE_ROWS)
            {
                if (!anew && _sinceFires < FIRES_EVERY)
                {
                    return;
                }

                (_firesAround, _firesOn, _fireRow, _sinceFires) = (new Point(px, py), _world.MapIndex, 0, 0f);
                _fires.Clear();
                _doorways.Clear();
                (_shutAt, _shutAtBefore) = (_shutAtBefore, _shutAt);
                _shutAt.Clear();
                until = anew ? FIRE_ROWS : 1;
            }

            for (; _fireRow < until; _fireRow++)
            {
                int y = _firesAround.Y - FIRES_WITHIN + _fireRow;

                for (int x = _firesAround.X - FIRES_WITHIN; x <= _firesAround.X + FIRES_WITHIN; x++)
                {
                    for (GameObject o = _world.Map.GetTile(x, y, false); o != null; o = o.TNext)
                    {
                        if (o is Static or Multi or Item { OnGround: true } or GameEffect && !o.IsDestroyed)
                        {
                            ref readonly StaticMaterial kind = ref MaterialLibrary.Instance.Static(o.Graphic);
                            Vector4 fire = kind.Warmth > 0f ? SnowFires.WarmFrom(_world.Tiles, x, y, o.Z, kind.Warmth, kind.WarmsAbove) : default;

                            if (fire.W != 0f)
                            {
                                _fires.Add(fire);
                            }
                        }

                        if (FindDoorway(o, x, y, out Doorway doorway))
                        {
                            _doorways.Add(doorway);
                            _doors.Add(in doorway);
                        }
                    }
                }
            }

            if (_fireRow < FIRE_ROWS)
            {
                return;
            }

            _settled.Fires.SetFires(_fires);

            // Further away the server has not told of all there are.
            _doors.Keep(_doorways, _firesAround.X, _firesAround.Y, _world.ClientViewRange - 2);
        }

        /// <summary>Clears the steps of doors in the very frame they come into view, not when next looked for: that would be seen.</summary>
        private void AddNewDoors()
        {
            _doors.Enter(_world.MapIndex);

            foreach (Item item in _world.Items.Values)
            {
                if (item.OnGround && !item.IsMulti && !item.IsDestroyed && DoorMap.TryFind(item.Graphic, item.X, item.Y, item.Z, out Doorway doorway))
                {
                    _doors.Add(in doorway);

                    // Or the search under way, if it has been past there, would take it for gone.
                    _doorways.Add(doorway);
                }
            }
        }

        private bool FindDoorway(GameObject o, int x, int y, out Doorway doorway)
        {
            doorway = default;

            if (o.IsDestroyed || !(o is Static or Multi { IsPlaced: true } or Item { OnGround: true, IsMulti: false }))
            {
                return false;
            }

            if (DoorMap.TryFind(o.Graphic, x, y, o.Z, out doorway))
            {
                return true;
            }

            StaticTiles[] all = Client.Game.UO.FileManager.TileData.StaticData;

            if (o.Graphic >= all.Length || !DoorMap.IsOtherDoor(o.Graphic, in all[o.Graphic]))
            {
                return false;
            }

            // How these swing is not known: they are shut while in line with the wall.
            WallEdge edge = MaterialLibrary.Instance.Static(o.Graphic).Edge;
            uint serial = (o as Item)?.Serial ?? 0;

            if (edge is WallEdge.South or WallEdge.East && _world.Tiles.IsInLine(x, y, o.Z, all[o.Graphic].Height, edge))
            {
                doorway = new Doorway(x, y, o.Z, edge == WallEdge.South);
            }
            else if (serial == 0 || !_shutAtBefore.TryGetValue(serial, out doorway))
            {
                return false;
            }

            if (serial != 0)
            {
                _shutAt[serial] = doorway;
            }

            return true;
        }

        /// <summary>Tells the renderer which steps before doors are kept clear of snow.</summary>
        private void PrepareDoors(ref SkyLight light)
        {
            bool changed = _doors.Update(_world.Player.X, _world.Player.Y);

            if (_doors.IsEmpty)
            {
                return;
            }

            if (changed || _doorMap == null)
            {
                _doorMap ??= new Texture2D(Client.Game.GraphicsDevice, DoorMap.SIZE, DoorMap.SIZE * DoorMap.LAYERS, false, SurfaceFormat.Color);
                _doorMap.SetData(_doors.Tiles);
            }

            light.Doors = _doorMap;
            light.DoorOffset = _gridCentre + new Vector2(0.5f - _doors.Corner.X, 0.5f - _doors.Corner.Y);
        }

        // How thick mist lies over swamps by night.
        private const float SWAMP_MIST = 0.9f;

        /// <summary>What moves the water in view this frame, or null.</summary>
        private WaterLight? PrepareWater()
        {
            float storm = Math.Clamp(_rainCover - (float)WeatherCover.Light, 0f, 1f);

            return _writeWorldInfo
                ? _water.Prepare(Client.Game.GraphicsDevice, _gridCentre, PixelOrigin(), 1f / Camera.Zoom, IsUnderground ? 0f : storm, IsUnderground ? 0f : SWAMP_MIST * (1f - Daylight()), _waterMoves && WorldAnchors.FountainsInView)
                : null;
        }

        // Where the corner of the world's targets is on the endless map of art pixels (SkyLight.PixelOrigin).
        private Vector2 PixelOrigin()
        {
            Matrix toArt = Matrix.Invert(Camera.DrawTransformMatrix);
            Point offset = ComputeDrawOffset();

            return new Vector2(toArt.M41 + offset.X, toArt.M42 + offset.Y);
        }

        private readonly CutFade _cutFade = new CutFade();
        private uint _cutFadeAt;

        /// <summary>
        /// Before the world: when other floors and roofs are hidden than in the last frame, keeps the picture of that, still
        /// there to fade out over the ones to come.
        /// </summary>
        private void PrepareCutFade(RenderTargets renderTargets)
        {
            bool can = ProfileManager.CurrentProfile.UseObjectsFading && WorldRenderers.CutFade != null
                && _compose && _writeWorldInfo && _lightPass != LightPass.None;
            uint now = Time.Ticks;

            _cutFade.Begin
            (
                new CutFade.Cut(_maxZ, _maxGroundZ, _noDrawRoofs),
                new CutFade.Place(PixelOrigin(), Matrix.Invert(Camera.ViewTransformMatrix).M11, _world.MapIndex),
                new Vector2(renderTargets.WorldRenderTarget.Width, renderTargets.WorldRenderTarget.Height),
                (now - _cutFadeAt) / 1000f,
                can
            );
            _cutFadeAt = now;

            if (_cutFade.Keeps && !renderTargets.KeepShown(Client.Game.GraphicsDevice, WorldRenderers.CutFade, _cutFade.KeepView, _cutFade.WasFading, _shownPeople))
            {
                _cutFade.Drop();
            }
        }

        // Who is in the picture last shown, for the next to fade out of it without them (CutFadeRenderer.Keep).
        private readonly Vector4[] _shownPeople = new Vector4[Renderer.Lighting.CutFadeRenderer.PEOPLE];

        /// <summary>After a frame: notes where the player is in it, and some of the others near.</summary>
        private void NotePeople()
        {
            Array.Clear(_shownPeople);

            if (!_cutFade.AtOnce)
            {
                return;
            }

            _shownPeople[0] = Feet(_world.Player);
            int count = 1;

            foreach (Mobile mobile in _world.Mobiles.Values)
            {
                if (count == _shownPeople.Length)
                {
                    break;
                }

                if (mobile != _world.Player && mobile.Distance <= NEAR_PEOPLE)
                {
                    _shownPeople[count++] = Feet(mobile);
                }
            }
        }

        // Tiles away.
        private const int NEAR_PEOPLE = 12;

        private Vector4 Feet(Mobile mobile)
        {
            WorldAnchor at = WorldAnchors.For(mobile, 0f, 0f);

            return new Vector4(at.X - _gridCentre.X, at.Y - _gridCentre.Y, at.Z, 1f);
        }

        // How many tiles away the corners of the view are.
        internal int ViewReach()
        {
            Point a = Camera.ScreenToWorld(new Point(0, -Camera.Headroom));
            Point b = Camera.ScreenToWorld(new Point(Camera.Bounds.Width, Camera.Bounds.Height + Camera.Headroom));

            return (Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y)) / 88;
        }

        // How far over the ground (in tiles down the screen) roofs and treetops in view may stand on tiles out of it,
        // and how far the line between two areas wanders (WorldLight.fx WANDER).
        private const int PAST_VIEW = 16;

        /// <summary>Tells the renderer where which weather is. The areas in view, a bit for each.</summary>
        private int PrepareShares(ref SkyLight light)
        {
            WeatherBlend blend = _world.WeatherBlend;
            Point player = new Point(_world.Player.X, _world.Player.Y);
            int seen = blend.Within(player.X, player.Y, ViewReach() + PAST_VIEW);
            light.Area = System.Numerics.BitOperations.TrailingZeroCount(seen);

            if (System.Numerics.BitOperations.IsPow2(seen))
            {
                return seen;
            }

            Point corner = WeatherBlend.MapCorner(player.X, player.Y);

            if (_shareMap == null || _shareMapOf != (blend.Layout, corner))
            {
                _shareMap ??= new Texture2D(Client.Game.GraphicsDevice, WeatherBlend.MAP_SIZE, WeatherBlend.MAP_SIZE, false, SurfaceFormat.Color);
                blend.Fill(_shares, corner);
                _shareMap.SetData(_shares);
                _shareMapOf = (blend.Layout, corner);
            }

            light.Shares = _shareMap;
            light.ShareOffset = _gridCentre + new Vector2(0.5f - corner.X, 0.5f - corner.Y);

            return seen;
        }

        private readonly SnowMaps _snowMaps = new SnowMaps();

        // How far the snow has rounded off the mountains, by how deep it lies where the player is. None where it is not drawn.
        private void RoundPeaks()
        {
            Profile profile = ProfileManager.CurrentProfile;

            SnowRounding.Amount = _writeWorldInfo && _drawSky && SnowSettles && !IsUnderground
                ? SnowRounding.AmountFor(_settled.SnowHere(_world.WeatherBlend, profile.SnowLightBuildup / 100f, profile.SnowHeavyBuildup / 100f))
                : 0f;
        }

        /// <summary>People get snow and rain on them where the world does, and as much by the same options.</summary>
        private void WeatherPeople()
        {
            Profile profile = ProfileManager.CurrentProfile;
            bool on = _writeWorldInfo && _drawSky && !IsUnderground;
            bool snow = on && SnowSettles, wet = on && ShapeLighting.Instance.Settings.World.WetSurfaces && profile.WetSurfaces;

            BodyWeather.Begin(snow || wet ? _world : null, _settled, snow ? profile.SnowLightBuildup / 100f : 0f, snow ? profile.SnowHeavyBuildup / 100f : 0f, wet);
            _world.Footsteps.Begin(_settled, snow && _settled.SnowLies, wet);
        }

        /// <summary>Tells the renderer where roads are that people walk the snow thin on, and how the land and its mountains lie.</summary>
        private void PrepareRoads(ref SkyLight light)
        {
            _snowMaps.Update(Client.Game.GraphicsDevice, _world);
            light.Lands = _snowMaps.Lands;
            light.Rocks = _snowMaps.Rocks;
            light.Joints = _snowMaps.Joints;
            light.RockClimb = MaterialLibrary.Instance.Rules.MountainClimb;
            light.Roads = _snowMaps.Roads;
            light.RoadOffset = _gridCentre + new Vector2(0.5f - _snowMaps.Corner.X, 0.5f - _snowMaps.Corner.Y);
        }

        /// <summary>Blood goes onto the world before any light does.</summary>
        private void DrawStains(RenderTargets renderTargets)
        {
            if (!_writeWorldInfo || _worldLight == null || _world.Blood.Stains.IsEmpty)
            {
                return;
            }

            renderTargets.WorldOnly(Client.Game.GraphicsDevice);
            _worldLight.DrawStains
            (
                new SkyLight { WorldInfo = renderTargets.WorldInfoRenderTarget, WorldNormals = renderTargets.WorldNormalRenderTarget, GridCentre = _gridCentre, Scale = 1f / Camera.Zoom, PixelOrigin = PixelOrigin() },
                _world.Blood.Stains
            );
        }

        private bool IsUnderground => BiomeWeather.IsUnderground(_world.MapIndex, _world.Player.X, _world.Player.Y);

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
                GridCentre = _gridCentre,
                Scale = 1f / Camera.Zoom,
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
                using (PassTimes.Measure(FramePass.SunMap))
                {
                    UpdateSunShadows(renderTargets, toward);
                }

                light.SunMap = _worldLight.SunMap;
                light.View = _sunShadows.View;
            }

            if (s.Spread)
            {
                using (PassTimes.Measure(FramePass.Spread))
                {
                    UpdateLightVolume(s);
                }

                light.IndoorSky = underground ? 1f : Math.Clamp(MathHelper.Lerp(s.IndoorNight, s.IndoorDay, daylight), 0f, 1f);
                light.Bounce = Math.Max(0f, s.Bounce);
                light.BounceIndoor = Math.Max(0f, s.BounceIndoor);

                SetVolume(ref light);
            }

            light.PixelOrigin = PixelOrigin();
            light.Twinkle = Time.Ticks % 8000 / 8000f;

            PassTimes.Scope times = PassTimes.Measure(FramePass.SnowMaps);
            int seen = PrepareShares(ref light);
            Vector4 depths = default;
            bool snowLies = SnowSettles && !underground && _settled.FillSnow(seen, profile.SnowLightBuildup / 100f, profile.SnowHeavyBuildup / 100f, out depths);
            times.Dispose();

            if (snowLies && renderTargets.BeginSnow(Client.Game.GraphicsDevice, out Texture2D world))
            {
                using (PassTimes.Measure(FramePass.SnowMaps))
                {
                    _settled.Fires.FillWarm(_warm, _gridCentre);
                    PrepareRoads(ref light);
                    PrepareDoors(ref light);
                }

                light.MaySwamp = _water.MaySwamp;

                using (PassTimes.Measure(FramePass.Snow))
                {
                    _drawSnow = _worldLight.DrawSnow(light, world, depths, _warm, _world.Footsteps.Prints, _snowCaps, _world.Blood.Stains);
                }

                Client.Game.GraphicsDevice.SetRenderTarget(renderTargets.LightRenderTarget);
            }

            if (s.WetSurfaces && profile.WetSurfaces && !underground && _settled.FillWet(seen, _wetTable, MaterialLibrary.Instance.Rules) && renderTargets.BeginWet(Client.Game.GraphicsDevice))
            {
                using (PassTimes.Measure(FramePass.Wet))
                {
                    _drawWet = _worldLight.DrawWet(light, _wetTable);
                }

                _mirror = _drawWet && _settled.FillPools(seen, out Vector4 pools) ? new MirrorLight { Sky = light, Pools = pools, Time = Time.Ticks % 1_000_000 / 1000f, Soft = MaterialLibrary.Instance.Rules.SoftBits } : null;
                _mirroredAt = _mirror != null ? Math.Max(Time.Ticks, 1u) : _mirroredAt;

                // A light at part strength blended the old way is dimmed by its alpha, which the gleam needs.
                _gleam = _drawWet && _shapeLights && s.TrueStrength;
                light.Wet = _gleam ? renderTargets.WetRenderTarget : null;
                Client.Game.GraphicsDevice.SetRenderTarget(renderTargets.LightRenderTarget);
            }

            using (PassTimes.Measure(FramePass.Sky))
            {
                return _worldLight.DrawSky(light);
            }
        }

        private void SetVolume(ref SkyLight light)
        {
            if (_volume == null)
            {
                return;
            }

            light.Volume = _volumeTexture;
            light.Links = _linkTexture;
            light.VolumeOffset = _gridCentre - new Vector2(_volume.OriginX, _volume.OriginY);
            light.VolumeSize = LightVolume.SIZE;
            light.VolumeLevels = LightVolume.LEVELS;
            light.VolumeBase = _volume.Base;
            light.LevelHeight = LightVolume.LEVEL_HEIGHT;
        }

        /// <summary>
        /// With roofs, floors or the land cut away, and so rooms in view: how open to the sky each pixel is, for rain
        /// and snow to fall only over what is. Null when nothing is cut, or that is not known.
        /// </summary>
        private SkyLight? OpenToSky(RenderTargets renderTargets)
        {
            if (!_spreadLight || !_writeWorldInfo || _volume == null || _maxZ >= 127 && _maxGroundZ >= 127 && !_noDrawRoofs)
            {
                return null;
            }

            var light = new SkyLight { WorldInfo = renderTargets.WorldInfoRenderTarget, WorldNormals = renderTargets.WorldNormalRenderTarget };
            SetVolume(ref light);

            return light;
        }

        private void UpdateSunShadows(RenderTargets renderTargets, Vector3 toward)
        {
            Point a = Camera.ScreenToWorld(new Point(0, -Camera.Headroom));
            Point b = Camera.ScreenToWorld(new Point(Camera.Bounds.Width, Camera.Bounds.Height + Camera.Headroom));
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
            bool house = false, land = false;

            for (GameObject o = _world.Map.GetTile(px, py, false); o != null; o = o.TNext)
            {
                switch (o)
                {
                    case Land l:
                        land |= Math.Abs((l.IsStretched ? l.AverageZ : l.Z) - pz) <= 2;

                        break;

                    case Static or Multi when o.Z == pz:
                        ref StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[o.Graphic];
                        house |= data.IsSurface && !data.IsRoof && !data.IsBridge && data.Height <= TileGrid.FLOOR_HEIGHT;

                        break;
                }
            }

            int? floor = LightVolume.LevelFor(pz, house, land, _volume?.Base + LightVolume.LEVELS_BELOW * LightVolume.LEVEL_HEIGHT);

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
