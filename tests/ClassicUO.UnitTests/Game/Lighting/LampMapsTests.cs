// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Lighting;
using ClassicUO.Renderer.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    public class LampMapsTests
    {
        private const int SIZE = 128;
        private const float FRAME = 0.1f, RADIUS = 264f; // a lamp post's

        private readonly LampMaps _maps = new LampMaps();
        private readonly byte[] _lights = Filled(255), _heights = Filled(0), _centres = Filled(0), _openings = Filled(0);
        private static readonly Vector3 Lamp = new Vector3(64.2f, 60f, 18f);
        private static readonly Vector2 Centre = new Vector2(64f, 64f);

        private static byte[] Filled(byte with)
        {
            var bytes = new byte[SIZE * SIZE * 4];
            System.Array.Fill(bytes, with);

            return bytes;
        }

        // A frame with one light: its map, and whether one was made for the next.
        private (Vector4 map, bool made) Frame(Vector3 at)
        {
            _maps.Begin(_lights, _heights, _centres, _openings, 0, 0, SIZE, (0f, 0.3f), FRAME);
            Vector4 map = _maps.Find(at, 0.3f, 0.03f, RADIUS, Centre);

            return (map, _maps.TryMake(Centre, (x, y, z) => 0, out _));
        }

        private int FramesUntilMade(Vector3 at)
        {
            for (int i = 1; i < 20; i++)
            {
                if (Frame(at).made)
                {
                    return i;
                }
            }

            return 0;
        }

        [Fact]
        public void ALampThatStaysGetsAMapOnce()
        {
            FramesUntilMade(Lamp).Should().BeInRange(5, 6);
            (Vector4 map, bool made) = Frame(Lamp);
            made.Should().BeFalse();
            map.Z.Should().Be(4f);

            // The corner of its square, 8 tiles before the lamp's tile, is cell 0.
            (map.X + (55.5f - Centre.X) * map.Z).Should().Be(0f);
            (map.Y + (51.5f - Centre.Y) * map.Z).Should().Be(0f);
        }

        [Fact]
        public void LightsThatMoveGetNoneAndLeaveTheOthersTheirs()
        {
            FramesUntilMade(Lamp);

            for (int i = 0; i < LampMapPage.SQUARES * 3; i++)
            {
                (Vector4 map, bool made) = Frame(new Vector3(50f + i * 0.01f, 64f, 8f));
                map.Should().Be(Vector4.Zero);
                made.Should().BeFalse();
            }

            Frame(Lamp).map.Z.Should().BeGreaterThan(0f);
        }

        [Fact]
        public void OnlyAChangeNearbyMakesItAnew()
        {
            FramesUntilMade(Lamp);

            _lights[(20 * SIZE + 20) * 4] = 0; // a door far off
            _lights[(60 * SIZE + 62) * 4 + 3] = 1; // and only how far off the nearest wall is
            Frame(Lamp).map.Z.Should().BeGreaterThan(0f);

            _lights[(60 * SIZE + 62) * 4] = 0; // one beside it
            Frame(Lamp).map.Should().Be(Vector4.Zero, "what it knew no longer holds, from the very frame");
            FramesUntilMade(Lamp).Should().BeInRange(1, 2);
            Frame(Lamp).map.Z.Should().BeGreaterThan(0f);
        }
    }
}
