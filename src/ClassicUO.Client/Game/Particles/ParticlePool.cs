// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Struct-of-arrays particle storage with a fixed capacity. Spawning and killing are O(1)
    /// (kills swap the last particle into the hole), and nothing is allocated after construction.
    /// </summary>
    internal sealed class ParticlePool
    {
        public const byte FLAG_RESTING = 1;
        public const byte FLAG_LIGHT = 2;

        public readonly int Capacity;
        public int Count;

        // World position (tiles, tiles, z) and velocity (per second).
        public readonly float[] X, Y, Z, VX, VY, VZ;
        public readonly float[] Age, Life, Size, Rotation, Spin, Random;

        // Orbit centre (tiles) and turn rate (radians per second).
        public readonly float[] CX, CY, Orbit;
        public readonly int[] Slot;
        public readonly byte[] Flags;

        /// <summary>
        /// Height of whatever covers the particle's effect (an item's floor above or roof; float.MaxValue
        /// for none). The particle is hidden while that cover is drawn, see ParticleSystem.SetCover.
        /// </summary>
        public readonly float[] Cover;

        /// <summary>The depth it is drawn at; not a number for most, which go by their place.</summary>
        public readonly float[] Depth;

        /// <summary>Multiplies its colour: white for most.</summary>
        public readonly Color[] Tint;

        /// <summary>
        /// Height of the object the particle's effect belongs to (float.MaxValue for none), and how high the
        /// particle goes with it: under that it shows whenever the object does, see ParticleSystem.CutZ.
        /// </summary>
        public readonly float[] ObjectZ, ObjectTop;

        public ParticlePool(int capacity)
        {
            Capacity = Math.Max(1, capacity);
            X = new float[Capacity];
            Y = new float[Capacity];
            Z = new float[Capacity];
            VX = new float[Capacity];
            VY = new float[Capacity];
            VZ = new float[Capacity];
            Age = new float[Capacity];
            Life = new float[Capacity];
            Size = new float[Capacity];
            Rotation = new float[Capacity];
            Spin = new float[Capacity];
            Random = new float[Capacity];
            CX = new float[Capacity];
            CY = new float[Capacity];
            Orbit = new float[Capacity];
            Slot = new int[Capacity];
            Flags = new byte[Capacity];
            Cover = new float[Capacity];
            Tint = new Color[Capacity];
            Depth = new float[Capacity];
            ObjectZ = new float[Capacity];
            ObjectTop = new float[Capacity];
        }

        public bool IsFull => Count >= Capacity;

        /// <summary>Returns the index of a new particle, or -1 when the pool is full.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Spawn()
        {
            if (Count >= Capacity)
            {
                return -1;
            }

            int i = Count++;
            Flags[i] = 0;
            Age[i] = 0f;
            Cover[i] = float.MaxValue;
            ObjectZ[i] = float.MaxValue;
            Tint[i] = Color.White;
            Depth[i] = float.NaN;

            return i;
        }

        /// <summary>Removes particle <paramref name="i"/> by moving the last particle into its place.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Kill(int i)
        {
            int last = --Count;

            if (i == last)
            {
                return;
            }

            X[i] = X[last];
            Y[i] = Y[last];
            Z[i] = Z[last];
            VX[i] = VX[last];
            VY[i] = VY[last];
            VZ[i] = VZ[last];
            Age[i] = Age[last];
            Life[i] = Life[last];
            Size[i] = Size[last];
            Rotation[i] = Rotation[last];
            Spin[i] = Spin[last];
            Random[i] = Random[last];
            CX[i] = CX[last];
            CY[i] = CY[last];
            Orbit[i] = Orbit[last];
            Slot[i] = Slot[last];
            Flags[i] = Flags[last];
            Cover[i] = Cover[last];
            Tint[i] = Tint[last];
            Depth[i] = Depth[last];
            ObjectZ[i] = ObjectZ[last];
            ObjectTop[i] = ObjectTop[last];
        }

        public void Clear() => Count = 0;
    }
}
