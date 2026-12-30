// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Net.Http;
using System.Threading.Tasks;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Network
{
    /// <summary>
    /// Asks GitHub once per start whether a newer RixUO has been released; the login screen shows the
    /// answer. Nothing is downloaded or installed. The release workflow puts version.txt next to the builds.
    /// </summary>
    internal static class UpdateCheck
    {
        private const string RELEASES = "https://github.com/SWoskowiak/RixUO/releases";

        public const string DOWNLOAD_PAGE = RELEASES + "/latest";
        private const string VERSION_FILE = RELEASES + "/latest/download/version.txt";

        private static volatile string _newVersion;

        /// <summary>The released version if it is newer than this client, null otherwise or while unknown.</summary>
        public static string NewVersion => _newVersion;

        public static void Start(string currentVersion)
        {
            if (!IsReleaseBuild(currentVersion))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    using var client = new HttpClient
                    {
                        Timeout = TimeSpan.FromSeconds(10),
                        MaxResponseContentBufferSize = 1024
                    };

                    client.DefaultRequestHeaders.UserAgent.ParseAdd("RixUO");

                    string released = await client.GetStringAsync(VERSION_FILE);

                    if (IsNewer(released, currentVersion))
                    {
                        _newVersion = released.Trim();
                        Log.Info($"RixUO {_newVersion} is available: {DOWNLOAD_PAGE}");
                    }
                }
                catch (Exception e)
                {
                    // offline, or nothing released yet: not worth bothering anybody with
                    Log.Trace($"update check: {e.Message}");
                }
            });
        }

        /// <summary>Only the release workflow fills in a version; every other build is 0.0.0.</summary>
        internal static bool IsReleaseBuild(string version)
        {
            return Version.TryParse(version, out Version v) && v > new Version(0, 0, 0);
        }

        internal static bool IsNewer(string released, string current)
        {
            return Version.TryParse(released?.Trim(), out Version r) && Version.TryParse(current, out Version c) && r > c;
        }
    }
}
