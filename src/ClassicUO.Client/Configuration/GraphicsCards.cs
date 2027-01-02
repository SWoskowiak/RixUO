// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ClassicUO.Utility.Logging;
using ClassicUO.Utility.Platforms;
using Microsoft.Win32;

namespace ClassicUO.Configuration
{
    /// <summary>
    /// The graphics cards of this computer, and the one the client draws with (Settings.GraphicsCard). It is fixed once the window
    /// is made, so a choice counts from the next start. Windows only: elsewhere there are none to choose from.
    /// </summary>
    internal static class GraphicsCards
    {
        // Settings.GraphicsCardState: whether the client has got as far as drawing with the card chosen.
        public const int NEW = 0, TRYING = 1, WORKS = 2;

        // So many pictures drawn are proof enough.
        private const int PROOF = 60;

        private static List<string> _fastestFirst, _thriftiestFirst;
        private static int _drawn = -1;

        /// <summary>Their names, the one used by itself first.</summary>
        public static IReadOnlyList<string> Names
        {
            get
            {
                Find();

                return _fastestFirst;
            }
        }

        /// <summary>
        /// Which of the cards there are (<paramref name="present"/>) to start with; null: leave it to the system. One that the last
        /// start did not get to draw with is given up, or the client could never be started again to choose another.
        /// </summary>
        public static string Pick(Settings settings, IReadOnlyList<string> present)
        {
            if (string.IsNullOrEmpty(settings.GraphicsCard))
            {
                return null;
            }

            if (settings.GraphicsCardState == TRYING)
            {
                settings.GraphicsCard = string.Empty;
                settings.GraphicsCardState = NEW;

                return null;
            }

            foreach (string name in present)
            {
                if (name == settings.GraphicsCard)
                {
                    return name;
                }
            }

            return null;
        }

        /// <summary>Has the window made on the card chosen. Before anything of SDL or FNA is used.</summary>
        public static void Prepare(Settings settings)
        {
            if (string.IsNullOrEmpty(settings.GraphicsCard) || !PlatformHelper.IsWindows)
            {
                return;
            }

            string wanted = settings.GraphicsCard, card = Pick(settings, Names);

            if (card == null)
            {
                Log.Warn($"graphics card '{wanted}' is not there, or the client did not start with it: using the usual one");

                if (settings.GraphicsCard != wanted)
                {
                    settings.Save();
                }

                return;
            }

            Log.Trace($"graphics card: {card}");

            // Direct3D goes by what saves power, Vulkan by that and by the cards whose drivers are loaded.
            if (card != _fastestFirst[0] && card == _thriftiestFirst[0])
            {
                Environment.SetEnvironmentVariable("FNA3D_PREFER_LOW_POWER", "1");
            }

            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("VK_LOADER_DRIVERS_SELECT") == null && VulkanDriverOf(card) is { } driver)
            {
                Environment.SetEnvironmentVariable("VK_LOADER_DRIVERS_SELECT", driver);
            }

            if (settings.GraphicsCardState != WORKS)
            {
                settings.GraphicsCardState = TRYING;
                settings.Save();
                _drawn = 0;
            }
        }

        /// <summary>A picture has been drawn.</summary>
        public static void Drawn()
        {
            if (_drawn < 0 || ++_drawn < PROOF)
            {
                return;
            }

            _drawn = -1;

            // Unless another has been chosen meanwhile.
            if (Settings.GlobalSettings.GraphicsCardState == TRYING)
            {
                Settings.GlobalSettings.GraphicsCardState = WORKS;
                Settings.GlobalSettings.Save();
            }
        }

        private static void Find()
        {
            if (_fastestFirst != null)
            {
                return;
            }

            _fastestFirst = new List<string>();
            _thriftiestFirst = new List<string>();

            if (!PlatformHelper.IsWindows)
            {
                return;
            }

            try
            {
                List(_fastestFirst, 2);
                List(_thriftiestFirst, 1);
            }
            catch (Exception e)
            {
                Log.Warn($"cannot list the graphics cards: {e.Message}");
                _fastestFirst.Clear();
            }
        }

        /// <summary>The file that names a card's Vulkan driver, without its folder.</summary>
        [SupportedOSPlatform("windows")]
        private static string VulkanDriverOf(string card)
        {
            try
            {
                using RegistryKey all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");

                foreach (string number in all?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    // Others there are not for everyone to read.
                    if (number.Length != 4 || !int.TryParse(number, out _))
                    {
                        continue;
                    }

                    using RegistryKey one = all.OpenSubKey(number);

                    if (one?.GetValue("DriverDesc") as string != card)
                    {
                        continue;
                    }

                    object file = one.GetValue("VulkanDriverName");
                    string path = file is string[] { Length: > 0 } several ? several[0] : file as string;

                    return string.IsNullOrEmpty(path) ? null : System.IO.Path.GetFileName(path);
                }
            }
            catch (Exception e)
            {
                Log.Warn($"cannot find the Vulkan driver of '{card}': {e.Message}");
            }

            return null;
        }

        [DllImport("dxgi.dll")]
        private static extern unsafe int CreateDXGIFactory1(Guid* kind, void** factory);

        /// <summary>The cards in the order of a DXGI_GPU_PREFERENCE: 1 what saves power first, 2 the fastest.</summary>
        private static unsafe void List(List<string> names, int preference)
        {
            // IDXGIFactory6 and IDXGIAdapter1, called by their places in their tables of functions.
            Guid factoryKind = new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17"), adapterKind = new Guid("29038f61-3839-4626-91fd-086879011a05");
            const int RELEASE = 2, ENUM_BY_PREFERENCE = 29, GET_DESC1 = 10;
            const int DESC_SIZE = 312, DESC_FLAGS = 304, SOFTWARE = 2;

            void* factory = null;

            if (CreateDXGIFactory1(&factoryKind, &factory) < 0)
            {
                return;
            }

            byte* desc = stackalloc byte[DESC_SIZE];

            for (uint i = 0; i < 16; i++)
            {
                void* adapter = null;

                if (((delegate* unmanaged[Stdcall]<void*, uint, int, Guid*, void**, int>)(*(void***)factory)[ENUM_BY_PREFERENCE])(factory, i, preference, &adapterKind, &adapter) < 0)
                {
                    break;
                }

                if (((delegate* unmanaged[Stdcall]<void*, byte*, int>)(*(void***)adapter)[GET_DESC1])(adapter, desc) >= 0 && (*(uint*)(desc + DESC_FLAGS) & SOFTWARE) == 0)
                {
                    string name = new string((char*)desc).Trim();

                    if (name.Length > 0 && !names.Contains(name))
                    {
                        names.Add(name);
                    }
                }

                ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)adapter)[RELEASE])(adapter);
            }

            ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)factory)[RELEASE])(factory);
        }
    }
}
