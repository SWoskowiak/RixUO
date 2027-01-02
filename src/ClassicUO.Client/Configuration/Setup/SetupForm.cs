// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Utility;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Configuration.Setup
{
    /// <summary>What the setup window asks for, whether it will do, and what becomes of it. The window only draws it.</summary>
    internal sealed class SetupForm
    {
        private const string THIS_COMPUTER = "127.0.0.1";

        private readonly Settings _settings;
        private readonly string _profiles, _before;
        private readonly bool _first;
        private string _folder = string.Empty;
        private List<OldClient> _clients = new List<OldClient>();

        /// <param name="first">Nothing has been set up yet: what the settings have are only the defaults</param>
        /// <param name="own">The folder of this client</param>
        public SetupForm(Settings settings, bool first, string own)
        {
            _settings = settings;
            _first = first;
            _profiles = string.IsNullOrWhiteSpace(settings.ProfilesPath) ? OldClient.ProfilesIn(own) : settings.ProfilesPath;

            Port = settings.Port.ToString();
            Address = first && settings.IP == THIS_COMPUTER ? string.Empty : settings.IP ?? string.Empty;
            Version = settings.ClientVersion ?? string.Empty;
            Folder = settings.UltimaOnlineDirectory ?? string.Empty;

            if (first && !HasGame)
            {
                Folder = string.Empty;
            }

            _before = Folder;
        }

        public string Folder
        {
            get => _folder;
            set
            {
                _folder = value;
                string path = Path;

                HasGame = GameFolder.IsOne(path);
                FoundVersion = HasGame ? VersionIn(path) : null;
            }
        }

        public string Address { get; set; }
        public string Port { get; set; }

        /// <summary>Typed in, for a game that does not tell its own.</summary>
        public string Version { get; set; }

        public bool HasGame { get; private set; }

        /// <summary>That of the game in the folder; null: it does not tell.</summary>
        public string FoundVersion { get; private set; }

        public bool NeedsVersion => HasGame && FoundVersion == null;

        /// <summary>The client whose options and macros can be had; null: none, or this one has some already.</summary>
        public OldClient Old { get; private set; }

        public bool BringOver { get; set; }

        /// <summary>Why the last Start did not go through.</summary>
        public string Problem { get; private set; }

        /// <summary>The folder as it is meant: pasted in quotes, or the path of a file in it.</summary>
        private string Path
        {
            get
            {
                string path = _folder.Trim().Trim('"');

                return File.Exists(path) ? System.IO.Path.GetDirectoryName(path) : path;
            }
        }

        public bool VersionWillDo => !NeedsVersion || ClientVersionHelper.IsClientVersionValid(Version.Trim(), out _);

        public bool CanStart => HasGame && VersionWillDo && ReadAddress(Address, out _, out ushort? with) && (with != null || ReadPort(Port, out _));

        /// <summary>Takes what was found on this computer into the fields nobody has written in yet.</summary>
        public void Found(List<OldClient> clients, IEnumerable<string> games)
        {
            _clients = clients;

            if (!OldClient.HasProfilesIn(_profiles))
            {
                Old = clients.Find(client => client.HasProfiles);
                BringOver = Old != null;
            }

            // Not set up yet, or the game has been moved.
            if (!HasGame && _folder == _before)
            {
                foreach (string game in GamesOf(clients, games))
                {
                    if (GameFolder.IsOne(game))
                    {
                        Folder = System.IO.Path.GetFullPath(game);

                        break;
                    }
                }
            }
            else
            {
                // Its version may be known now.
                Folder = _folder;
            }

            if (Address.Length == 0 && clients.Find(client => client.Settings is { } old && old.IP != THIS_COMPUTER && ReadAddress(old.IP, out _, out _)) is { } known)
            {
                Address = known.Settings.IP;
                Port = known.Settings.Port.ToString();
            }
        }

        /// <summary>"play.shard.com:2593" and "play.shard.com,2593" are an address and its port.</summary>
        public void SplitAddress()
        {
            if (ReadAddress(Address, out string host, out ushort? port) && port != null)
            {
                Address = host;
                Port = port.ToString();
            }
        }

        /// <summary>The settings to start with, saved; null: see <see cref="Problem"/>.</summary>
        public Settings Start()
        {
            Problem = null;

            if (!CanStart)
            {
                return null;
            }

            SplitAddress();
            ReadAddress(Address, out string host, out _);
            ReadPort(Port, out ushort port);

            Settings settings = _settings;

            if (Old != null && BringOver)
            {
                try
                {
                    Old.CopyProfiles(_profiles);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"cannot bring over '{Old.Folder}': {e.Message}");
                    BringOver = false;
                    Problem = "Not all options and macros could be copied. Press Start again to go on without the rest.";

                    return null;
                }

                if (_first && Old.Settings != null)
                {
                    settings = Old.Settings;
                    settings.ProfilesPath = _settings.ProfilesPath;
                    settings.Username = _settings.Username;
                    settings.Password = _settings.Password;
                    settings.Plugins = _settings.Plugins;

                    if (string.IsNullOrWhiteSpace(settings.Language))
                    {
                        settings.Language = _settings.Language;
                    }
                }
            }

            settings.UltimaOnlineDirectory = System.IO.Path.GetFullPath(Path);
            settings.ClientVersion = FoundVersion ?? Version.Trim();
            settings.IP = host;
            settings.Port = port;

            if (!settings.Save())
            {
                Problem = "RixUO cannot write to its own folder. Move it somewhere else, such as C:\\Games.";

                return null;
            }

            return settings;
        }

        /// <summary>An address, with or without its port. Whether there is a server cannot be told.</summary>
        internal static bool ReadAddress(string text, out string host, out ushort? port)
        {
            port = null;
            host = text?.Trim() ?? string.Empty;

            // That of a web socket has its port in it, if any.
            if (host.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) || host.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                return Uri.IsWellFormedUriString(host, UriKind.Absolute);
            }

            int cut = host.IndexOfAny(new[] { ':', ',', ' ' });

            // More than one colon is an IPv6 address.
            if (cut > 0 && (host[cut] != ':' || host.IndexOf(':', cut + 1) < 0))
            {
                if (!ReadPort(host.Substring(cut + 1), out ushort with))
                {
                    return false;
                }

                port = with;
                host = host.Substring(0, cut);
            }

            return Uri.CheckHostName(host) != UriHostNameType.Unknown;
        }

        internal static bool ReadPort(string text, out ushort port) => ushort.TryParse(text.Trim(), out port) && port > 0;

        private static IEnumerable<string> GamesOf(List<OldClient> clients, IEnumerable<string> others)
        {
            foreach (OldClient client in clients)
            {
                yield return client.Settings?.UltimaOnlineDirectory;
            }

            foreach (string other in others)
            {
                yield return other;
            }
        }

        // What was played with before counts more than client.exe: some servers want another version than that.
        private string VersionIn(string folder)
        {
            if (Knows(_settings) || _first && IsVersion(_settings.ClientVersion))
            {
                return _settings.ClientVersion;
            }

            return _clients.Find(client => client.Settings != null && Knows(client.Settings))?.Settings.ClientVersion ?? GameFolder.VersionOf(folder);

            bool Knows(Settings settings) => IsVersion(settings.ClientVersion) && OldClient.SameFolder(settings.UltimaOnlineDirectory, folder);
            static bool IsVersion(string text) => ClientVersionHelper.IsClientVersionValid(text, out _);
        }
    }
}
