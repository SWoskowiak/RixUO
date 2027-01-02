// SPDX-License-Identifier: BSD-2-Clause

using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>The roof of a street lamp in its art, for the snow on it.</summary>
    /// <param name="Across">Its middle, in pixels right of the middle of the lamp's tile.</param>
    /// <param name="Up">How far its widest row is over that, in pixels.</param>
    /// <param name="Half">Half as wide as it is there.</param>
    /// <param name="Front">How much further down its eaves come in front: a lot where a corner points at the viewer.</param>
    /// <param name="High">How high the snow heaps up on it at most: the tip stays out.</param>
    public readonly record struct LampRoof(float Across, float Up, float Half, float Front, float High);

    /// <summary>The street lamps in view, for snow to lie on their roofs (WorldLight.fx CapTechnique). Filled anew each frame.</summary>
    public sealed class SnowCaps
    {
        public const int MOST = 128;

        private static readonly Vector2[] _corners = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };

        internal PrintVertex[] Corners { get; } = new PrintVertex[MOST * 4];

        public int Count { get; private set; }

        /// <summary>Adds the lamp on a tile (x, y, z).</summary>
        public void Add(Vector3 at, in LampRoof roof)
        {
            if (Count == MOST)
            {
                return;
            }

            for (int i = 0; i < 4; i++)
            {
                Corners[Count * 4 + i] = new PrintVertex { World = new Vector4(at, roof.High), Shape = new Vector4(roof.Across, -roof.Up, roof.Half, roof.Front), Corner = _corners[i] };
            }

            Count++;
        }

        public void Clear() => Count = 0;
    }
}
