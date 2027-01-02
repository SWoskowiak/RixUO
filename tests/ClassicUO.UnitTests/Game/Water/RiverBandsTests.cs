// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Water;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Water
{
    // The bands drift for hours over rivers of any size, so neither their patch nor their time may show an end.
    public class RiverBandsTests
    {
        private const int COLUMNS = RiverBands.COLUMNS, ROWS = RiverBands.ROWS;

        [Fact]
        public void TheShaderGoesByTheSamePatch()
        {
            string shader = File.ReadAllText(Path.Combine(Here(), "..", "..", "..", "..", "src", "ClassicUO.Renderer", "shaders", "Water.fxh"));
            shader.Should().Contain($"along / {RiverBands.LONG}.0, across / {RiverBands.WIDE}.0");

            // Whole patches in the time all of it starts over.
            foreach (string name in new[] { "FLOW_SLOW", "FLOW_FAST" })
            {
                string line = shader.Split('\n').Single(l => l.StartsWith($"#define {name} "));
                double tiles = double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[2], CultureInfo.InvariantCulture);
                (tiles % RiverBands.LONG).Should().Be(0);
                tiles.Should().BeGreaterThan(0);
            }
        }

        private static string Here([CallerFilePath] string here = null) => Path.GetDirectoryName(here);
    }
}
