// SPDX-License-Identifier: BSD-2-Clause

using System.Linq;
using ClassicUO.Renderer;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class PixelPickerTests
    {
        private static uint[] Pixels(params string[] rows) => string.Concat(rows).Select(c => c == '#' ? 0xFF808080u : 0u).ToArray();

        private static string[] Picked(uint[] pixels, int width, int height)
        {
            var picker = new PixelPicker();
            picker.Set(1, width, height, pixels);

            return Enumerable.Range(0, height).Select(y => string.Concat(Enumerable.Range(0, width).Select(x => picker.Get(1, x, y) ? '#' : '.'))).ToArray();
        }

        [Fact]
        public void AMeshIsPickedAsOneSolidShape()
        {
            string[] mesh =
            {
                ".........",
                ".........",
                "..#.#.#..",
                "...#.#...",
                "..#.#.#..",
                ".........",
                "........."
            };

            uint[] pixels = Pixels(mesh);
            Picked(pixels, 9, 7).Should().Equal(mesh, "as it is, the mouse falls through the holes");
            Picked(PixelPicker.Grow(pixels, 9, 7), 9, 7).Should().Equal(
                ".........",
                ".#######.",
                ".#######.",
                ".#######.",
                ".#######.",
                ".#######.",
                ".........");
            pixels.Should().Equal(Pixels(mesh), "what is drawn stays as it was");
        }

        [Fact]
        public void GrowingStopsAtTheEdgesOfTheArt()
        {
            Picked(PixelPicker.Grow(Pixels("#...", "....", "...#"), 4, 3), 4, 3).Should().Equal("##..", "####", "..##");
        }
    }
}
