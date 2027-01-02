// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Configuration.Setup
{
    /// <summary>A ClassicUO, or an older RixUO, that was played with on this computer before.</summary>
    internal sealed class OldClient
    {
        public string Folder { get; private init; }

        /// <summary>Without the account; null: the folder has no settings.json, such as one that is started by the launcher.</summary>
        public Settings Settings { get; private init; }

        public bool HasProfiles { get; private init; }

        private DateTime Used { get; init; }

        private string Profiles => ProfilesIn(Folder);

        public static string ProfilesIn(string client) => Path.Combine(client, "Data", "Profiles");

        /// <summary>Whether there are options of a character in there.</summary>
        public static bool HasProfilesIn(string profiles)
        {
            try
            {
                return Directory.Exists(profiles) && Directory.GetDirectories(profiles).Length > 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>The one in a folder; null: it has none.</summary>
        public static OldClient In(string folder)
        {
            string file = Path.Combine(folder, Settings.SETTINGS_FILENAME), profiles = ProfilesIn(folder);
            bool hasProfiles = HasProfilesIn(profiles);
            Settings settings = null;

            try
            {
                // Many programs have a file of that name.
                if (File.Exists(file) && File.ReadAllText(file).Contains("\"ultimaonlinedirectory\"", StringComparison.Ordinal))
                {
                    settings = ConfigurationResolver.Load(file, SettingsJsonContext.RealDefault.Settings);
                }

                if (settings == null && !hasProfiles)
                {
                    return null;
                }

                if (settings != null)
                {
                    settings.Username = settings.Password = settings.ProfilesPath = string.Empty;
                    settings.SaveAccount = settings.AutoLogin = false;
                }

                return new OldClient
                {
                    Folder = folder,
                    Settings = settings,
                    HasProfiles = hasProfiles,
                    Used = settings != null ? File.GetLastWriteTimeUtc(file) : Directory.GetLastWriteTimeUtc(profiles)
                };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // Not with its message: that can have a part of the file in it.
                Log.Warn($"cannot read the settings in '{folder}' ({e.GetType().Name})");

                return null;
            }
        }

        /// <summary>Those in the folders, the one used last first.</summary>
        public static List<OldClient> Among(IEnumerable<string> folders, string own)
        {
            List<OldClient> clients = new List<OldClient>();

            foreach (string folder in folders)
            {
                if (!SameFolder(folder, own) && In(folder) is { } client)
                {
                    clients.Add(client);
                }
            }

            clients.Sort((a, b) => b.Used.CompareTo(a.Used));

            return clients;
        }

        /// <summary>Copies the options and macros of all its characters. Nothing that is there already is replaced.</summary>
        public void CopyProfiles(string to)
        {
            string from = Profiles;

            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(to, Path.GetRelativePath(from, file));

                if (!File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(file, target);
                }
            }
        }

        public static bool SameFolder(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            {
                return false;
            }

            return string.Equals
            (
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            );
        }
    }
}
