// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MathHelper = Microsoft.Xna.Framework.MathHelper;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Shadows of the map and houses from the sun by day and the moon at night, in the shape of
    /// their own art: every wall, roof, floor and tree around is stood up where it is in the world
    /// (<see cref="WorldAnchor"/>) and drawn as seen from the sun, giving how near the sun the first
    /// thing in its way is. What is further on is in shadow (WorldLight.fx). Roofs and upper floors hidden from
    /// view still cast. Characters are left to <see cref="ObjectShadows"/>.
    /// </summary>
    internal sealed class SunShadows
    {
        private const float TILE_PIXELS = 31.112698f;
        private const uint CHUNK_MS = 1000;   // to look at a chunk again
        private const uint MAP_MS = 100;      // between two shadow maps while the sun moves
        private const float MARGIN = 14f;     // tiles beyond the view whose shadows reach into it
        private const float RANGE = 48f;      // tiles of depth toward and away from the sun
        private const int FLOOR_RISE = 5;     // floors this far over the land (z) cast
        private const int MIN_UPRIGHT = 40;   // pixels: smaller things have a shadow painted on, or need none
        private const float ROOF_OVERLAP = 0.3f;

        private sealed class Casters
        {
            public readonly List<(Texture2D Texture, CasterVertex A, CasterVertex B, CasterVertex C, CasterVertex D)> Quads = new();
            public uint Time;
            public int Hash;
            public bool Seen;
        }

        private readonly World _world;
        private readonly Dictionary<long, Casters> _chunks = new Dictionary<long, Casters>();
        private readonly List<long> _gone = new List<long>();
        private readonly Dictionary<Texture2D, List<CasterVertex>> _byTexture = new Dictionary<Texture2D, List<CasterVertex>>();
        private readonly List<(Texture2D Texture, int Quads)> _runs = new List<(Texture2D Texture, int Quads)>();
        private CasterVertex[] _corners = Array.Empty<CasterVertex>();
        private Vector3 _drawnToward;
        private Vector2 _drawnOrigin;
        private float _drawnExtent;
        private uint _drawnTime;
        private bool _drawn;
        private int _mapIndex = -1;
        private bool _stumps;

        public SunShadows(World world)
        {
            _world = world;
        }

        /// <summary>What the shadow map drawn last covers.</summary>
        public SunView View { get; private set; }

        /// <summary>Whether there is a map to go by.</summary>
        public bool IsDrawn => _drawn;

        /// <summary>Things casting a shadow in the last map, for diagnostics.</summary>
        public int Count { get; private set; }

        /// <summary>
        /// The way to the sun in world tiles (x east, y south, z up), by the hour when it is known
        /// (null: from the south), or at night to the moon. Never lower than casts a shadow twice as
        /// long as the thing.
        /// </summary>
        public static Vector3 Toward(float? hours, bool moon)
        {
            if (moon)
            {
                return Vector3.Normalize(new Vector3(0.45f, 0.75f, 1.1f));
            }

            float t = hours.HasValue ? (hours.Value - ObjectShadows.SUNRISE) / (ObjectShadows.SUNSET - ObjectShadows.SUNRISE) : 0.5f;
            float angle = MathF.PI * Math.Clamp(t, 0f, 1f);
            float height = MathHelper.Lerp(MathHelper.ToRadians(27f), MathHelper.ToRadians(56f), MathF.Sin(angle));

            return new Vector3(MathF.Cos(angle) * MathF.Cos(height), MathF.Sin(angle) * MathF.Cos(height), MathF.Sin(height));
        }

        /// <summary>The same direction as it lies on screen (WorldShading.fxh): x right, y toward the viewer, z up.</summary>
        public static Vector3 OnScreen(Vector3 world) => new Vector3((world.X - world.Y) * 0.70710678f, (world.X + world.Y) * 0.70710678f, world.Z);

        /// <summary>
        /// Brings the shadow map up to date for light from <paramref name="toward"/>, around
        /// (<paramref name="centre"/>) with <paramref name="reach"/> tiles to the edge of the view. True if it
        /// was drawn again, which leaves no render target bound.
        /// </summary>
        public bool Update(WorldLightRenderer renderer, Vector3 toward, Vector2 centre, int z, float reach)
        {
            if (_world.Map == null)
            {
                return false;
            }

            if (_mapIndex != _world.MapIndex)
            {
                _mapIndex = _world.MapIndex;
                _chunks.Clear();
                _drawn = false;
            }

            bool stumps = WorldTilePieces.TreesAreStumps;

            if (_stumps != stumps)
            {
                // Looks at everything again at once, not a chunk at a time.
                _stumps = stumps;
                _chunks.Clear();
            }

            uint now = Time.Ticks;
            float extent = MathF.Ceiling(Math.Clamp(reach, 16f, 72f) / 4f) * 4f + 4f;
            bool changed = Gather(centre, extent + MARGIN, now);

            if (changed)
            {
                Upload(renderer);
            }

            bool moved = centre != _drawnOrigin || extent != _drawnExtent;
            bool turned = Vector3.DistanceSquared(toward, _drawnToward) > 1e-7f;

            if (_drawn && !changed && !moved && (!turned || now - _drawnTime < MAP_MS) && renderer.SunMap != null)
            {
                return false;
            }

            View = SunView.Around(toward, centre, new Vector3(centre, z * SunView.Z_TILES), extent, RANGE, WorldLightRenderer.SUN_MAP_SIZE);
            renderer.DrawSunMap(View, _runs);
            _drawnToward = toward;
            _drawnOrigin = centre;
            _drawnExtent = extent;
            _drawnTime = now;
            _drawn = true;

            return true;
        }

        /// <summary>Looks again at some of the chunks within <paramref name="reach"/> tiles; true if what casts there changed.</summary>
        private bool Gather(Vector2 centre, float reach, uint now)
        {
            bool changed = false;
            int looked = 0;
            int minX = Math.Max(0, (int)(centre.X - reach)) >> 3, maxX = (int)(centre.X + reach) >> 3;
            int minY = Math.Max(0, (int)(centre.Y - reach)) >> 3, maxY = (int)(centre.Y + reach) >> 3;

            foreach (Casters c in _chunks.Values)
            {
                c.Seen = false;
            }

            for (int cy = minY; cy <= maxY; cy++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    if (_world.Map.GetChunk(cx << 3, cy << 3, false) == null)
                    {
                        continue;
                    }

                    long key = ((long)cx << 32) | (uint)cy;

                    if (!_chunks.TryGetValue(key, out Casters casters))
                    {
                        _chunks[key] = casters = new Casters();
                        Look(casters, cx, cy, now);
                        changed = true;
                    }
                    else if (now - casters.Time > CHUNK_MS && looked < 2)
                    {
                        // Doors open and houses change: two chunks a frame, each about once a second.
                        looked++;
                        changed |= Look(casters, cx, cy, now);
                    }

                    casters.Seen = true;
                }
            }

            _gone.Clear();

            foreach ((long key, Casters c) in _chunks)
            {
                if (!c.Seen)
                {
                    _gone.Add(key);
                }
            }

            foreach (long key in _gone)
            {
                _chunks.Remove(key);
                changed = true;
            }

            return changed;
        }

        private bool Look(Casters casters, int cx, int cy, uint now)
        {
            casters.Time = now;
            casters.Quads.Clear();
            var hash = new HashCode();

            for (int j = 0; j < 8; j++)
            {
                for (int i = 0; i < 8; i++)
                {
                    int x = (cx << 3) + i, y = (cy << 3) + j;
                    GameObject first = _world.Map.GetTile(x, y, false);
                    int land = sbyte.MinValue;
                    int house = WorldTilePieces.HouseTop(first);

                    for (GameObject o = first; o != null; o = o.TNext)
                    {
                        if (o.IsDestroyed)
                        {
                            continue;
                        }

                        switch (o)
                        {
                            case Land l:
                                land = l.IsStretched ? l.AverageZ : l.Z;

                                break;

                            // What a house was put over is not drawn (WorldTilePieces.IsBuried).
                            case Static s when s.ItemData.IsWet || s.Z >= house:
                                Add(casters, ref hash, s, s.Graphic, ref s.ItemData, land);

                                break;

                            case Multi m when m.IsPlaced:
                                Add(casters, ref hash, m, m.Graphic, ref m.ItemData, land);

                                break;

                            case Item item when item.OnGround && !item.IsMulti && !item.IsCorpse:
                                Add(casters, ref hash, item, item.DisplayedGraphic, ref item.ItemData, land);

                                break;
                        }
                    }
                }
            }

            int h = hash.ToHashCode();
            bool changed = h != casters.Hash;
            casters.Hash = h;

            return changed;
        }

        private void Add(Casters into, ref HashCode hash, GameObject o, ushort graphic, ref StaticTiles data, int land)
        {
            if (data.IsWet || data.IsInternal || !GameObject.CanBeDrawn(_world, graphic))
            {
                return;
            }

            if (_stumps && WorldTilePieces.IsCutDown(o, graphic, in data))
            {
                return;
            }

            ref readonly SpriteInfo art = ref Client.Game.UO.Arts.GetArt(graphic);

            if (art.Texture == null)
            {
                return;
            }

            // Drawn with its tile's centre at the origin.
            WorldAnchor anchor = WorldAnchors.For(o, 0f, 0f);
            anchor.Height = 0f; // at its true height, up to the roof
            int width = art.UV.Width, height = art.UV.Height;
            float left = -(width >> 1), top = 22f - height;
            var quad = new Quad(into, art.Texture, art.UV);

            switch (anchor.Mode)
            {
                case WorldAnchorMode.Unoccluded:
                    quad.Flat(o.X, o.Y, o.Z + (anchor.Slope == Vector2.Zero ? 0f : WorldAnchor.ROOF_MIDDLE), 0.5f + ROOF_OVERLAP, anchor.Slope);
                    hash.Add(anchor.Slope);

                    break;

                case WorldAnchorMode.Ground when data.Height <= TileGrid.FLOOR_HEIGHT && land != sbyte.MinValue && o.Z - land >= FLOOR_RISE:
                    quad.Flat(o.X, o.Y, o.Z, 0.5f, Vector2.Zero);

                    break;

                case WorldAnchorMode.SouthEdge:
                case WorldAnchorMode.EastEdge:
                    float below = float.MaxValue;

                    // A door taller than its storey would shade the floor above, or the roof.
                    if (data.IsDoor && DoorDepth.UnderStorey(o, height, true, out int floor, out _) > 0 && floor > 0)
                    {
                        below = o.Z + floor - 1f;
                    }

                    quad.Wall(anchor, left, top, width, height, data.IsWindow, data.Height, 0, below);

                    break;

                case WorldAnchorMode.Corner when height >= MIN_UPRIGHT + 22:
                    // Its left half is its south face and its right half its east face.
                    anchor.Mode = WorldAnchorMode.SouthEdge;
                    quad.Wall(anchor, left, top, width / 2, height, data.IsWindow, data.Height);
                    anchor.Mode = WorldAnchorMode.EastEdge;
                    quad.Wall(anchor, left + width / 2, top, width - width / 2, height, data.IsWindow, data.Height, width / 2);

                    break;

                case WorldAnchorMode.Upright when height >= MIN_UPRIGHT:
                    quad.Upright(anchor, left, top, width, height);

                    break;

                default:
                    return;
            }

            hash.Add(HashCode.Combine(graphic, o.X, o.Y, o.Z));
        }

        private sealed class Quad
        {
            private readonly Casters _into;
            private readonly Texture2D _texture;
            private readonly Rectangle _uv;

            public Quad(Casters into, Texture2D texture, Rectangle uv)
            {
                _into = into;
                _texture = texture;
                _uv = uv;
            }

            private void Push(in CasterVertex a, in CasterVertex b, in CasterVertex c, in CasterVertex d) => _into.Quads.Add((_texture, a, b, c, d));

            private Vector2 Uv(float x, float y) => new Vector2((_uv.X + x) / _texture.Width, (_uv.Y + y) / _texture.Height);

            /// <summary>A roof or floor: its whole tile, out to <paramref name="half"/> tiles from its middle, rising by <paramref name="slope"/>.</summary>
            public void Flat(int x, int y, float z, float half, Vector2 slope)
            {
                CasterVertex At(float dx, float dy) => new CasterVertex
                {
                    World = new Vector3(x + dx * half, y + dy * half, (z + (slope.X * dx + slope.Y * dy) * half) * SunView.Z_TILES),
                    Shape = new Vector4(0f, 0f, 0f, CasterVertex.SOLID)
                };

                Push(At(-1f, -1f), At(1f, -1f), At(-1f, 1f), At(1f, 1f));
            }

            /// <summary>
            /// A wall on the edge of its tile, <paramref name="from"/> pixels into its art. A window's
            /// panes, painted on it, are left open. It ends at z <paramref name="below"/>.
            /// </summary>
            public void Wall(WorldAnchor anchor, float left, float top, int width, int height, bool window, int tall, int from = 0, float below = float.MaxValue)
            {
                // Rows down its art, at that column, to where it is low enough (4 to a z).
                float Down(float dx) => Math.Clamp((anchor.At(left + dx, top).Z - below) * 4f, 0f, height);

                Vector2 Uv(float x, float y) => this.Uv(from + x, y);

                CasterVertex At(float dx, float dy)
                {
                    Vector4 w = anchor.At(left + dx, top + dy);
                    // The face of a south wall is the left half of its tile on screen, of an east one the right.
                    float across = anchor.Mode == WorldAnchorMode.SouthEdge ? (left + dx + 22f) / 22f : (left + dx) / 22f;

                    return new CasterVertex
                    {
                        World = new Vector3(w.X, w.Y, w.Z * SunView.Z_TILES),
                        Uv = Uv(dx, dy),
                        Shape = new Vector4(0f, across, (w.Z - anchor.Z) / Math.Max(1, tall), window ? CasterVertex.WINDOW : CasterVertex.ART)
                    };
                }

                if (window)
                {
                    // Only its face: the rest of the art is the wall's thickness, and empty.
                    float a = anchor.Mode == WorldAnchorMode.SouthEdge ? -22f - left : -left;
                    float footLeft = anchor.Mode == WorldAnchorMode.SouthEdge ? 0f : 22f;
                    float slope = anchor.Mode == WorldAnchorMode.SouthEdge ? 22f : -22f;
                    float high = tall * 4f;
                    Push(At(a, footLeft - top - high), At(a + 22f, footLeft + slope - top - high), At(a, footLeft - top), At(a + 22f, footLeft + slope - top));

                    return;
                }

                Push(At(0f, Down(0f)), At(width, Down(width)), At(0f, height), At(width, height));
            }

            /// <summary>A tree or a post: its art, standing on the middle of its tile and turned to the sun.</summary>
            public void Upright(WorldAnchor anchor, float left, float top, int width, int height)
            {
                CasterVertex At(float dx, float dy) => new CasterVertex
                {
                    World = new Vector3(anchor.X, anchor.Y, anchor.At(left + dx, top + dy).Z * SunView.Z_TILES),
                    Uv = Uv(dx, dy),
                    Shape = new Vector4((left + dx) / TILE_PIXELS, 0f, 0f, CasterVertex.ART)
                };

                Push(At(0f, 0f), At(width, 0f), At(0f, height), At(width, height));
            }
        }

        private void Upload(WorldLightRenderer renderer)
        {
            foreach (List<CasterVertex> list in _byTexture.Values)
            {
                list.Clear();
            }

            int total = 0;

            foreach (Casters c in _chunks.Values)
            {
                foreach ((Texture2D texture, CasterVertex a, CasterVertex b, CasterVertex d, CasterVertex e) in c.Quads)
                {
                    if (!_byTexture.TryGetValue(texture, out List<CasterVertex> list))
                    {
                        _byTexture[texture] = list = new List<CasterVertex>();
                    }

                    list.Add(a);
                    list.Add(b);
                    list.Add(d);
                    list.Add(e);
                    total += 4;
                }
            }

            if (_corners.Length < total)
            {
                _corners = new CasterVertex[total * 3 / 2];
            }

            _runs.Clear();
            int at = 0;

            foreach ((Texture2D texture, List<CasterVertex> list) in _byTexture)
            {
                if (list.Count != 0)
                {
                    list.CopyTo(_corners, at);
                    at += list.Count;
                    _runs.Add((texture, list.Count / 4));
                }
            }

            Count = total / 4;
            renderer.SetCasters(_corners.AsSpan(0, total));
        }
    }
}
