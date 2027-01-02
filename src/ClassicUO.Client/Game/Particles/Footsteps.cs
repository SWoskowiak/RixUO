// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer.Lighting;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>Where someone stands since when, and the prints they have left there.</summary>
    /// <param name="Since">0 while they walk.</param>
    /// <param name="PressedAt"><see cref="SnowPrints.Filled"/> when they left them.</param>
    internal readonly record struct Stance(ushort X, ushort Y, sbyte Z, byte Way, uint Since, bool Pressed, float PressedAt);

    /// <summary>
    /// Where feet come down: prints in the snow, and a splash where it rains. It goes by the art: of each walk
    /// and run, the frames in which a foot lands, and where it does.
    /// </summary>
    internal sealed class Footsteps
    {
        /// <summary>The effect of a foot on ground that is rained on, and on soft ground (<see cref="MaterialRules.IsSoft"/>).</summary>
        public const string SPLASH = "weather_step", SOFT = "weather_step_soft";

        // How long a print lasts (seconds): in heavy snowfall, in light, and with none.
        private const float LASTS_HEAVY = 50f, LASTS_LIGHT = 100f, LASTS = 240f;

        // In less rain than this (0..1) no ground splashes; nor does stone once the rain is over, with less water than this left on it
        // (SurfaceWetness.Pools).
        private const float SPLASHES = 0.05f;

        // How far up the sole of a foot is from where it is measured below, in pixels: everyone is drawn 3 up (MobileView), and it is
        // 2 down from the middle of the foot.
        private const float UP = 3f - 2f;

        // Whoever stands for two frames of a walk (milliseconds) leaves prints of both feet, and again as they go when those have
        // filled up by so much. How often to look.
        private const uint STANDS = 160, LOOKS = 40;
        private const float FAINT = 0.25f;

        private readonly World _world;
        private readonly ParticleSystem _particles;
        private bool _on, _snow, _rains, _pools;
        private uint _looked;

        public Footsteps(World world, ParticleSystem particles)
        {
            _world = world;
            _particles = particles;
        }

        public SnowPrints Prints { get; } = new SnowPrints();

        /// <summary>Says for this frame whether snow lies, and whether rain wets things.</summary>
        public void Begin(SettledWeather settled, bool snow, bool wet)
        {
            _snow = snow;
            _rains = wet && _world.WeatherBlend.Rain(out float share) * share > SPLASHES;
            _pools = wet && settled.PoolsHere(_world.WeatherBlend) > SPLASHES;
        }

        public void Update(float dt, bool on)
        {
            _on = on;

            if (!on || !_snow)
            {
                Prints.Clear();
            }
            else if (Time.Ticks - _looked >= LOOKS)
            {
                _looked = Time.Ticks;

                foreach (Mobile m in _world.Mobiles.Values)
                {
                    Look(m);
                }
            }

            if (Prints.IsEmpty)
            {
                return;
            }

            WeatherBlend weather = _world.WeatherBlend;
            float fills = 0f;

            for (int i = 0; i < WeatherBlend.MOST; i++)
            {
                if (weather.Has(i))
                {
                    WeatherNow now = weather[i];
                    fills += weather.Here(i) / (!now.Snow || now.Cover == WeatherCover.None ? LASTS : now.Cover == WeatherCover.Heavy ? LASTS_HEAVY : LASTS_LIGHT);
                }
            }

            Prints.Fill(fills * dt);
        }

        private void Look(Mobile who)
        {
            Stance last = who.Stance;
            byte way = (byte)((byte)who.Direction & 7);
            uint now = Math.Max(Time.Ticks, 1u);
            bool walks = who.Steps.Count != 0;

            if (!walks && last.Since != 0 && (last.X, last.Y, last.Way) == (who.X, who.Y, way))
            {
                if (!last.Pressed && now - last.Since >= STANDS)
                {
                    Stand(who, last);
                    who.Stance = last with { Pressed = true, PressedAt = Prints.Filled };
                }

                return;
            }

            // Less than when they were made: all have been cleared since.
            if (last.Pressed && (Prints.Filled < last.PressedAt || Prints.Filled - last.PressedAt > FAINT))
            {
                Stand(who, last);
            }

            who.Stance = new Stance(who.X, who.Y, who.Z, way, walks ? 0 : now, false, 0f);
        }

        // What they go on, if it touches the ground.
        private static Feet FeetOf(Mobile who)
        {
            if (who.IsDestroyed || who.IsDead || who.IsHidden || who.IsFlying || who.IsDrivingBoat)
            {
                return default;
            }

            return Feet.Of(who.IsMounted ? who.FindItemByLayer(Layer.Mount).GetGraphicForAnimation() : who.Graphic);
        }

        private void Stand(Mobile who, in Stance at)
        {
            Feet feet = FeetOf(who);

            if (feet.Kind == PrintKind.None || _world.Tiles.HasCover(at.X, at.Y, at.Z) || who.TryGetSittingInfo(out _))
            {
                return;
            }

            Vector2 ahead = Ahead(at.Way), right = new Vector2(-ahead.Y, ahead.X) * feet.Wide;
            var middle = new Vector3(Tiles(new Vector2(0f, -UP)) + new Vector2(at.X, at.Y), at.Z);

            if (feet.Kind == PrintKind.Foot)
            {
                Press(middle, Standing(at.Way, false) * feet.Size, ahead, feet);
                Press(middle, Standing(at.Way, true) * feet.Size, ahead, feet);

                return;
            }

            // A beast's legs; a bird has but two.
            for (int legs = feet.Long > 0f ? -1 : 1; legs <= 1; legs += 2)
            {
                Press(middle, ahead * (legs * feet.Long) + right, ahead, feet);
                Press(middle, ahead * (legs * feet.Long) - right, ahead, feet);
            }
        }

        // Presses a foot into the snow, so many pixels on the screen from the middle of someone.
        private void Press(Vector3 middle, Vector2 offset, Vector2 ahead, in Feet feet)
        {
            (Vector3 at, Vector2 way) = Stray(middle, offset, ahead);
            Prints.Add(at, way, feet.Kind, feet.Size);
        }

        // No two alike, nor all in the same spots where everyone goes from tile to tile.
        private static (Vector3 At, Vector2 Way) Stray(Vector3 middle, Vector2 offset, Vector2 ahead)
        {
            (float sin, float cos) = MathF.SinCos(RandomHelper.GetValue(-12, 12) / 100f);
            Vector2 stray = new Vector2(RandomHelper.GetValue(-8, 8), RandomHelper.GetValue(-8, 8)) / 8f;

            return (middle + new Vector3(Tiles(offset + stray), 0f), new Vector2(ahead.X * cos - ahead.Y * sin, ahead.X * sin + ahead.Y * cos));
        }

        /// <summary>Someone on the move shows another frame of their walk, of so many. <paramref name="way"/>: their Direction.</summary>
        public void Frame(Mobile who, int frame, int frames, byte way)
        {
            bool weather = _on && (_snow || _rains || _pools), blood = _world.Blood.Marks(who);

            if (!weather && !blood || !Lands(frame, frames, out bool second))
            {
                return;
            }

            Feet feet = FeetOf(who);

            if (feet.Kind == PrintKind.None)
            {
                return;
            }

            weather = weather && !_world.Tiles.HasCover(who.X, who.Y, who.Z);

            // Offset is in pixels on the screen, on the way from one tile to the next.
            Vector3 at = new Vector3(Tiles(new Vector2(who.Offset.X, who.Offset.Y - UP)) + new Vector2(who.X, who.Y), who.Z + who.Offset.Z / 4f);
            bool runs = who.IsRunning || who.Steps.Count != 0 && who.Steps.Front().Run;
            Vector2 ahead = Ahead(way), step = feet.Kind == PrintKind.Foot ? Foot(way, runs, second) * feet.Size : Vector2.Zero;
            float bloody = blood ? _world.Blood.Step(who, at + new Vector3(Tiles(step), 0f)) : 0f;

            if (feet.Kind == PrintKind.Foot)
            {
                Land(step, IsFar(way, second));
            }
            else
            {
                // A leg in front and the one behind on the other side.
                var right = new Vector2(-ahead.Y, ahead.X) * (second ? -feet.Wide : feet.Wide);
                Vector2 front = ahead * feet.Long + right;
                Land(front, front.Y < -0.5f);
                Land(-front, front.Y > 0.5f);
            }

            void Land(Vector2 offset, bool far)
            {
                if (bloody > 0f)
                {
                    (Vector3 print, Vector2 points) = Stray(at, offset, ahead);
                    _world.Blood.Stains.AddPrint(print, points, feet.Kind, feet.Size, who.BloodyFeet.Colour, bloody);
                }

                if (!weather)
                {
                    return;
                }

                if (_snow)
                {
                    Press(at, offset, ahead, feet);
                }

                if (!_rains && !_pools)
                {
                    return;
                }

                Vector3 foot = at + new Vector3(Tiles(offset), 0f);
                TileMaterial ground = _world.Tiles.SurfaceMaterial(ParticleSystem.Tile(foot.X), ParticleSystem.Tile(foot.Y), (int)MathF.Ceiling(foot.Z));

                if (_rains || ground == TileMaterial.Stone)
                {

                    // Behind them, just over the ground; or before even their feet, which are drawn nearer than the rest (GameObject.DrawSplitAtFeet).
                    // It stays there as they go on: past it, or over it.
                    float over = ParticleSystem.Depth(foot.X, foot.Y, foot.Z), body = who.CalculateDepthZ() + 1f;
                    _particles.PlayAt(MaterialLibrary.Instance.Rules.IsSoft(ground) ? SOFT : SPLASH, foot, far ? Math.Min(over + ParticleSystem.UNDERFOOT, body - 0.1f) : Math.Max(over, body + GameObject.FEET_DEPTH + 0.1f));
                }
            }
        }

        /// <summary>
        /// Whether someone's own legs are before the foot that lands: always as they go away from the viewer, never as they come. To the
        /// side it is their second foot (see <see cref="_people"/>).
        /// </summary>
        internal static bool IsFar(byte way, bool second)
        {
            float down = Ahead(way).Y;

            return down < -0.1f || down < 0.1f && second;
        }

        /// <summary>Whether a foot comes down in this frame of a walk, and whether that is the second one: they land half a walk apart.</summary>
        internal static bool Lands(int frame, int frames, out bool second)
        {
            second = frame == frames / 2;

            return frames > 1 && (frame == 0 || second);
        }

        // From pixels on the screen to tiles on the ground.
        internal static Vector2 Tiles(Vector2 pixels) => new Vector2(pixels.Y + pixels.X, pixels.Y - pixels.X) / 44f;

        /// <summary>Which way on the screen someone faces, 1 long.</summary>
        internal static Vector2 Ahead(byte way)
        {
            // From Direction.North, straight up and to the right, on around by an eighth.
            (float sin, float cos) = MathF.SinCos(((way & 7) - 1) * MathF.PI / 4f);

            return new Vector2(cos, sin);
        }

        // Where people's feet land, in pixels from the middle of them, for the five ways their art faces: down, and on by an eighth
        // each to the left and up. First the left foot, then the right, walking and then running.
        private static readonly Vector2[] _people =
        {
            new(2.1f, 7.1f), new(-3.7f, 7.2f), new(-12.1f, 6.5f), new(-15.8f, 4.8f), new(-18.8f, 0.4f), new(-18.6f, -2f), new(-11.5f, -9.9f), new(-8.4f, -10.5f), new(0.8f, -12f), new(1.5f, -12f),
            new(4.1f, 3.2f), new(-5.5f, 2.2f), new(-14.7f, 2.7f), new(-18.1f, -1.1f), new(-23.7f, -4.7f), new(-20.6f, -8.9f), new(-19.8f, -13.4f), new(-10.3f, -14.1f), new(3.1f, -12.5f), new(0f, -12.6f)
        };

        // And where they have them while they stand.
        private static readonly Vector2[] _standing =
        {
            new(-5.5f, 0f), new(3.5f, -1f), new(-4f, -2f), new(2.5f, 0f), new(1.5f, 1f), new(-1.5f, -4f), new(-1f, 0f), new(5f, -3f), new(-2.5f, -1f), new(6f, -1f)
        };

        internal static Vector2 Foot(byte way, bool runs, bool second) => Turned(_people.AsSpan(runs ? 10 : 0, 10), way, second);

        private static Vector2 Standing(byte way, bool second) => Turned(_standing, way, second);

        private static Vector2 Turned(ReadOnlySpan<Vector2> feet, byte way, bool second)
        {
            // The other three ways are these turned over.
            int art = (way & 7) - 3;
            bool mirror = art < 0;
            art = Math.Abs(art);
            Vector2 foot = feet[art * 2 + (second ? 1 : 0)];

            return mirror ? new Vector2(-foot.X, foot.Y) : foot;
        }
    }

    /// <summary>What someone goes on: nothing that leaves a print, for most monsters.</summary>
    /// <param name="Long">How far the legs of a beast land before and behind the middle of it (pixels), and <paramref name="Wide"/> to the side.</param>
    internal readonly record struct Feet(PrintKind Kind, float Size, float Long, float Wide)
    {
        private static readonly Dictionary<ushort, Feet> _bodies = All();

        public static Feet Of(ushort body) => Mobile.IsHumanBody(body) ? new Feet(PrintKind.Foot, 1f, 0f, 0f) : _bodies.GetValueOrDefault(body);

        private static Dictionary<ushort, Feet> All()
        {
            var all = new Dictionary<ushort, Feet>();

            void Add(PrintKind kind, float size, float lengthways, float wide, params ushort[] bodies)
            {
                foreach (ushort body in bodies)
                {
                    all[body] = new Feet(kind, size, lengthways, wide);
                }
            }

            // Zombies, orcs, ratmen, lizardmen, skeletons, liches, mummies, headless ones, savages, juka, meer, brigands and mages.
            Add(PrintKind.Foot, 1f, 0f, 0f, 3, 7, 17, 24, 31, 33, 35, 36, 41, 42, 44, 45, 50, 56, 57, 78, 79, 124, 125, 126, 138, 139, 140, 142, 143, 147, 148, 154, 155, 181, 182,
                304, 305, 306, 400, 401, 744, 745, 764, 765, 766, 767, 770, 771, 772, 773, 987, 990, 991, 994);

            // Ogres, ettins, trolls, cyclopes, titans, golems, orc brutes, daemons.
            Add(PrintKind.Foot, 1.35f, 0f, 0f, 1, 2, 9, 10, 18, 40, 43, 53, 54, 55, 75, 76, 83, 84, 102, 135, 189, 307, 752);

            // Horses of all kinds, their ghosts aside; unicorns and ki-rin, centaurs.
            Add(PrintKind.Hoof, 1f, 13f, 3f, 101, 114, 116, 117, 118, 119, 120, 121, 122, 132, 177, 178, 179, 190, 200, 204, 226, 228, 291, 793);

            // Cows, bulls, gamans, minotaurs.
            Add(PrintKind.Cloven, 1.1f, 13f, 3.5f, 216, 231, 232, 233, 248, 262, 263, 280, 281);

            // Deer, llamas, goats, sheep and pigs.
            Add(PrintKind.Cloven, 0.85f, 11f, 2.5f, 220, 234, 237, 292);
            Add(PrintKind.Cloven, 0.75f, 7f, 2f, 88, 203, 207, 209, 223, 290);

            // Bears and gorillas; wolves, dogs and great cats; cats, rabbits, rats and ferrets.
            Add(PrintKind.Paw, 1.4f, 12f, 4f, 29, 167, 211, 212, 213);
            Add(PrintKind.Paw, 1f, 9f, 2.5f, 23, 25, 27, 34, 37, 63, 64, 65, 97, 98, 99, 127, 214, 215, 217, 225, 246, 250, 277);
            Add(PrintKind.Paw, 0.65f, 4f, 1.5f, 201, 205, 238, 278, 279);

            // Birds that walk, and what is ridden like one.
            Add(PrintKind.Claw, 1.2f, 0f, 3f, 187, 188, 210, 218, 219, 243);
            Add(PrintKind.Claw, 0.7f, 0f, 1.5f, 208, 254);

            return all;
        }
    }
}
