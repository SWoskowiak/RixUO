// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Plants
{
    /// <summary>
    /// Flowers, grass, ferns, brambles and such give way to whoever walks through them, and sway back: each flower and bunch of stalks
    /// by itself (<see cref="PlantPieces"/>). Only those that move are drawn in pieces, the others stay in their chunk's mesh.
    /// </summary>
    internal sealed class Rustle
    {
        // How near someone must come, in pixels on the ground, and how far above or below the plant they may be.
        private const float REACH = 30f;
        private const int HIGH = 8;

        // The tips of a piece lean so far at most (pixels): the least, more for each pixel it is high, and the most.
        private const float LEAN_LEAST = 1f, LEAN_PER_PIXEL = 0.05f, LEAN_MOST = 3.6f;

        // How stiff it is, and how soon it comes to rest.
        private const float STIFF = 130f, DAMPED = 6f;

        // What is no higher than this moves as a whole.
        private const int LOW = 6;

        private const float STEP = 1f / 60f;

        private struct Bend
        {
            public float Lean, Speed, Push;
        }

        private sealed class Plant
        {
            public PlantPiece[] Pieces;
            public Bend[] Bends;
            public ushort Graphic;
            public int Width, Height;
        }

        private readonly World _world;
        private readonly Dictionary<GameObject, Plant> _moving = new Dictionary<GameObject, Plant>();
        private readonly Dictionary<ushort, (PlantPiece[] pieces, int width, int height)> _pieces = new Dictionary<ushort, (PlantPiece[], int, int)>();
        private readonly List<GameObject> _still = new List<GameObject>();
        private float _time;

        public Rustle(World world)
        {
            _world = world;
        }

        /// <summary>How many plants move now.</summary>
        public int Count => _moving.Count;

        /// <summary>Whether it gives way: small plants, not hedges, cactuses, trees or what lies flat.</summary>
        public static bool Gives(ushort graphic) => graphic is
            0x0C37 or 0x0C38 or >= 0x0C45 and <= 0x0C5B // flowers, cotton, wheat
            or >= 0x0C5E and <= 0x0C60 or 0x0C7D or 0x0C7E // vines, corn
            or >= 0x0C83 and <= 0x0C8E or 0x0C93 or 0x0C94 or 0x0C97 or 0x0C98 // flowers, bulrushes, broad leaves
            or >= 0x0C9F and <= 0x0CA5 or 0x0CA7 or 0x0CA9 // ferns, pampas grass, rushes
            or >= 0x0CAC and <= 0x0CC1 or >= 0x0CC3 and <= 0x0CC7 // grasses, cattails, poppies, weeds
            or Water.SwampLife.REEDS_SMALL
            or 0x0D29 or 0x0D2B or 0x0D2D or 0x0D2F or >= 0x0D32 and <= 0x0D34 or 0x0D36 // flowers and grass of the desert
            or 0x0D3F or 0x0D40 or 0x0DAE or 0x0DAF // brambles, wheat
            or >= 0x1A99 and <= 0x1A9B; // flax

        /// <summary>Whether a thing moves now, and so is drawn by itself (see <see cref="Draw"/>).</summary>
        public bool Moves(GameObject thing) => _moving.Count != 0 && _moving.ContainsKey(thing);

        public void Update(float dt, List<Walker> walkers, bool on)
        {
            if (!on || _world.Map == null)
            {
                _moving.Clear();

                return;
            }

            if (walkers.Count == 0 && _moving.Count == 0)
            {
                return;
            }

            _time = (_time + dt) % 1000f;

            foreach (Walker walker in walkers)
            {
                Brush(walker);
            }

            foreach ((GameObject thing, Plant plant) in _moving)
            {
                if (!Sway(plant, dt) || thing.IsDestroyed || thing.Graphic != plant.Graphic)
                {
                    _still.Add(thing);
                }
            }

            foreach (GameObject thing in _still)
            {
                _moving.Remove(thing);
            }

            _still.Clear();
        }

        // Everything that gives way on the tiles around someone is pushed to either side of them.
        private void Brush(Walker walker)
        {
            int x = ParticleSystem.Tile(walker.At.X), y = ParticleSystem.Tile(walker.At.Y);

            for (int i = 0; i < 9; i++)
            {
                int tx = x + i % 3 - 1, ty = y + i / 3 - 1;

                if (tx < 0 || ty < 0)
                {
                    continue;
                }

                for (GameObject o = _world.Map.GetTile(tx, ty, false); o != null; o = o.TNext)
                {
                    if (o is not (Static or Multi or Item) || !Gives(o.Graphic) || o.IsDestroyed || Math.Abs(o.Z - walker.Z) > HIGH)
                    {
                        continue;
                    }

                    if (!_moving.TryGetValue(o, out Plant plant))
                    {
                        plant = new Plant { Graphic = o.Graphic };
                        (plant.Pieces, plant.Width, plant.Height) = PiecesOf(o.Graphic);
                        plant.Bends = new Bend[plant.Pieces.Length];

                        if (!Push(plant, tx, ty, walker))
                        {
                            continue;
                        }

                        _moving[o] = plant;
                    }
                    else
                    {
                        Push(plant, tx, ty, walker);
                    }
                }
            }
        }

        private bool Push(Plant plant, int x, int y, Walker walker)
        {
            bool any = false;
            float speed = walker.Speed.Length(), across = (x - y - walker.At.X + walker.At.Y) * 22f, down = (x + y - walker.At.X - walker.At.Y) * 22f;
            float hard = Math.Clamp(0.5f + speed * 0.1f, 0.6f, 1f);
            int way = walker.Speed.X >= walker.Speed.Y ? 1 : -1;

            for (int n = 0; n < plant.Pieces.Length; n++)
            {
                Rectangle at = plant.Pieces[n].Bounds;

                // Where it stands: the art is on the near corner of its tile, but most plants grow about the middle.
                float dx = across + at.Center.X - plant.Width * 0.5f, dy = down + (at.Bottom - plant.Height + 22) * 0.6f;
                float near = 1f - MathF.Sqrt(dx * dx + dy * dy * 0.6f) / REACH;

                if (near <= 0f)
                {
                    continue;
                }

                any = true;
                float much = MostOf(at.Height) * hard * MathF.Min(1f, near * 1.6f);

                // Aside, and trembling as stalk after stalk is brushed past.
                float push = (Math.Abs(dx) < 2f ? way : MathF.Sign(dx)) * much + MathF.Sin(_time * (17f + 2f * (n % 4)) + n * 2.4f) * much * 0.35f;

                if (MathF.Abs(push) > MathF.Abs(plant.Bends[n].Push))
                {
                    plant.Bends[n].Push = push;
                }
            }

            return any;
        }

        private static float MostOf(int height) => Math.Min(LEAN_MOST, LEAN_LEAST + LEAN_PER_PIXEL * height);

        // False once it is still.
        private static bool Sway(Plant plant, float dt)
        {
            bool moves = false;
            dt = Math.Min(dt, 0.1f);

            for (int n = 0; n < plant.Bends.Length; n++)
            {
                ref Bend bend = ref plant.Bends[n];
                float stiff = STIFF * (0.8f + 0.13f * (n * 7 % 4));

                for (float left = dt; left > 0f; left -= STEP)
                {
                    float step = Math.Min(left, STEP);
                    bend.Speed += ((bend.Push - bend.Lean) * stiff - bend.Speed * DAMPED) * step;
                    bend.Lean += bend.Speed * step;
                }

                moves |= bend.Push != 0f || MathF.Abs(bend.Lean) > 0.4f || MathF.Abs(bend.Speed) > 4f;
                bend.Push = 0f;
            }

            return moves;
        }

        private (PlantPiece[] pieces, int width, int height) PiecesOf(ushort graphic)
        {
            if (!_pieces.TryGetValue(graphic, out (PlantPiece[], int, int) found))
            {
                ArtInfo art = Client.Game.UO.FileManager.Arts.GetArt(graphic + 0x4000u);
                _pieces[graphic] = found = (art.Pixels.IsEmpty ? Array.Empty<PlantPiece>() : PlantPieces.Of(art.Pixels, art.Width, art.Height), art.Width, art.Height);
            }

            return found;
        }

        /// <summary>How far a row of a piece that leans is shifted, in whole pixels: what is higher more, its foot not at all.</summary>
        public static int ShiftOf(float lean, Rectangle piece, int row)
        {
            float up = piece.Height <= LOW ? 1f : (piece.Bottom - 1 - row) / (float)(piece.Height - 1);

            return (int)MathF.Round(lean * up * (0.5f + 0.5f * up));
        }

        /// <summary>Draws a plant that moves, in its pieces. False when it does not, and is to be drawn as ever.</summary>
        public bool Draw(UltimaBatcher2D batcher, GameObject thing, Texture2D texture, Rectangle uv, Vector2 at, Vector3 hue, float depth)
        {
            if (_moving.Count == 0 || !_moving.TryGetValue(thing, out Plant plant) || plant.Width != uv.Width || plant.Height != uv.Height)
            {
                return false;
            }

            for (int n = 0; n < plant.Pieces.Length; n++)
            {
                Rectangle bounds = plant.Pieces[n].Bounds;
                float lean = plant.Bends[n].Lean;

                foreach (Rectangle part in plant.Pieces[n].Parts)
                {
                    for (int from = part.Top, to; from < part.Bottom; from = to)
                    {
                        int by = ShiftOf(lean, bounds, from);

                        for (to = from + 1; to < part.Bottom && ShiftOf(lean, bounds, to) == by; to++)
                        {
                        }

                        batcher.Draw(texture, at + new Vector2(part.X + by, from), new Rectangle(uv.X + part.X, uv.Y + from, part.Width, to - from), hue, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, depth);
                    }
                }
            }

            return true;
        }
    }
}
