// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Materials
{
    /// <summary>The land, statics, house parts and items on the ground of the loaded map, as tile pieces.</summary>
    internal sealed class WorldTilePieces : ITilePieceSource
    {
        /// <summary>Whether a wall is a chimney: it stands in a hole of the roof, with no piece of that under it, and closes it.</summary>
        public static bool IsChimney(in StaticTiles data) =>
            data.IsWall && data.Name != null && data.Name.StartsWith("chimney", System.StringComparison.OrdinalIgnoreCase);

        // Land that is not drawn: over the stairs down to a cellar.
        private const ushort HOLE = 2;

        private readonly World _world;
        private readonly MaterialLibrary _library;
        private int _mapIndex = -1;
        private int _mapChanges;
        private bool _openTrees;

        public WorldTilePieces(World world, MaterialLibrary library)
        {
            _world = world;
            _library = library;
        }

        public int Version
        {
            get
            {
                if (_world.MapIndex != _mapIndex || _openTrees != TreesPassLight)
                {
                    _mapIndex = _world.MapIndex;
                    _openTrees = TreesPassLight;
                    _mapChanges++;
                }

                return _library.Version * 64 + (_mapChanges & 63);
            }
        }

        public void Collect(int x, int y, List<TilePiece> into)
        {
            if (_world.Map == null)
            {
                return;
            }

            GameObject first = _world.Map.GetTile(x, y, false);
            int houseTop = HouseTop(first);

            for (GameObject o = first; o != null; o = o.TNext)
            {
                if (o.IsDestroyed)
                {
                    continue;
                }

                switch (o)
                {
                    case Land land:
                        into.Add(new TilePiece
                        {
                            IsLand = true,
                            Z = land.IsStretched ? land.AverageZ : land.Z,
                            LandLow = land.Graphic == HOLE ? (short)0 : (short)(TilePiece.LAND_LOW + (land.IsStretched ? land.MinZ : land.Z)),
                            Material = _library.Land(land.Graphic),
                            IsSurface = true
                        });

                        break;

                    // A rock or plant of the map left under a house stays out: the house stands over it.
                    case Static s when !Buried(s, houseTop):
                        Add(into, s.Graphic, s.Z, ref s.ItemData, passesLight: TreesPassLight && IsCutDown(s, s.Graphic, in s.ItemData));

                        break;

                    // A pre-built house's pieces are flagged too (don't remove): only skip what is not really there.
                    case Multi m when m.IsPlaced:
                        Add(into, m.Graphic, m.Z, ref m.ItemData, passesLight: TreesPassLight && IsCutDown(m, m.Graphic, in m.ItemData));

                        break;

                    case Item item when item.OnGround && !item.IsMulti:
                        Add(into, item.Graphic, item.Z, ref item.ItemData, isItem: true);

                        break;
                }
            }
        }

        /// <summary>The option to show trees as stumps.</summary>
        internal static bool TreesAreStumps => ProfileManager.CurrentProfile?.TreeToStumps ?? false;

        /// <summary>Whether lamplight goes past trees: they are stumps, or shadows are turned off.</summary>
        private static bool TreesPassLight => TreesAreStumps || !(ProfileManager.CurrentProfile?.ShadowsEnabled ?? true);

        /// <summary>
        /// Whether showing trees as stumps takes this away: a tree of the map, drawn as a stump, or foliage, not
        /// drawn at all. Neither casts a shadow or stops light then.
        /// </summary>
        internal static bool IsCutDown(GameObject o, ushort graphic, in StaticTiles data) =>
            o is Static ? data.IsFoliage || StaticFilters.IsTree(graphic, out _) : data.IsFoliage && !data.IsMultiMovable;

        /// <summary>
        /// The top of the highest piece of a house (or other multi) on the tile whose objects start
        /// at <paramref name="first"/>, roofs aside: a floor, a step, a wall. int.MinValue when none
        /// stands there.
        /// </summary>
        internal static int HouseTop(GameObject first)
        {
            int top = int.MinValue;

            for (GameObject o = first; o != null; o = o.TNext)
            {
                if (o is Multi m && !m.IsDestroyed && m.IsPlaced && !m.ItemData.IsRoof)
                {
                    top = System.Math.Max(top, m.Z + System.Math.Max(1, (int)m.ItemData.Height));
                }
            }

            return top;
        }

        /// <summary>
        /// Whether a static of the map was on the land before a house was placed over it (a rock, a
        /// weed): it starts below the top of a house piece on its tile. Such statics are not drawn
        /// and do not stop light. Water is never buried (a boat floats over it).
        /// </summary>
        internal static bool IsBuried(Static s)
        {
            if (s == null || s.ItemData.IsWet || s.World?.Map == null)
            {
                return false;
            }

            return Buried(s, HouseTop(s.World.Map.GetTile(s.X, s.Y, false)));
        }

        private static bool Buried(Static s, int houseTop) => !s.ItemData.IsWet && s.Z < houseTop;

        /// <summary>
        /// Whether something placed (an item, not part of the map or a house) stops light on its own
        /// tile: never. Placed doors, walls and windows stand on an edge and still do; a potted plant
        /// is shade-giving foliage only when it grows on the map.
        /// </summary>
        internal static LightBlock ItemBlock(LightBlock block) => block == LightBlock.Centre ? LightBlock.None : block;

        private void Add(List<TilePiece> into, ushort graphic, sbyte z, ref StaticTiles data, bool isItem = false, bool passesLight = false)
        {
            ref readonly StaticMaterial m = ref _library.Static(graphic);
            int height = data.IsBridge ? data.Height / 2 : data.Height;
            LightBlock block = passesLight ? LightBlock.None : isItem ? ItemBlock(m.Block) : m.Block;

            into.Add(new TilePiece
            {
                Z = z,
                Height = (byte)height,
                Material = m.Material,
                Block = block,
                Edge = m.Edge,
                Light = m.Light,
                Sill = m.Sill,
                Head = m.Head,
                // Floors, and flat things lying on them (rugs) that a foot lands on first.
                IsSurface = data.IsSurface || (data.IsBackground && data.Height <= 2 && !data.IsRoof),
                IsRoof = data.IsRoof || IsChimney(in data),
                // Part of the map or a house, flat: a storey's floor (TileGrid.HouseFloorUnder). Not
                // furniture: a flat-topped stand a candle sits on is no storey.
                IsFloor = !isItem && data.IsSurface && !data.IsRoof && height <= TileGrid.FLOOR_HEIGHT,
                // Wall torches and sconces are see-through in tiledata; fireplaces are walls.
                WallLight = data.IsLight && (data.IsTransparent || data.IsWall),
                IsDoor = data.IsDoor,
                IsPost = m.Post,
                IsLamp = data.IsLight,
                Ledge = data.IsDoor || data.IsRoof ? WallEdge.None : m.Edge != WallEdge.None ? m.Edge : m.ArtEdge,
                LedgeHeight = data.Height
            });
        }
    }
}
