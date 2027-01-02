using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Configuration;
using ClassicUO.Configuration.Setup;
using Xunit;

namespace ClassicUO.UnitTests.Configuration
{
    public sealed class SetupTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("rixuo-setup").FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private string Put(string file, string text = "x")
        {
            string path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);

            return Path.GetDirectoryName(path);
        }

        private SetupForm Form(Settings settings) => new SetupForm(settings, true, Path.Combine(_root, "RixUO"));

        [Theory]
        [InlineData("play.shard.com", "play.shard.com", null)]
        [InlineData(" play.shard.com:2600 ", "play.shard.com", 2600)]
        [InlineData("play.shard.com,2600", "play.shard.com", 2600)]
        [InlineData("10.0.0.1 2600", "10.0.0.1", 2600)]
        public void AnAddressMayHaveItsPortWithIt(string text, string host, int? port)
        {
            Assert.True(SetupForm.ReadAddress(text, out string read, out ushort? with));
            Assert.Equal(host, read);
            Assert.Equal(port, with);
        }

        [Theory]
        [InlineData("")]
        [InlineData("play.shard.com:")]
        [InlineData("play.shard.com:99999")]
        [InlineData("my shard")]
        public void WhatIsNoAddressIsNotTaken(string text) => Assert.False(SetupForm.ReadAddress(text, out _, out _));

        [Fact]
        public void StartNeedsTheGameItsVersionAndAServer()
        {
            string game = Put("UO/TileData.mul");
            SetupForm form = Form(new Settings());

            form.Address = "play.shard.com";
            form.Folder = _root;
            Assert.False(form.CanStart);

            form.Folder = $"\"{game}\"";
            Assert.True(form.HasGame);
            Assert.True(form.NeedsVersion);
            Assert.False(form.CanStart);

            form.Version = "5.0.8.3";
            Assert.True(form.CanStart);

            form.Address = "";
            Assert.False(form.CanStart);
        }

        [Fact]
        public void AGameThatWasMovedIsFoundAgainAndOneTypedInIsKept()
        {
            string game = Put("UO/tiledata.mul");
            SetupForm moved = new SetupForm(new Settings { UltimaOnlineDirectory = Path.Combine(_root, "Gone"), IP = "play.shard.com" }, false, _root);
            SetupForm typed = Form(new Settings());

            typed.Folder = "C:\\Somewhere";
            moved.Found(new List<OldClient>(), new[] { game });
            typed.Found(new List<OldClient>(), new[] { game });

            Assert.Equal(game, moved.Folder);
            Assert.Equal("play.shard.com", moved.Address);
            Assert.Equal("C:\\Somewhere", typed.Folder);
        }

        [Fact]
        public void AnOldClientGivesItsGameServerAndOptionsButNotItsAccount()
        {
            string game = Put("Games/UO/tiledata.mul");
            Put("Games/ClassicUO/Data/Profiles/me/shard/hero/macros.xml", "macros");
            string old = Put
            (
                "Games/ClassicUO/settings.json",
                "{\"username\":\"me\",\"password\":\"secret\",\"saveaccount\":true,\"ip\":\"play.shard.com\",\"port\":2600,\"encryption\":2,"
                + $"\"clientversion\":\"7.0.15.1\",\"ultimaonlinedirectory\":\"{game.Replace("\\", "\\\\")}\"}}"
            );

            List<string> folders = new List<string>(GameFolder.Likely(new[] { Path.Combine(_root, "Games") }));
            SetupForm form = Form(new Settings());
            form.Found(OldClient.Among(folders, Path.Combine(_root, "RixUO")), folders);

            Assert.Equal(old, form.Old.Folder);
            Assert.True(form.CanStart);

            string before = Settings.CustomSettingsFilepath;

            try
            {
                Settings.CustomSettingsFilepath = Path.Combine(_root, "RixUO", "settings.json");
                Settings chosen = form.Start();

                Assert.Equal(game, chosen.UltimaOnlineDirectory);
                Assert.Equal("7.0.15.1", chosen.ClientVersion);
                Assert.Equal("play.shard.com", chosen.IP);
                Assert.Equal(2600, chosen.Port);
                Assert.Equal(2, chosen.Encryption);
                Assert.Equal("", chosen.Username + chosen.Password);
                Assert.False(chosen.SaveAccount);
                Assert.Equal("macros", File.ReadAllText(Path.Combine(_root, "RixUO", "Data", "Profiles", "me", "shard", "hero", "macros.xml")));
                Assert.DoesNotContain("secret", File.ReadAllText(Settings.CustomSettingsFilepath));
            }
            finally
            {
                Settings.CustomSettingsFilepath = before;
            }
        }
    }
}
