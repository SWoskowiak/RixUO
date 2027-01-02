// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>
    /// The last quads of a kind that were made. They stay on the graphics card as they are, which also works out how old each is:
    /// only a new one is work.
    /// </summary>
    public abstract class QuadRing<T> where T : unmanaged, IVertexType
    {
        private protected static readonly Vector2[] Around = { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f) };

        private readonly int _most;

        // Where the next one goes, and how many of those before it have not been sent.
        private int _next, _unsent;

        private protected QuadRing(int most)
        {
            _most = most;
            Corners = new T[most * 4];
        }

        internal T[] Corners { get; }

        /// <summary>How many there are, those whose time is over too.</summary>
        public int Count { get; private set; }

        public bool IsEmpty => Count == 0;

        /// <summary>The four corners of a new one; of more than fit the oldest goes.</summary>
        private protected Span<T> Next()
        {
            Span<T> corners = Corners.AsSpan(_next * 4, 4);
            _next = (_next + 1) % _most;
            Count = Math.Min(Count + 1, _most);
            _unsent = Math.Min(_unsent + 1, _most);

            return corners;
        }

        public virtual void Clear() => (_next, _unsent, Count) = (0, 0, 0);

        /// <summary>The next quads in a row to send; false when there are no more.</summary>
        internal bool Unsent(out int first, out int count)
        {
            first = (_next - _unsent + _most) % _most;
            count = Math.Min(_unsent, _most - first);
            _unsent -= count;

            return count != 0;
        }

        /// <summary>Sends the new ones, or all to a card that has none of them yet.</summary>
        internal unsafe DynamicVertexBuffer Send(GraphicsDevice device, ref DynamicVertexBuffer buffer)
        {
            if (buffer == null)
            {
                buffer = new DynamicVertexBuffer(device, typeof(T), _most * 4, BufferUsage.WriteOnly);
                _unsent = Count;
            }

            while (Unsent(out int first, out int count))
            {
                fixed (T* p = Corners)
                {
                    buffer.SetDataPointerEXT(first * 4 * sizeof(T), (IntPtr)(p + first * 4), count * 4 * sizeof(T), SetDataOptions.NoOverwrite);
                }
            }

            return buffer;
        }
    }
}
