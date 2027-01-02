// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Utility;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO
{
    /// <summary>
    /// "ClassicUO -startupcheck": proves that a build starts and finds its native libraries and data files,
    /// without a window or any game files. The build workflow runs it on every package.
    /// </summary>
    internal static class StartupCheck
    {
        public const string ARGUMENT = "-startupcheck";

        public static void Run()
        {
            Step("SDL3", () => SDL.SDL_GetVersion().ToString());
            Step("FAudio", () => FAudio.FAudioLinkedVersion().ToString());

            Step("FNA3D and particle textures", () =>
            {
                string[] files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Data", "Particles", "textures"), "*.png");

                using FileStream stream = File.OpenRead(files[0]);
                Texture2D.TextureDataFromStreamEXT(stream, out int width, out int height, out byte[] pixels);

                if (pixels == null || pixels.Length != width * height * 4)
                {
                    throw new InvalidDataException(files[0]);
                }

                return $"{files.Length} textures";
            });

            Step("lighting, material and sound data", () =>
            {
                foreach (string folder in new[] { "Lighting", "Materials", "Sounds", "Trees" })
                {
                    if (Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Data", folder)).Length == 0)
                    {
                        throw new FileNotFoundException(folder);
                    }
                }

                return "found";
            });

            Step("zlib", () =>
            {
                // "RixUO", compressed
                byte[] source = { 0x78, 0x9C, 0x0B, 0xCA, 0xAC, 0x08, 0xF5, 0x07, 0x00, 0x05, 0xA4, 0x01, 0xD8 };
                byte[] text = new byte[5];

                ZLib.ZLibError result = ZLib.Decompress(source, text);

                if (result != ZLib.ZLibError.Ok || !text.AsSpan().SequenceEqual("RixUO"u8))
                {
                    throw new InvalidDataException(result.ToString());
                }

                return "ok";
            });

            Console.WriteLine($"RixUO {CUOEnviroment.Version}: startup check passed");
        }

        private static void Step(string name, Func<string> check)
        {
            try
            {
                Console.WriteLine($"{name}: {check()}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"{name}: FAILED: {e}");
                Environment.Exit(1);
            }
        }
    }
}
