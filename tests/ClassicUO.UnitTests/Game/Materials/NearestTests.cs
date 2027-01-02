using System;
using ClassicUO.Game.Materials;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    public class NearestTests
    {
        [Fact]
        public void EveryTileKnowsHowFarTheNearestThingIs()
        {
            const int SIZE = 16;
            var things = new[] { (X: 3, Y: 2), (X: 12, Y: 9), (X: 0, Y: 15) };
            var away = new byte[SIZE * SIZE];
            Array.Fill(away, (byte)255);

            foreach ((int x, int y) in things)
            {
                away[y * SIZE + x] = 0;
            }

            Nearest.Fill(away, SIZE);

            for (int y = 0; y < SIZE; y++)
            {
                for (int x = 0; x < SIZE; x++)
                {
                    int least = 255;

                    foreach ((int tx, int ty) in things)
                    {
                        least = Math.Min(least, Math.Max(Math.Abs(x - tx), Math.Abs(y - ty)));
                    }

                    Assert.Equal(least, away[y * SIZE + x]);
                }
            }
        }
    }
}
