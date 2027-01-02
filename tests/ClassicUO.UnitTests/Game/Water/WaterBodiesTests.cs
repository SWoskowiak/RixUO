// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.Water;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Water
{
    // Water left unpainted is a pond, a lake or the sea by how much of it there is.
    public class WaterBodiesTests
    {
        private static List<(int first, int tiles)> Found(params string[] rows)
        {
            var found = new List<(int first, int tiles)>();
            WaterBodies.Find(string.Concat(rows).Select(c => c == '~').ToArray(), rows[0].Length, rows.Length, found);

            return found;
        }

        [Fact]
        public void TilesThatTouchAlongTheirSidesAreOneBody()
        {
            Found("~..~", "....", "~~~~").Should().BeEquivalentTo(new[] { (0, 1), (3, 1), (8, 4) });

            // Corners do not join.
            Found("~.", ".~").Should().HaveCount(2);
        }
    }
}
