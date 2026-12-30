// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.GameObjects
{
    /// <summary>
    /// The build of a creature on screen, in pixels: how high it is held off the ground (in a saddle, on wings), how
    /// tall it is from there and how wide.
    /// </summary>
    internal readonly record struct Body(float Rise, float Height, float Width)
    {
        public static readonly Body Person = new Body(0f, 60f, 30f);

        /// <summary>Height over the ground of the part to hit: the chest of a person, the trunk of a beast.</summary>
        public float Middle => Rise + Height * 0.57f;

        /// <summary>
        /// The build from the creature's standing picture, as the nameplates take it, so it does not change with
        /// what it is doing.
        /// </summary>
        public static Body Of(Mobile mobile)
        {
            if (Client.Game?.UO?.Animations == null)
            {
                return Person;
            }

            Client.Game.UO.Animations.GetAnimationDimensions(
                0,
                mobile.GetGraphicForAnimation(),
                0,
                0,
                false,
                0,
                out _,
                out int centerY,
                out int width,
                out int height
            );

            float rise = mobile.IsMounted ? 22f : mobile.IsGargoyle && mobile.IsFlying ? 44f : 0f;

            return new Body(rise, Math.Max(8f, height + centerY), Math.Max(8f, width));
        }
    }

    /// <summary>Where projectiles start, and how they move on screen.</summary>
    internal static class ProjectileFlight
    {
        // Ends a little short of the middle of the target, with the point in it.
        private const float SHORT_OF_GOAL = 8f;

        /// <summary>The middle of a tile at that height on screen, the camera left out.</summary>
        public static Vector2 OnScreen(Vector3 world)
        {
            return new Vector2((world.X - world.Y) * 22f, (world.X + world.Y) * 22f - world.Z * 4f);
        }

        /// <summary>
        /// From the feet to the hands of someone shooting that way: at chest height, held out toward the target.
        /// Never past the target, which may be right in front.
        /// </summary>
        public static Vector2 Hands(Body body, Vector2 way)
        {
            Vector2 hands = new Vector2(0f, -(body.Rise + body.Height * 0.62f));
            way -= hands;
            float distance = way.Length();

            if (distance < 1f)
            {
                return hands;
            }

            float reach = Math.Min(Math.Clamp(body.Width * 0.4f, 8f, 40f), distance * 0.4f);

            return hands + way * (reach / distance);
        }

        /// <summary>
        /// The part of the remaining way to go this frame. <paramref name="arrived"/> once it is there, so its
        /// last frame shows it in the target however fast it flies.
        /// </summary>
        public static float Step(float distance, float step, out bool arrived)
        {
            float left = distance - SHORT_OF_GOAL;
            arrived = left <= step;

            return arrived ? Math.Max(0f, left) / Math.Max(1f, distance) : step / distance;
        }

        /// <summary>The average place of the pixels that are there.</summary>
        public static Vector2 MiddleOf(int width, int height, Func<int, int, bool> pixel)
        {
            Vector2 sum = Vector2.Zero;
            int count = 0;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pixel(x, y))
                    {
                        sum += new Vector2(x + 0.5f, y + 0.5f);
                        count++;
                    }
                }
            }

            return count == 0 ? new Vector2(width * 0.5f, height * 0.5f) : sum / count;
        }
    }
}
