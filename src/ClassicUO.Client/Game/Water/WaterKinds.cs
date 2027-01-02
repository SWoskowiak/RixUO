// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Water
{
    /// <summary>What water can be painted as in the biome editor; <see cref="None"/>: what it is like by itself.</summary>
    internal enum PaintedWater : byte
    {
        None,
        Pond,
        Lake,
        Coast,
        Ocean,

        /// <summary>Rivers, by where they flow: these eight in a row, clockwise.</summary>
        RiverNorth,
        RiverNorthEast,
        RiverEast,
        RiverSouthEast,
        RiverSouth,
        RiverSouthWest,
        RiverWest,
        RiverNorthWest
    }

    /// <summary>
    /// How the kinds of water move: the height of their waves, their foam, how much they break on the shore, and how still
    /// they are (shaders/Water.fxh KindSampler).
    /// </summary>
    internal static class WaterKinds
    {
        public static readonly Vector4 Pond = new Vector4(0.10f, 0f, 0f, 1f);
        public static readonly Vector4 Lake = new Vector4(0.42f, 0f, 0f, 0f);
        public static readonly Vector4 River = new Vector4(0.126f, 0f, 0f, 0f);
        public static readonly Vector4 Coast = new Vector4(0.85f, 0.6f, 1f, 0f);
        public static readonly Vector4 Ocean = new Vector4(1.15f, 0.72f, 1f, 0f);

        // Tiles from land over which the coast becomes the open sea.
        private const float SEA_FROM = 14f, SEA_ALL = 30f;

        // The farthest that land is from any of the water around: rivers, harbours and inlets up to the first are as calm as
        // a lake, all that reaches the second is coast.
        private const float NARROW = 9f, WIDE = 15f;

        /// <param name="body">What it is by its size.</param>
        /// <param name="toLand">How many tiles from land.</param>
        /// <param name="open">The most of that anywhere around.</param>
        public static Vector4 Of(WaterBody body, PaintedWater painted, float toLand, float open) => painted switch
        {
            PaintedWater.Pond => Pond,
            PaintedWater.Lake => Lake,
            PaintedWater.Coast => Coast,
            PaintedWater.Ocean => Ocean,
            >= PaintedWater.RiverNorth => River,
            _ => body switch
            {
                WaterBody.Pond => Pond,
                WaterBody.Sea => Vector4.Lerp(Lake, Vector4.Lerp(Coast, Ocean, Step(SEA_FROM, SEA_ALL, toLand)), Step(NARROW, WIDE, open)),
                _ => Lake
            }
        };

        /// <summary>Which way painted water flows, one tile long (north is toward y 0), or zero for what is no river.</summary>
        public static Vector2 Flow(PaintedWater painted)
        {
            if (painted < PaintedWater.RiverNorth)
            {
                return Vector2.Zero;
            }

            (float sin, float cos) = MathF.SinCos((painted - PaintedWater.RiverNorth) * MathF.PI / 4f);

            return new Vector2(sin, -cos);
        }

        private static float Step(float from, float to, float at)
        {
            at = Math.Clamp((at - from) / (to - from), 0f, 1f);

            return at * at * (3f - 2f * at);
        }
    }
}
