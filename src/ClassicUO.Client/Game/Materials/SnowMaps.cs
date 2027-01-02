// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Threading.Tasks;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Materials
{
    /// <summary>
    /// The maps of the land around the player that snow lies by: <see cref="RoadMap"/>, <see cref="LandMap"/>, <see cref="RockMap"/>
    /// and <see cref="JointMap"/>, as textures. They reach far past the view, so the next ones are made beside the game while
    /// those there are still good.
    /// </summary>
    internal sealed class SnowMaps : IDisposable
    {
        /// <summary>Tiles from their middle where they are still good; further off the next ones are waited for.</summary>
        internal const int GOOD = 24;

        private readonly RoadMap _roads = new RoadMap();
        private readonly LandMap _lands = new LandMap();
        private readonly RockMap _rocks = new RockMap();
        private readonly JointMap _joints = new JointMap();
        private bool _madeRock, _madeJoint;
        private (int map, Point corner, int version) _of, _next;
        private Task _work;
        private MapTiles _tiles;
        private bool _ownReader = true;
        private Texture2D _roadMap, _landMap, _rockMap, _jointMap;
        private bool _anyRock, _anyJoint;

        /// <summary>The tile they begin with.</summary>
        public Point Corner => _of.corner;

        public Texture2D Roads => _roadMap;
        public Texture2D Lands => _landMap;

        /// <summary>Null where there are no mountains, as is <see cref="Joints"/> where nothing meets.</summary>
        public Texture2D Rocks => _anyRock ? _rockMap : null;
        public Texture2D Joints => _anyJoint ? _jointMap : null;

        /// <summary>Keeps up with the player.</summary>
        public void Update(GraphicsDevice device, World world)
        {
            if (_work != null && (_work.IsCompleted || !IsGood(world)))
            {
                Take(device);
            }

            MaterialLibrary library = MaterialLibrary.Instance;
            var of = (world.MapIndex, RoadMap.CornerFor(world.Player.X, world.Player.Y), library.Version);

            if (_work != null || _roadMap != null && _of == of)
            {
                return;
            }

            _next = of;
            library.KnowLand();
            MaterialRules rules = library.Rules;

            if (_ownReader)
            {
                MapTiles tiles = _tiles = MapTiles.For(world.MapIndex, Client.Game.UO.FileManager, _tiles);

                _work = Task.Run(() =>
                {
                    tiles.Forget();
                    Make(of.Item2, tiles.LandAt, tiles.AddStatics, library, rules);
                });
            }
            else
            {
                Make(of.Item2, world.Map.LandAt, world.Map.AddStatics, library, rules);
                _work = Task.CompletedTask;
            }

            // You have just come here, or it has just begun to snow.
            if (!IsGood(world) || !_ownReader)
            {
                Take(device);
            }
        }

        private bool IsGood(World world) => _roadMap != null && _of.map == world.MapIndex && Reaches(_of.corner, world.Player.X, world.Player.Y);

        internal static bool Reaches(Point corner, int x, int y) =>
            Math.Abs(x - corner.X - RoadMap.SIZE / 2) <= GOOD && Math.Abs(y - corner.Y - RoadMap.SIZE / 2) <= GOOD;

        private void Make(Point corner, MountainSnow.LandAt land, RoadMap.StaticsOf statics, MaterialLibrary library, MaterialRules rules)
        {
            _roads.Fill(corner, land, statics, rules);
            _lands.Fill(corner, land, library);
            _roads.MarkNear(_lands);
            _madeRock = _rocks.Fill(corner, land, library);
            _madeJoint = _joints.Fill(_roads, _lands);
        }

        // Shows the ones made, once they are.
        private void Take(GraphicsDevice device)
        {
            try
            {
                _work.Wait();
            }
            catch (AggregateException ex)
            {
                // From now on with the game's own readers, in turn with it.
                Log.Warn($"the land could not be read beside the game: {ex.GetBaseException().Message}");
                _ownReader = false;
                _work = null;

                return;
            }

            _work = null;
            Give(device, ref _roadMap, _roads.Tiles);
            Give(device, ref _landMap, _lands.Tiles);

            if (_madeRock)
            {
                Give(device, ref _rockMap, _rocks.Tiles);
            }

            if (_madeJoint)
            {
                Give(device, ref _jointMap, _joints.Tiles);
            }

            (_anyRock, _anyJoint, _of) = (_madeRock, _madeJoint, _next);
        }

        private static void Give(GraphicsDevice device, ref Texture2D texture, Color[] tiles)
        {
            texture ??= new Texture2D(device, RoadMap.SIZE, RoadMap.SIZE, false, SurfaceFormat.Color);
            texture.SetData(tiles);
        }

        public void Dispose()
        {
            _tiles?.DisposeAfter(_work);
            _tiles = null;
            _roadMap?.Dispose();
            _landMap?.Dispose();
            _rockMap?.Dispose();
            _jointMap?.Dispose();
            _roadMap = _landMap = _rockMap = _jointMap = null;
        }
    }
}
