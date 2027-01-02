// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Threading.Tasks;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Map;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer.Lighting;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// The moving water around the player: keeps the shore map and the waves at hand for the renderer (shaders/Water.fxh). The
    /// long work is done beside the game: water lies still until it is there.
    /// </summary>
    internal sealed class WaterView : IDisposable
    {
        /// <summary>Seconds in which all that the shaders move comes round (Water.fxh WATER_LOOP).</summary>
        public const double LOOP = 345.6;

        // Sides of the shore map in tiles: usually, and for a view that goes farther.
        private const int TILES = 128, TILES_FAR = 192;

        // The parts a new map is given to the graphics card in, one each frame.
        private const int STRIPS = 16;

        // The patch of waves is the same everywhere: made once, when there is first any water about.
        private static Task<HalfVector4[][]> _waves;

        // A shore map with its textures: one is shown while the next is made.
        private sealed class Sheet : IDisposable
        {
            public readonly ShoreMap Map;
            public Texture2D Shore, Kinds, Flows;
            public (int map, Point corner, int version, WaterBodies bodies, BiomeMap painted) Of;

            public Sheet(int tiles) => Map = new ShoreMap(tiles);

            public void Dispose()
            {
                Shore?.Dispose();
                Kinds?.Dispose();
                Flows?.Dispose();
            }
        }

        private readonly World _world;
        private readonly WaterSurvey _survey = new WaterSurvey();
        private readonly Func<double> _clock = () => Time.Ticks / 1000.0;
        private readonly Vector4[] _rings = new Vector4[WorldLightRenderer.RINGS], _paths = new Vector4[WorldLightRenderer.PATHS], _waders = new Vector4[WorldLightRenderer.WADERS];
        private Sheet _shown, _next;
        private Task _work;
        private bool _tilesRead;
        private MapTiles _tiles;
        private bool _ownReader = true;
        private int _strip;
        private Texture2D _waveTexture;
        private int _waveFrame = -1;
        private Texture2D _bands;

        public WaterView(World world) => _world = world;

        /// <summary>
        /// Before the world is drawn: keeps up with the player, and with who wades. <paramref name="on"/>: whether water moves;
        /// <paramref name="reach"/>: how many tiles away the view ends.
        /// </summary>
        public void Update(GraphicsDevice device, bool on, int reach)
        {
            SwampLife life = _world.Swamp;

            if (!on || _world.Map == null)
            {
                life.Shore = null;

                return;
            }

            Follow(device, reach);
            life.Shore = IsShown ? _shown.Map : null;
            life.Update(_world.Mobiles.Values, _clock());
        }

        // The one shown is of the land around, and all the rest is there too.
        private bool IsShown
        {
            get
            {
                if (_shown?.Shore == null || !_shown.Map.HasWater || _shown.Of.map != _world.MapIndex || _waves is not { IsCompletedSuccessfully: true })
                {
                    return false;
                }

                return IsWithin(_shown);
            }
        }

        /// <summary>Whether there may be a swamp around: not when the land around has been looked at and has none.</summary>
        public bool MaySwamp => _shown == null || _shown.Of.map != _world.MapIndex || !IsWithin(_shown) || _shown.Map.HasSwamp;

        private bool IsWithin(Sheet sheet)
        {
            int half = sheet.Map.Tiles / 2, x = _world.Player.X - sheet.Of.corner.X - half, y = _world.Player.Y - sheet.Of.corner.Y - half;

            return Math.Abs(x) < half && Math.Abs(y) < half;
        }

        private void Follow(GraphicsDevice device, int reach)
        {
            if (_work != null)
            {
                if (!_work.IsCompleted)
                {
                    return;
                }

                if (_work.IsFaulted)
                {
                    // The next time the game's own readers are used, in turn with it, if it was the reading.
                    Log.Warn($"the shores could not be worked out: {_work.Exception?.GetBaseException().Message}");
                    _ownReader &= _tilesRead;
                    _next.Map.Forget();
                }
                else if (!_tilesRead)
                {
                    WorkOut();

                    return;
                }

                // All at once where there is nothing to see yet.
                bool done = !_next.Map.HasWater || Upload(device, _next, IsShown ? 1 : STRIPS);

                if (!done)
                {
                    return;
                }

                (_shown, _next) = (_next, _shown);
                _work = null;
            }

            int tiles = reach <= ShoreMap.Reach(TILES) - (_shown?.Map.Tiles == TILES_FAR ? 4 : 0) ? TILES : TILES_FAR;
            int map = _world.MapIndex;
            Point corner = ShoreMap.CornerFor(_world.Player.X, _world.Player.Y, tiles);
            BiomeMap painted = _world.BiomeWeather.On(map);
            painted = painted is { HasWaters: true } ? painted : null;

            if (!_survey.TryGet(map, Client.Game.UO.FileManager.Maps, MaterialLibrary.Instance, out WaterBodies bodies))
            {
                return;
            }

            var of = (map, corner, MaterialLibrary.Instance.Version, bodies, painted);

            if (_shown != null && _shown.Of == of && _shown.Map.Tiles == tiles)
            {
                return;
            }

            if (_next == null || _next.Map.Tiles != tiles)
            {
                _next?.Dispose();
                _next = new Sheet(tiles);
            }

            _next.Of = of;
            ShoreMap next = _next.Map;
            MaterialLibrary library = MaterialLibrary.Instance;
            Func<int, int, PaintedWater> paintedAt = painted == null ? null : painted.WaterAt;
            _strip = 0;
            library.KnowLand();

            if (_ownReader)
            {
                MapTiles land = _tiles = MapTiles.For(map, Client.Game.UO.FileManager, _tiles);
                _tilesRead = false;

                _work = Task.Run(() =>
                {
                    land.Forget();
                    next.ReadTiles(corner, land.LandAt, land.AddStatics, library, bodies, paintedAt);
                });
            }
            else
            {
                next.ReadTiles(corner, _world.Map.LandAt, _world.Map.AddStatics, library, bodies, paintedAt);
                WorkOut();
            }
        }

        // The tiles of the next map have been read.
        private void WorkOut()
        {
            ShoreMap next = _next.Map;
            _tilesRead = true;
            next.FindFootings(MaterialLibrary.Instance);
            _work = next.HasWater ? Task.Run(next.Work) : Task.CompletedTask;

            if (next.HasWater && _waves == null)
            {
                _waves = Task.Run(WaveField.Build);
                _waves.ContinueWith(t => Log.Warn($"no waves: {t.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        // Gives the card the next parts of a map; true when it has all.
        private bool Upload(GraphicsDevice device, Sheet sheet, int strips)
        {
            ShoreMap map = sheet.Map;
            int size = map.Tiles * ShoreMap.PER, rows = size / STRIPS;
            sheet.Shore ??= new Texture2D(device, size, size, false, SurfaceFormat.HalfVector4);
            sheet.Kinds ??= new Texture2D(device, map.Tiles, map.Tiles, false, SurfaceFormat.HalfVector4);
            sheet.Flows ??= new Texture2D(device, map.Tiles, map.Tiles, false, SurfaceFormat.HalfVector2);

            for (; strips > 0 && _strip < STRIPS; strips--, _strip++)
            {
                sheet.Shore.SetData(0, new Rectangle(0, _strip * rows, size, rows), map.Cells, _strip * rows * size, rows * size);
            }

            if (_strip < STRIPS)
            {
                return false;
            }

            sheet.Kinds.SetData(map.Kinds);
            sheet.Flows.SetData(map.Flows);

            return true;
        }

        /// <summary>What the renderer needs to move the water in view, or null when there is none.</summary>
        /// <param name="fountains">Whether there are fountains in view.</param>
        /// <param name="storm">0..1: how far a storm drives the sea.</param>
        /// <param name="mist">0..1: how thick mist lies over swamps.</param>
        public WaterLight? Prepare(GraphicsDevice device, Vector2 gridCentre, Vector2 pixelOrigin, float scale, float storm, float mist, bool fountains)
        {
            double time = _clock();
            time -= Math.Floor(time / LOOP) * LOOP;

            if (_world.Swamp.Shore == null || !IsShown)
            {
                return fountains ? new WaterLight { GridCentre = gridCentre, PixelOrigin = pixelOrigin, Scale = scale, Time = (float)time, HasFountains = true } : null;
            }

            int frame = (int)(time / WaveField.LOOP * WaveField.FRAMES + 0.01) % WaveField.FRAMES;

            if (_waveFrame != frame)
            {
                _waveTexture ??= new Texture2D(device, WaveField.SIZE, WaveField.SIZE, false, SurfaceFormat.HalfVector4);
                _waveTexture.SetData(_waves.Result[frame]);
                _waveFrame = frame;
            }

            if (_bands == null)
            {
                _bands = new Texture2D(device, RiverBands.COLUMNS, RiverBands.ROWS, false, SurfaceFormat.Color);
                _bands.SetData(RiverBands.Build());
            }

            bool paths = false;

            if (_shown.Map.HasSwamp)
            {
                paths = _world.Swamp.FillPaths(_paths, gridCentre);
                _world.Swamp.FillRings(_rings, gridCentre);
                _world.Swamp.FillWaders(_waders, gridCentre);
            }

            Point corner = _shown.Of.corner;

            return new WaterLight
            {
                Shore = _shown.Shore,
                Kinds = _shown.Kinds,
                Flows = _shown.Flows,
                Waves = _waveTexture,
                Bands = _bands,
                ShoreTiles = _shown.Map.Tiles,
                ShoreOffset = gridCentre + new Vector2(0.5f - corner.X, 0.5f - corner.Y),
                GridCentre = gridCentre,
                PixelOrigin = pixelOrigin,
                Scale = scale,
                Time = (float)time,
                Storm = storm,
                Mist = mist,
                HasSwamp = _shown.Map.HasSwamp,
                HasPaths = paths,
                HasFountains = fountains,
                Rings = _rings,
                Paths = _paths,
                Waders = _waders
            };
        }

        public void Dispose()
        {
            _world.Swamp.Shore = null;
            _tiles?.DisposeAfter(_work);
            _tiles = null;
            _shown?.Dispose();
            _next?.Dispose();
            _waveTexture?.Dispose();
            _bands?.Dispose();
        }
    }
}
