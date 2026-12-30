using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using ClassicUO.Game;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    // The file protocol between tools/particle-editor (server/api.mjs) and the client.
    public class ParticleEditorLinkTests : IDisposable
    {
        // Far more than needed: build machines can stall for a second or two.
        private const int TIMEOUT_MS = 15_000;

        private readonly string _dir = Path.Combine(Path.GetTempPath(), "rixuo-link-" + Guid.NewGuid().ToString("N"));
        private readonly World _world = new World();
        private readonly ParticleEditorLink _link;

        public ParticleEditorLinkTests()
        {
            Directory.CreateDirectory(_dir);
            _link = new ParticleEditorLink(new ParticleLibrary(), _dir);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_dir, true);
            }
            catch (IOException)
            {
                // a status write may still be finishing
            }
        }

        private string LinkDir => Path.Combine(_dir, ParticleEditorLink.FOLDER);
        private string StatusPath => Path.Combine(LinkDir, ParticleEditorLink.STATUS_FILE);

        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private void WriteCommand(long seq, string action, long? time = null, string effect = null, string[] hidden = null, string[] hiddenLights = null)
        {
            string json = JsonSerializer.Serialize(new { seq, time = time ?? Now, action, effect, hidden, hiddenLights });
            File.WriteAllText(Path.Combine(LinkDir, ParticleEditorLink.COMMAND_FILE), json);
        }

        /// <summary>Runs the link past its poll interval and returns the status it wrote.</summary>
        private JsonElement Tick()
        {
            Thread.Sleep(120);
            long end = Environment.TickCount64 + TIMEOUT_MS;

            while (Environment.TickCount64 < end)
            {
                _link.Update(_world);

                try
                {
                    if (File.Exists(StatusPath))
                    {
                        return JsonDocument.Parse(File.ReadAllText(StatusPath)).RootElement.Clone();
                    }
                }
                catch (Exception e) when (e is IOException || e is JsonException)
                {
                    // being replaced
                }

                Thread.Sleep(20);
            }

            throw new TimeoutException("no status written");
        }

        private JsonElement TickUntilAck(long seq)
        {
            long end = Environment.TickCount64 + TIMEOUT_MS;

            while (Environment.TickCount64 < end)
            {
                JsonElement status = Tick();

                if (status.TryGetProperty("ack", out JsonElement ack) && ack.ValueKind == JsonValueKind.Object && ack.GetProperty("seq").GetInt64() == seq)
                {
                    return ack;
                }
            }

            throw new TimeoutException($"no ack for {seq}");
        }

        [Fact]
        public void Stays_quiet_until_the_editor_creates_the_folder()
        {
            Thread.Sleep(120);
            _link.Update(_world);
            Thread.Sleep(100);

            Directory.Exists(LinkDir).Should().BeFalse();
        }

        [Fact]
        public void Writes_a_heartbeat_once_the_folder_exists()
        {
            Directory.CreateDirectory(LinkDir);

            JsonElement status = Tick();

            status.GetProperty("pid").GetInt32().Should().Be(Environment.ProcessId);
            status.GetProperty("inGame").GetBoolean().Should().BeFalse();
            (Now - status.GetProperty("time").GetInt64()).Should().BeLessThan(5000);
        }

        [Fact]
        public void Runs_each_command_once_and_acknowledges_it()
        {
            Directory.CreateDirectory(LinkDir);

            WriteCommand(1, "stop");
            JsonElement ack = TickUntilAck(1);
            ack.GetProperty("ok").GetBoolean().Should().BeTrue();

            // Without a logged-in character a play is refused, with a reason the editor shows.
            WriteCommand(2, "play", effect: "fireball_impact");
            ack = TickUntilAck(2);
            ack.GetProperty("ok").GetBoolean().Should().BeFalse();
            ack.GetProperty("message").GetString().Should().Contain("Log in");
        }

        [Fact]
        public void Hides_emitters_without_a_character_and_any_command_updates_them()
        {
            Directory.CreateDirectory(LinkDir);

            WriteCommand(1, "hide", hidden: new[] { "fireball_trail/sparks" }, hiddenLights: new[] { "fireball_trail" });
            JsonElement ack = TickUntilAck(1);
            ack.GetProperty("ok").GetBoolean().Should().BeTrue();
            ack.GetProperty("message").GetString().Should().Be("Hiding 1 emitter and 1 light.");
            _world.Particles.IsHidden("fireball_trail", "sparks").Should().BeTrue();

            // A command without the lists leaves them alone.
            WriteCommand(2, "stop");
            TickUntilAck(2);
            _world.Particles.IsHidden("fireball_trail", "sparks").Should().BeTrue();

            // Any command with them replaces them, even one refused for lack of a character.
            WriteCommand(3, "play", effect: "fireball_impact", hidden: Array.Empty<string>(), hiddenLights: Array.Empty<string>());
            TickUntilAck(3);
            _world.Particles.HiddenEmitterCount.Should().Be(0);
            _world.Particles.HiddenLightCount.Should().Be(0);

            WriteCommand(4, "hide", hidden: Array.Empty<string>());
            TickUntilAck(4).GetProperty("message").GetString().Should().Be("Showing every emitter.");
        }

        [Fact]
        public void Ignores_stale_and_repeated_commands()
        {
            Directory.CreateDirectory(LinkDir);
            WriteCommand(5, "stop");
            TickUntilAck(5);

            // Left over from long ago, e.g. before this client started.
            WriteCommand(6, "explode", time: Now - 60_000);
            JsonElement status = Tick();
            status.GetProperty("ack").GetProperty("seq").GetInt64().Should().Be(5);

            // An older sequence number.
            WriteCommand(4, "explode");
            status = Tick();
            status.GetProperty("ack").GetProperty("seq").GetInt64().Should().Be(5);
        }
    }
}
