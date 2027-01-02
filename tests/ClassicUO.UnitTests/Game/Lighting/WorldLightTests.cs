// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text.Json;
using ClassicUO.Game.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // The sun's way across the sky and its shadow map's view, relief from art, and the switches.
    public class WorldLightTests
    {
        [Fact]
        public void TheSunRisesInTheEastPassesSouthAndSetsInTheWest()
        {
            Vector3 morning = SunShadows.Toward(ObjectShadows.SUNRISE, false);
            Vector3 noon = SunShadows.Toward((ObjectShadows.SUNRISE + ObjectShadows.SUNSET) / 2f, false);
            Vector3 evening = SunShadows.Toward(ObjectShadows.SUNSET, false);

            morning.X.Should().BeGreaterThan(0.8f);
            noon.Y.Should().BeGreaterThan(0.5f);
            evening.X.Should().BeLessThan(-0.8f);
            noon.Z.Should().BeGreaterThan(morning.Z);

            foreach (Vector3 v in new[] { morning, noon, evening, SunShadows.Toward(null, false), SunShadows.Toward(0f, false), SunShadows.Toward(3f, true) })
            {
                v.Length().Should().BeApproximately(1f, 0.001f);
                (v.Z / MathF.Sqrt(v.X * v.X + v.Y * v.Y)).Should().BeGreaterThan(0.5f, "no shadow is more than twice as long as the thing");
            }
        }

        [Fact]
        public void TheShippedFileSaysWhatTheClientDoesByItself()
        {
            string directory = AppContext.BaseDirectory;

            while (directory != null && !Directory.Exists(Path.Combine(directory, "src", "ClassicUO.Client")))
            {
                directory = Path.GetDirectoryName(directory);
            }

            directory.Should().NotBeNull();
            string text = File.ReadAllText(Path.Combine(directory, "src", "ClassicUO.Client", "Data", "Lighting", ShapeLighting.FILE_NAME));
            ShapeLightingSettings shipped = JsonSerializer.Deserialize(text, LightingJsonContext.Default.ShapeLightingSettings);

            shipped.World.Should().BeEquivalentTo(new WorldLightSettings());
        }
    }
}
