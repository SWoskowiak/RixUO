// SPDX-License-Identifier: BSD-2-Clause

using System.Linq;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Water;
using ClassicUO.UnitTests.Game.Materials;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Water
{
    // Whoever wades through a swamp shoves the duckweed aside along the way they went.
    public class SwampLifeTests
    {
        private const float FRAME = 1f / 60f, SPEED = 2.5f;
        private const uint WHO = 7;

        private readonly SwampLife _life;
        private readonly Vector4[] _paths = new Vector4[24], _rings = new Vector4[24], _waders = new Vector4[12];
        private double _now = 100;

        public SwampLifeTests()
        {
            var library = new MaterialLibrary(directory: "unused", data: new MountainSnowTests.Data());
            library.Apply(MaterialRulesTests.ShippedSettings());
            var shore = new ShoreMap(64);

            // A swamp up to x 1020, and dry land past it.
            shore.Read(ShoreMap.CornerFor(1000, 1000, 64), (int x, int y, out ushort g, out sbyte z) =>
            {
                (g, z) = (x < 1020 ? (ushort)0x3DE9 : (ushort)3, 0);

                return true;
            }, (bx, by, into) => { }, library, null, null);
            _life = new SwampLife { Shore = shore };
        }

        private void At(float x, float y, uint who = WHO, float z = 0f)
        {
            _now += FRAME;
            _life.Begin(_now);
            _life.See(who, new Vector3(x, y, z));
            _life.End();
        }

        private void Walk(Vector2 from, Vector2 to)
        {
            int frames = (int)(Vector2.Distance(from, to) / SPEED / FRAME);

            for (int i = 0; i <= frames; i++)
            {
                Vector2 at = Vector2.Lerp(from, to, i / (float)frames);
                At(at.X, at.Y);
            }
        }

        private Vector4[] Path()
        {
            _life.FillPaths(_paths, new Vector2(1000f, 1000f));

            return _paths.Where(p => p.W >= 0f).ToArray();
        }

        [Fact]
        public void WhereSomeoneStandsStaysClearAndTheWayThereCloses()
        {
            Walk(new Vector2(1000, 1000), new Vector2(1005, 1000));

            for (int i = 0; i < 180; i++)
            {
                At(1005, 1000);
            }

            Vector4[] path = Path();
            path[0].Should().Be(new Vector4(5f, 0f, 0f, 1f));
            path[1].X.Should().Be(5f);
            path[1].Z.Should().BeApproximately(3f, 0.1f);
            path.Last().Z.Should().BeApproximately(5f, 0.2f);

            for (int i = 0; i < 60 * 12; i++)
            {
                At(1005, 1000);
            }

            Path().Should().OnlyContain(p => p.X == 5f);
        }

        [Fact]
        public void TheWayThereStaysOpenWhenSomeoneStepsAshoreAndBackIn()
        {
            Walk(new Vector2(1014, 1000), new Vector2(1021, 1000));
            Walk(new Vector2(1021, 1000), new Vector2(1018, 1000));

            Vector4[] path = Path();
            path.Should().Contain(p => p.X == 14f && p.W == 0f, "where they came from has not closed yet");
            path.Should().Contain(p => p.Z == 0f && p.X < 18.1f, "and they are back in it");
        }

        [Fact]
        public void WithTooManyWaysOnlyWhatIsOldestIsLeftOut()
        {
            // To and fro, with more turns than there is room for.
            for (int i = 0; i < 40; i++)
            {
                Walk(new Vector2(1000 + i % 2 * 0.5f, 1000 + i * 0.1f), new Vector2(1000.5f - i % 2 * 0.5f, 1000.1f + i * 0.1f));
            }

            Vector4[] path = Path();
            path.Length.Should().BeInRange(20, 23);
            path.Select(p => p.Z).Should().BeInAscendingOrder();
            path.Last().Z.Should().BeGreaterThan(3f);
        }
    }
}
