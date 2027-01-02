// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Data;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class FootstepsTests
    {
        [Fact]
        public void EachFootLandsAheadOnceInAWalk()
        {
            int first = 0, others = 0;

            for (int frame = 0; frame < 10; frame++)
            {
                if (Footsteps.Lands(frame, 10, out bool second))
                {
                    (first, others) = second ? (first, others + 1) : (first + 1, others);
                }
            }

            (first, others).Should().Be((1, 1));

            for (byte way = 0; way < 8; way++)
            {
                Vector2 ahead = Footsteps.Ahead(way), foot = Footsteps.Foot(way, false, false);
                Vector2.Dot(ahead, foot).Should().BeGreaterThan(5f, "{0} is where they go", (Direction)way);
            }

            // North is up and to the right on the screen, and a tile that way 22 pixels each.
            Vector2 north = Footsteps.Tiles(new Vector2(22f, -22f));
            (north.X, north.Y).Should().Be((0f, -1f));
            Footsteps.Ahead((byte)Direction.North).X.Should().BePositive();
        }

        [Theory]
        [InlineData(Direction.Up, true, true)]
        [InlineData(Direction.North, true, true)]
        [InlineData(Direction.Down, false, false)]
        [InlineData(Direction.Left, false, true)]
        [InlineData(Direction.Right, false, true)]
        internal void FeetOnTheFarSideAreBehindTheLegs(Direction way, bool first, bool second)
        {
            (Footsteps.IsFar((byte)way, false), Footsteps.IsFar((byte)way, true)).Should().Be((first, second));
        }

        [Theory]
        [InlineData(400, PrintKind.Foot)]
        [InlineData(17, PrintKind.Foot)]
        [InlineData(200, PrintKind.Hoof)]
        [InlineData(234, PrintKind.Cloven)]
        [InlineData(212, PrintKind.Paw)]
        [InlineData(12, PrintKind.None)] // a dragon
        public void BodiesLeaveTheirOwnPrints(ushort body, PrintKind kind) => Feet.Of(body).Kind.Should().Be(kind);

        [Fact]
        public void OnlyNewPrintsAreSentAndTheOldestGiveWay()
        {
            var prints = new SnowPrints();

            void Add(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    prints.Add(Vector3.Zero, Vector2.UnitX, PrintKind.Foot, 1f);
                }
            }

            Add(SnowPrints.MOST - 1);
            prints.Unsent(out int first, out int count).Should().BeTrue();
            (first, count).Should().Be((0, SnowPrints.MOST - 1));
            prints.Unsent(out _, out _).Should().BeFalse();

            // Round the end of the ring: in two pieces.
            Add(3);
            prints.Count.Should().Be(SnowPrints.MOST);
            prints.Unsent(out first, out count).Should().BeTrue();
            (first, count).Should().Be((SnowPrints.MOST - 1, 1));
            prints.Unsent(out first, out count).Should().BeTrue();
            (first, count).Should().Be((0, 2));

            prints.Fill(1f);
            prints.IsEmpty.Should().BeTrue("all have filled up");
        }
    }
}
