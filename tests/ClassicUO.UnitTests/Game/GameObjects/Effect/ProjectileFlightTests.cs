using System;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects.Effect
{
    using Mobile = ClassicUO.Game.GameObjects.Mobile;

    public class ProjectileFlightTests
    {
        private static readonly Body _dragon = new Body(0f, 170f, 180f);

        [Theory]
        [InlineData(220f, 0f)]
        [InlineData(-220f, 0f)]
        [InlineData(0f, 220f)]
        [InlineData(0f, -220f)]
        public void ItStartsAtChestHeightTowardTheTarget(float x, float y)
        {
            Vector2 way = new Vector2(x, y - Body.Person.Middle);
            Vector2 hands = ProjectileFlight.Hands(Body.Person, way);

            Assert.InRange(hands.Y, -60f, -20f);
            Assert.True(Vector2.Distance(hands, way) < Vector2.Distance(new Vector2(0f, -37f), way));
        }

        [Fact]
        public void ARiderAndADragonShootFromHigherUp()
        {
            Vector2 way = new Vector2(220f, 0f);
            Vector2 person = ProjectileFlight.Hands(Body.Person, way);

            Assert.True(ProjectileFlight.Hands(Body.Person with { Rise = 22f }, way).Y < person.Y - 15f);
            Assert.True(ProjectileFlight.Hands(_dragon, way).Y < person.Y - 30f);
        }

        [Fact]
        public void ItNeverStartsPastATargetRightInFront()
        {
            Vector2 way = new Vector2(22f, 22f - Body.Person.Middle);
            Vector2 hands = ProjectileFlight.Hands(_dragon with { Height = 60f }, way);

            Assert.True(hands.X < way.X * 0.5f);
        }

        [Theory]
        [InlineData(5f)]
        [InlineData(30f)]
        [InlineData(500f)]
        public void ItAlwaysGetsThereAndEndsInTheTarget(float step)
        {
            float distance = 200f;
            bool arrived = false;

            for (int i = 0; i < 100 && !arrived; i++)
            {
                distance -= distance * ProjectileFlight.Step(distance, step, out arrived);
            }

            Assert.True(arrived);
            Assert.InRange(distance, 7.9f, 8.1f);
        }

        [Fact]
        public void AStrayPixelHardlyMovesTheMiddleOfAPicture()
        {
            // like the arrow: a shaft across the picture and one pixel in the corner
            Vector2 middle = ProjectileFlight.MiddleOf(44, 44, (x, y) => x == 0 && y == 0 || x >= 10 && x < 34 && y >= 19 && y < 23);

            Assert.InRange(middle.X, 21f, 22.5f);
            Assert.InRange(middle.Y, 20f, 21.5f);
            Assert.Equal(new Vector2(22f, 5f), ProjectileFlight.MiddleOf(44, 10, (_, _) => false));
        }

        [Theory]
        [InlineData(10, 0, 0)]
        [InlineData(-10, 0, 0)]
        [InlineData(0, 10, 0)]
        [InlineData(0, -10, 0)]
        [InlineData(6, 6, 20)] // up on a wall
        [InlineData(0, 0, 0)]
        public void AnArrowFliesFromTheShooterToTheTargetsBody(int dx, int dy, int dz)
        {
            World world = new World();
            Place(world, 1, 100, 100, 0);
            Mobile target = Place(world, 2, 100 + dx, 100 + dy, dz);
            GameEffect arrow = Shoot(world, 1, 2);

            Vector2 start = At(arrow);
            Assert.InRange(ProjectileFlight.OnScreen(new Vector3(100, 100, 0)).Y - start.Y, 15f, 60f);

            Vector2 body = ProjectileFlight.OnScreen(new Vector3(target.X, target.Y, target.Z)) - new Vector2(0f, Body.Person.Middle);
            Vector2 last = Fly(arrow);

            Assert.True(arrow.IsDestroyed);
            Assert.InRange(Vector2.Distance(last, body), 0f, 9f);
        }

        [Fact]
        public void AnArrowFollowsATargetThatRuns()
        {
            World world = new World();
            Place(world, 1, 100, 100, 0);
            Mobile target = Place(world, 2, 108, 100, 0);
            GameEffect arrow = Shoot(world, 1, 2);
            arrow.Update();
            target.SetInWorldTile(108, 104, 0);

            Vector2 body = ProjectileFlight.OnScreen(new Vector3(108, 104, 0)) - new Vector2(0f, Body.Person.Middle);
            Assert.InRange(Vector2.Distance(Fly(arrow), body), 0f, 9f);
        }

        private static Mobile Place(World world, uint serial, int x, int y, int z)
        {
            Mobile mobile = world.GetOrCreateMobile(serial);
            mobile.Graphic = 0x0190;
            mobile.X = (ushort)x;
            mobile.Y = (ushort)y;
            mobile.Z = (sbyte)z;

            return mobile;
        }

        private static GameEffect Shoot(World world, uint from, uint to)
        {
            var effects = new ClassicUO.Game.Managers.EffectManager(world);
            Mobile a = world.Mobiles.Get(from), b = world.Mobiles.Get(to);
            effects.CreateEffect(GraphicEffectType.Moving, from, to, 0x0F42, 0, a.X, a.Y, a.Z, b.X, b.Y, b.Z, 5, 0, false, false, false, GraphicEffectBlendMode.Normal);

            return (GameEffect)effects.Items;
        }

        private static Vector2 At(GameEffect e) => ProjectileFlight.OnScreen(new Vector3(e.X, e.Y, e.Z)) + new Vector2(e.Offset.X, e.Offset.Y);

        private static Vector2 Fly(GameEffect arrow)
        {
            float delta = Time.Delta;
            Time.Delta = 0.016f;
            Vector2 last = At(arrow);

            for (int i = 0; i < 500 && !arrow.IsDestroyed; i++)
            {
                last = At(arrow);
                arrow.Update();
            }

            Time.Delta = delta;

            return last;
        }
    }
}
