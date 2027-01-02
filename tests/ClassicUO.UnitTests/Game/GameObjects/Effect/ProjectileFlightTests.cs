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
        [Theory]
        [InlineData(10, 0, 0)]
        [InlineData(-10, 0, 0)]
        [InlineData(0, 10, 0)]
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
