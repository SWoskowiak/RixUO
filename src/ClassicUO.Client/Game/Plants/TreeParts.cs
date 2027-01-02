// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace ClassicUO.Game.Plants
{
    /// <summary>
    /// Trees whose art is one picture, cut into their trunks and the leaves of each by the maps in Data/Trees (see the README there),
    /// for each to sway by itself. Everything else about them, as the mouse on them, goes by their one picture.
    /// </summary>
    internal static class TreeParts
    {
        /// <summary>What a map's pixel holds: 0 for nothing, 1 to <see cref="TRUNKS"/> for a trunk, and <see cref="TRUNKS"/> more for its leaves.</summary>
        public const int TRUNKS = 3;

        // Parts go on this far under those drawn over them, in pixels, for no hole to open as they move apart.
        private const int UNDER = 3;

        // So much later each trunk sways than the one before it, in the 64ths of Sway.Phase.
        private const int LATER = 19;

        private static readonly uint[] _colors = { 0x2828C8, 0xDC5028, 0x1EBEE6, 0x78E678, 0x287814, 0xE6F08C }; // as in art: blue, green, red

        private readonly struct Part
        {
            public Part(int kind, Texture2D texture, Rectangle uv) => (Kind, Texture, UV) = (kind, texture, uv);

            public readonly int Kind;
            public readonly Texture2D Texture;
            public readonly Rectangle UV;
        }

        private static Dictionary<ushort, TreeMap> _maps;
        private static readonly Dictionary<ushort, Part[]> _parts = new Dictionary<ushort, Part[]>();
        private static int _artVersion;

        internal sealed record TreeMap(int Width, int Height, byte[] Kinds);

        public static string Folder => Path.Combine(AppContext.BaseDirectory, "Data", "Trees");

        /// <summary>Cuts all there are. Done at the login screen, for it not to hold up the game.</summary>
        public static void Prepare()
        {
            Load();

            foreach (ushort graphic in _maps.Keys)
            {
                Of(graphic);
            }
        }

        private static void Load()
        {
            if (_maps != null)
            {
                return;
            }

            _maps = new Dictionary<ushort, TreeMap>();

            if (!Directory.Exists(Folder))
            {
                return;
            }

            foreach (string file in Directory.EnumerateFiles(Folder, "*.png"))
            {
                try
                {
                    if (ushort.TryParse(Path.GetFileNameWithoutExtension(file), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort graphic))
                    {
                        _maps[graphic] = Read(file);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"{file}: {ex.Message}");
                }
            }
        }

        internal static TreeMap Read(string file)
        {
            using var image = SixLabors.ImageSharp.Image.Load<Rgba32>(file);
            var kinds = new byte[image.Width * image.Height];

            for (int i = 0; i < kinds.Length; i++)
            {
                Rgba32 p = image[i % image.Width, i / image.Width];

                if (p.A == 0)
                {
                    continue;
                }

                int kind = Array.IndexOf(_colors, p.R | (uint)p.G << 8 | (uint)p.B << 16);

                if (kind < 0)
                {
                    throw new InvalidDataException($"the pixel at {i % image.Width}, {i / image.Width} has none of the colours of parts");
                }

                kinds[i] = (byte)(kind + 1);
            }

            return new TreeMap(image.Width, image.Height, kinds);
        }

        /// <summary>The art of each part, as large as the whole, in the order they are drawn. Empty if the map is not of this art.</summary>
        internal static List<(int kind, uint[] pixels)> Cut(ReadOnlySpan<uint> art, int width, int height, TreeMap map)
        {
            var parts = new List<(int, uint[])>();

            if (width != map.Width || height != map.Height || art.Length != map.Kinds.Length)
            {
                return parts;
            }

            for (int i = 0; i < art.Length; i++)
            {
                if (art[i] != 0 != (map.Kinds[i] != 0))
                {
                    return parts;
                }
            }

            for (int kind = 1; kind <= 2 * TRUNKS; kind++)
            {
                if (Array.IndexOf(map.Kinds, (byte)kind) < 0)
                {
                    continue;
                }

                var pixels = new uint[art.Length];

                for (int i = 0; i < art.Length; i++)
                {
                    pixels[i] = map.Kinds[i] == kind ? art[i] : 0;
                }

                for (int step = 0; step < UNDER; step++)
                {
                    GoUnder(pixels, width, map.Kinds, kind);
                }

                parts.Add((kind, pixels));
            }

            return parts;
        }

        // One pixel more, in the colour beside it, where a later part covers it.
        private static void GoUnder(uint[] pixels, int width, byte[] kinds, int kind)
        {
            uint[] was = (uint[])pixels.Clone();

            for (int i = 0; i < pixels.Length; i++)
            {
                if (was[i] != 0 || kinds[i] <= kind)
                {
                    continue;
                }

                int x = i % width;
                pixels[i] = x > 0 && was[i - 1] != 0 ? was[i - 1]
                    : x < width - 1 && was[i + 1] != 0 ? was[i + 1]
                    : i >= width && was[i - width] != 0 ? was[i - width]
                    : i < pixels.Length - width ? was[i + width] : 0;
            }
        }

        private static Part[] Of(ushort graphic)
        {
            Renderer.Arts.Art arts = Client.Game.UO.Arts;

            if (_artVersion != arts.Version)
            {
                _artVersion = arts.Version;
                _parts.Clear();
            }

            if (_parts.TryGetValue(graphic, out Part[] parts))
            {
                return parts;
            }

            Load();
            parts = Array.Empty<Part>();

            if (_maps.TryGetValue(graphic, out TreeMap map))
            {
                ArtInfo art = Client.Game.UO.FileManager.Arts.GetArt(graphic + 0x4000u);
                uint[] whole = art.Pixels.ToArray();
                List<(int kind, uint[] pixels)> cut = Cut(whole, art.Width, art.Height, map);
                parts = new Part[cut.Count];

                for (int i = 0; i < parts.Length; i++)
                {
                    Texture2D texture = arts.AddPart(graphic, cut[i].pixels, whole, art.Width, art.Height, out Rectangle uv);
                    parts[i] = new Part(cut[i].kind, texture, uv);
                }

                if (parts.Length == 0)
                {
                    Log.Warn($"Data/Trees/{graphic:X4}.png is not a map of this art; not used");
                }
            }

            return _parts[graphic] = parts;
        }

        /// <summary>Draws a tree in its parts, each swaying by itself. False if it has none, and is to be drawn whole.</summary>
        public static bool Draw(UltimaBatcher2D batcher, ushort graphic, Rectangle whole, Vector2 at, Vector3 hue, float depth, in Sway sway)
        {
            Part[] parts = Of(graphic);

            if (parts.Length == 0 || parts[0].UV.Width != whole.Width || parts[0].UV.Height != whole.Height)
            {
                return false;
            }

            WorldAnchor anchor = batcher.Anchor;

            foreach (Part part in parts)
            {
                bool leaves = part.Kind > TRUNKS;
                WorldAnchor here = anchor;

                if (!leaves)
                {
                    here.Snow = SnowHold.None;
                }

                batcher.SetWorldAnchor(in here);
                Sway own = sway.OfPart(leaves, whole.Height, (part.Kind - 1) % TRUNKS * LATER);
                batcher.DrawSwaying(part.Texture, at, part.UV, hue, depth, in own);
            }

            batcher.SetWorldAnchor(in anchor);

            return true;
        }
    }
}
