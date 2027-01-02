// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Water
{
    /// <summary>
    /// The long soft bands that drift down rivers (shaders/Water.fxh River): a patch of them, along x the way the water
    /// flows, that goes on without a seam on all sides.
    /// </summary>
    internal static class RiverBands
    {
        /// <summary>Tiles the patch is long and wide. The bands go a whole number of its lengths in <see cref="WaterView.LOOP"/>.</summary>
        public const int LONG = 64, WIDE = 40;

        /// <summary>Texels of it, each way.</summary>
        public const int COLUMNS = LONG * 4, ROWS = WIDE * 8;

        private const int SEED = 5;

        // Bands to the length and the width of the patch: broad ones, and fainter narrow ones in them.
        private const int BROAD_LONG = 16, BROAD_WIDE = 44, FINE_LONG = 32, FINE_WIDE = 108;
        private const float FINE = 0.4f;

        /// <summary>Red: how light a band is, 0 to 255.</summary>
        public static Color[] Build()
        {
            var random = new Random(SEED);
            float[] broad = Lattice(random, BROAD_LONG * BROAD_WIDE), fine = Lattice(random, FINE_LONG * FINE_WIDE);
            var patch = new Color[COLUMNS * ROWS];

            for (int i = 0; i < patch.Length; i++)
            {
                float x = (i % COLUMNS + 0.5f) / COLUMNS, y = (i / COLUMNS + 0.5f) / ROWS;
                float band = Noise(broad, BROAD_LONG, BROAD_WIDE, x, y) * (1f - FINE) + Noise(fine, FINE_LONG, FINE_WIDE, x, y) * FINE;
                patch[i] = new Color((byte)MathF.Round(band * 255f), (byte)0, (byte)0, (byte)255);
            }

            return patch;
        }

        private static float[] Lattice(Random random, int cells)
        {
            var values = new float[cells];

            for (int i = 0; i < cells; i++)
            {
                values[i] = random.NextSingle();
            }

            return values;
        }

        private static float Noise(float[] lattice, int columns, int rows, float x, float y)
        {
            x *= columns;
            y *= rows;
            int cx = (int)x, cy = (int)y, right = (cx + 1) % columns, below = (cy + 1) % rows;
            float fx = Smooth(x - cx), fy = Smooth(y - cy);
            cx %= columns;
            cy %= rows;

            return MathHelper.Lerp(MathHelper.Lerp(lattice[cy * columns + cx], lattice[cy * columns + right], fx), MathHelper.Lerp(lattice[below * columns + cx], lattice[below * columns + right], fx), fy);
        }

        private static float Smooth(float f) => f * f * (3f - 2f * f);
    }
}
