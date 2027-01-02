// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using ClassicUO.Utility.Platforms;
using Microsoft.Win32;

namespace ClassicUO.Configuration.Setup
{
    /// <summary>Folders with the files of Ultima Online: what is in one, and where there are some on this computer.</summary>
    internal static class GameFolder
    {
        // Looked at in a place such as "C:\Games", folders there with one of these in their names, and so many levels into them.
        private static readonly string[] Names = { "ultima", "uo", "electronic arts", "ea games", "origin" };
        private const int DEEPEST = 2;

        // A folder with more in it than this is something else.
        private const int MOST = 1000;

        public static bool IsOne(string folder)
        {
            return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) && File.Exists(FileSystemHelper.GetPathIgnoreCase(folder, "tiledata.mul"));
        }

        /// <summary>As its client.exe has it; null: there is none that tells.</summary>
        public static string VersionOf(string folder)
        {
            try
            {
                return ClientVersionHelper.TryParseFromFile(FileSystemHelper.GetPathIgnoreCase(folder, "client.exe"), out string version)
                       && ClientVersionHelper.IsClientVersionValid(version, out _) ? version : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>Those the official installers have noted down.</summary>
        public static List<string> Registered()
        {
            List<string> folders = new List<string>();

            if (!OperatingSystem.IsWindows())
            {
                return folders;
            }

            foreach (string root in new[] { @"SOFTWARE\WOW6432Node\", @"SOFTWARE\" })
            {
                foreach (string maker in new[] { @"Origin Worlds Online\", @"EA Games\", @"Electronic Arts\EA Games\" })
                {
                    try
                    {
                        using RegistryKey products = Registry.LocalMachine.OpenSubKey(root + maker);

                        foreach (string product in products?.GetSubKeyNames() ?? Array.Empty<string>())
                        {
                            if (!product.StartsWith("Ultima Online", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            using RegistryKey version = products.OpenSubKey(product + @"\1.0") ?? products.OpenSubKey(product);

                            folders.Add(Path.GetDirectoryName(version?.GetValue("ExePath") as string));
                            folders.Add(version?.GetValue("InstallDir") as string ?? version?.GetValue("Install Dir") as string);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warn($"cannot look for Ultima Online in the registry: {e.Message}");
                    }
                }
            }

            folders.RemoveAll(string.IsNullOrEmpty);

            return folders;
        }

        /// <summary>Where people keep their games.</summary>
        public static List<string> UsualPlaces()
        {
            List<string> places = new List<string>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            // Beside this client, and beside the folder it is in
            places.Add(Path.GetDirectoryName(CUOEnviroment.ExecutablePath));
            places.Add(Path.GetDirectoryName(Path.GetDirectoryName(CUOEnviroment.ExecutablePath)));

            if (PlatformHelper.IsWindows)
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    // A drive of the network can take long to answer.
                    if (drive.DriveType == DriveType.Fixed)
                    {
                        AddDrive(places, drive.Name);
                    }
                }

                places.Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                places.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
            }
            else
            {
                AddDrive(places, Path.Combine(home, ".wine", "drive_c"));
                places.Add(Path.Combine(home, "Games"));
                places.Add(Path.Combine(home, "games"));
                places.Add(Path.Combine(home, ".local", "share"));
                places.Add("/opt");

                // Lutris has a Wine "drive_c" for each game.
                foreach (string game in FoldersIn(Path.Combine(home, "Games")))
                {
                    if (Directory.Exists(Path.Combine(game, "drive_c")))
                    {
                        AddDrive(places, Path.Combine(game, "drive_c"));
                    }
                }
            }

            places.Add(home);
            places.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            places.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            places.Add(Path.Combine(home, "Downloads"));

            return places;
        }

        /// <summary>The folders in those places that could have to do with Ultima Online by their names, and the folders in them.</summary>
        public static IEnumerable<string> Likely(IEnumerable<string> places)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            List<string> found = new List<string>();

            foreach (string place in places)
            {
                if (string.IsNullOrEmpty(place) || !seen.Add(Path.TrimEndingDirectorySeparator(place)))
                {
                    continue;
                }

                foreach (string folder in FoldersIn(place))
                {
                    string name = Path.GetFileName(folder);

                    if (Array.Exists(Names, part => name.Contains(part, StringComparison.OrdinalIgnoreCase)))
                    {
                        Add(folder, 0);
                    }
                }
            }

            return found;

            void Add(string folder, int depth)
            {
                if (found.Contains(folder))
                {
                    return;
                }

                found.Add(folder);

                if (depth < DEEPEST)
                {
                    foreach (string inner in FoldersIn(folder))
                    {
                        Add(inner, depth + 1);
                    }
                }
            }
        }

        private static void AddDrive(List<string> places, string root)
        {
            places.Add(Path.Combine(root, "Games"));
            places.Add(Path.Combine(root, "Program Files (x86)"));
            places.Add(Path.Combine(root, "Program Files"));
            places.Add(root);
        }

        private static string[] FoldersIn(string place)
        {
            try
            {
                if (!Directory.Exists(place))
                {
                    return Array.Empty<string>();
                }

                string[] folders = Directory.GetDirectories(place);

                return folders.Length > MOST ? Array.Empty<string>() : folders;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }
    }
}
