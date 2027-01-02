// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using ClassicUO.Game.Water;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Water
{
    public class WaveFieldTests
    {
        // All that moves comes round after the same time.
        [Fact]
        public void TheShadersLoopAsLongAsTheClient()
        {
            string water = Shader("Water.fxh"), swamp = Shader("Swamp.fxh");
            (WaterView.LOOP / WaveField.LOOP).Should().BeApproximately(Math.Round(WaterView.LOOP / WaveField.LOOP), 1e-5);
            Number(water, "WATER_LOOP").Should().Be(WaterView.LOOP);
            Number(water, "PATCH").Should().Be(WaveField.TILES);
            (Number(water, "WAVE_TIME") * Number(water, "CYCLE")).Should().BeApproximately(WaterView.LOOP, 1e-6);
            (Number(swamp, "BUBBLES_EVERY") * Number(swamp, "BUBBLES_ROUND")).Should().BeApproximately(WaterView.LOOP, 1e-6);
            Number(swamp, "RINGS").Should().Be(ClassicUO.Renderer.Lighting.WorldLightRenderer.RINGS);
            Number(swamp, "PATH").Should().Be(ClassicUO.Renderer.Lighting.WorldLightRenderer.PATHS);
            Number(swamp, "WADERS").Should().Be(ClassicUO.Renderer.Lighting.WorldLightRenderer.WADERS);
        }

        private static double Number(string shader, string name)
        {
            string line = shader.Split('\n').Single(l => l.StartsWith($"#define {name} "));

            return double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[2], System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Shader(string file, [System.Runtime.CompilerServices.CallerFilePath] string here = null) =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(here), "..", "..", "..", "..", "src", "ClassicUO.Renderer", "shaders", file));
    }
}
