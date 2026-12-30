// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Particles.Data;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Lets the particle editor (tools/particle-editor) drive the running client through files
    /// in the data folder's ".editor" subfolder, so the game never opens a network port:
    ///
    ///   .editor/command.json   written by the editor: play an effect, stop, or fire a binding
    ///   .editor/client.json    written here: heartbeat, player, and the result of the last command
    ///
    /// Nothing happens until the editor has created the folder. Commands older than a few
    /// seconds are ignored, so a client started later does not replay an old click. A command
    /// that arrives while saved changes are still reloading waits for the reload, so "save
    /// and play" always plays the new version.
    /// </summary>
    internal sealed class ParticleEditorLink
    {
        public const string FOLDER = ".editor";
        public const string COMMAND_FILE = "command.json";
        public const string STATUS_FILE = "client.json";

        private const double POLL_SECONDS = 0.1;
        private const double HEARTBEAT_SECONDS = 1.5;
        private const double MAX_RELOAD_WAIT_SECONDS = 3;
        private const long MAX_COMMAND_AGE_MS = 10_000;

        private readonly ParticleLibrary _library;
        private readonly string _directory;
        private readonly List<ParticleHandle> _played = new List<ParticleHandle>();
        private DateTime _commandStamp;
        private long _commandLength = -1;
        private long _lastSeq = -1;
        private EditorCommandFile _queued;
        private long _queuedAt;
        private long _nextPoll;
        private long _nextHeartbeat;
        private EditorAckFile _ack;
        private int _buffSignature;
        private Task _writing = Task.CompletedTask;
        private volatile bool _writeFailed;

        /// <param name="directory">Data folder to link through; defaults to the library's (tests pass their own).</param>
        public ParticleEditorLink(ParticleLibrary library, string directory = null)
        {
            _library = library;
            _directory = directory;
        }

        /// <summary>Call once per frame on the game thread.</summary>
        public void Update(World world)
        {
            long now = Stopwatch.GetTimestamp();

            string root = _directory ?? _library.DirectoryPath;

            if (now < _nextPoll || string.IsNullOrEmpty(root))
            {
                return;
            }

            _nextPoll = now + (long)(POLL_SECONDS * Stopwatch.Frequency);
            string dir = Path.Combine(root, FOLDER);

            if (!Directory.Exists(dir))
            {
                return;
            }

            ReadCommand(Path.Combine(dir, COMMAND_FILE), now);

            if (_queued != null && (!_library.IsReloadPending || Stopwatch.GetElapsedTime(_queuedAt).TotalSeconds > MAX_RELOAD_WAIT_SECONDS))
            {
                EditorCommandFile command = _queued;
                _queued = null;
                (bool ok, string message) = Execute(world, command);
                _ack = new EditorAckFile { Seq = command.Seq, Ok = ok, Message = message };
                _nextHeartbeat = 0;
            }

            int buffs = BuffSignature(world);

            if (buffs != _buffSignature)
            {
                _buffSignature = buffs;
                _nextHeartbeat = 0;
            }

            // While an earlier write is still going, or after a failed one, the next poll tries again.
            if ((now >= _nextHeartbeat || _writeFailed) && _writing.IsCompleted)
            {
                _nextHeartbeat = now + (long)(HEARTBEAT_SECONDS * Stopwatch.Frequency);
                _writeFailed = false;
                WriteStatus(Path.Combine(dir, STATUS_FILE), world);
            }
        }

        private void ReadCommand(string path, long now)
        {
            var info = new FileInfo(path);

            if (!info.Exists || (info.LastWriteTimeUtc == _commandStamp && info.Length == _commandLength))
            {
                return;
            }

            string json;

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
            catch (IOException)
            {
                return; // being replaced right now; the next poll reads it
            }

            _commandStamp = info.LastWriteTimeUtc;
            _commandLength = info.Length;

            EditorCommandFile command;

            try
            {
                command = JsonSerializer.Deserialize(json, ParticleJsonContext.Default.EditorCommandFile);
            }
            catch (JsonException)
            {
                return;
            }

            if (command == null || command.Seq <= _lastSeq)
            {
                return;
            }

            _lastSeq = command.Seq;
            long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - command.Time;

            if (age > MAX_COMMAND_AGE_MS || age < -MAX_COMMAND_AGE_MS)
            {
                return;
            }

            _queued = command; // a newer command replaces one still waiting for a reload
            _queuedAt = now;
        }

        private (bool ok, string message) Execute(World world, EditorCommandFile command)
        {
            string action = (command.Action ?? "").Trim().ToLowerInvariant();

            // Every command carries the editor's hidden emitters, so a restarted client catches up.
            if (command.Hidden != null || command.HiddenLights != null)
            {
                world.Particles.SetHidden(command.Hidden, command.HiddenLights);
            }

            if (action == "hide")
            {
                return (true, HiddenMessage(world.Particles));
            }

            if (action == "stop")
            {
                int stopped = StopPlayed(world);

                if (world.ParticleWeather.EditorEffect != null)
                {
                    world.ParticleWeather.EditorEffect = null;
                    stopped++;
                }

                stopped += world.ParticleBuffs.PreviewCount;
                world.ParticleBuffs.ClearPreviews();

                return (true, stopped == 1 ? "Stopped 1 effect." : $"Stopped {stopped} effects.");
            }

            if (!world.InGame || world.Player == null)
            {
                return (false, "Log in to a character first.");
            }

            switch (action)
            {
                case "play":
                {
                    string id = command.Effect?.Trim();

                    EffectDefinition effect = string.IsNullOrEmpty(id) ? null : _library.GetEffect(id);

                    if (effect == null)
                    {
                        return (false, $"The game has no effect named '{id}'. Check the warnings for errors in its file.");
                    }

                    StopPlayed(world);

                    if (effect.IsWeather)
                    {
                        // Weather covers the view and runs until stopped, replacing the current weather.
                        world.ParticleWeather.EditorEffect = id;

                        return (true, $"Weather is now {id}. Press stop to go back to the normal weather.");
                    }

                    world.ParticleWeather.EditorEffect = null;
                    ParticleHandle handle = PlayAtPlayer(world, id, command.Height ?? 6f);

                    if (!handle.IsValid)
                    {
                        return (false, "Particles are turned off (enabled is false in config.json).");
                    }

                    _played.Add(handle);

                    return (true, $"Playing {id}.");
                }

                case "fire":
                {
                    BindingDefinition binding = _library.FindBindingByName(command.Binding);

                    if (binding == null)
                    {
                        return (false, $"The game has no binding named '{command.Binding}'.");
                    }

                    if (binding.IsBuff)
                    {
                        // A buff binding has nothing to fire: show its effect as if the buff were up.
                        bool on = world.ParticleBuffs.TogglePreview(binding.Buff);
                        string name = binding.Name ?? binding.Attach;

                        return (true, on ? $"Showing {name} on you as if the buff were up. Fire again or press stop to end it." : $"Stopped showing {name}.");
                    }

                    ParticleHandle shown = FireBinding(world, binding, command.Tiles ?? 6);

                    if (binding.IsItem)
                    {
                        _played.Add(shown);

                        return (true, $"Showing {binding.Name} on the tile in front of you, as on one of its items. Press stop to end it.");
                    }

                    return (true, binding.IsSoundOnly ? $"Played {binding.Name} on you as if its sound had played there." : $"Fired {binding.Name}.");
                }

                default:
                    return (false, $"Unknown command '{command.Action}'.");
            }
        }

        private static string HiddenMessage(ParticleSystem particles)
        {
            int emitters = particles.HiddenEmitterCount;
            int lights = particles.HiddenLightCount;

            if (emitters == 0 && lights == 0)
            {
                return "Showing every emitter.";
            }

            string e = emitters == 1 ? "1 emitter" : $"{emitters} emitters";
            string l = lights == 1 ? "1 light" : $"{lights} lights";

            return "Hiding " + (lights == 0 ? e : emitters == 0 ? l : $"{e} and {l}") + ".";
        }

        private int StopPlayed(World world)
        {
            int count = 0;

            foreach (ParticleHandle h in _played)
            {
                if (h.IsValid && !h.Instance.Stopped)
                {
                    world.Particles.Stop(h);
                    count++;
                }
            }

            _played.Clear();

            return count;
        }

        internal static List<string> DetectedNames(World world)
        {
            ParticleBuffs buffs = world.ParticleBuffs;

            if (world.Player == null || buffs.ServerSendsBuffs)
            {
                return null;
            }

            var names = new List<string>(2);

            foreach (BuffIconType type in StatBuffDetector.Known)
            {
                if (buffs.Detected.Has((int)type))
                {
                    names.Add(type.ToString());
                }
            }

            return names;
        }

        private static int BuffSignature(World world)
        {
            PlayerMobile player = world.Player;

            if (player == null)
            {
                return 0;
            }

            StatBuffDetector d = world.ParticleBuffs.Detected;
            int sum = player.BuffIcons.Count;

            foreach (BuffIconType type in StatBuffDetector.Known)
            {
                sum = sum * 3 + (d.Has((int)type) ? 1 : 0);
            }

            foreach (BuffIconType type in player.BuffIcons.Keys)
            {
                sum = sum * 31 + (int)type;
            }

            return sum;
        }

        /// <summary>Buff icon names, or numbers for icons the client has no name for.</summary>
        internal static List<string> BuffNames(PlayerMobile player)
        {
            if (player == null)
            {
                return null;
            }

            var names = new List<string>(player.BuffIcons.Count);

            foreach (BuffIconType type in player.BuffIcons.Keys)
            {
                names.Add(Enum.IsDefined(type) ? type.ToString() : ((int)type).ToString());
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);

            return names;
        }

        private void WriteStatus(string path, World world)
        {
            var status = new EditorStatusFile
            {
                Pid = Environment.ProcessId,
                Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                InGame = world.InGame && world.Player != null,
                Player = world.Player?.Name,
                Version = _library.Version,
                Effects = _library.EffectCount,
                Warnings = _library.LastErrors.Count,
                Particles = world.Particles.ParticleCount,
                Buffs = BuffNames(world.Player),
                DetectedBuffs = DetectedNames(world),
                Ack = _ack
            };

            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(status, ParticleJsonContext.Default.EditorStatusFile);

            _writing = Task.Run(() =>
            {
                string tmp = path + $".{Environment.ProcessId}.tmp";

                try
                {
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, path, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // The editor may be reading it.
                    _writeFailed = true;

                    try
                    {
                        File.Delete(tmp);
                    }
                    catch
                    {
                        // ignored
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"Particles: editor status not written: {ex.Message}");
                }
            });
        }

        // --------------------------------------------------------------------------------
        // Test actions, shared with the -particle and -fireball chat commands
        // --------------------------------------------------------------------------------

        public static ParticleHandle PlayAtPlayer(World world, string effectId, float height)
        {
            PlayerMobile p = world.Player;

            return world.Particles.Play(effectId, new Vector3(p.X, p.Y, p.Z + height));
        }

        /// <summary>
        /// Spawns a local game effect the way a server would, so the binding attaches its
        /// particles: moving bindings fly from the player toward where they face, the rest play
        /// on the player's tile. Bindings matched only by particle number borrow the fireball
        /// graphic; a binding that needs a sound has it logged first. A sound-only binding
        /// plays its impact on the player (sized from your Magery if it has an area), and an
        /// item binding plays its attach effect on the tile in front of the player and returns
        /// it, to stop later.
        /// </summary>
        public static ParticleHandle FireBinding(World world, BindingDefinition binding, int tiles)
        {
            PlayerMobile player = world.Player;

            if (binding.IsItem)
            {
                (int fx, int fy) = Facing(player);

                return world.Particles.Play(binding.Attach, new Vector3(player.X + fx, player.Y + fy, player.Z + binding.Height));
            }

            if (binding.IsSoundOnly)
            {
                ParticleHandle h = world.Particles.Play(binding.Impact, new Vector3(player.X, player.Y, player.Z + binding.ImpactHeight));

                if (binding.Area != null)
                {
                    world.Particles.SetArea(h, binding.Area.Tiles(world.PlayerSkill("Magery")));
                }

                return h;
            }

            if (binding.Sound >= 0)
            {
                world.ParticleSounds.Add(binding.Sound, player.X, player.Y, Time.Ticks);
            }

            ushort graphic = binding.Graphic >= 0 ? (ushort)binding.Graphic : (ushort)0x36D4;
            ushort particle = binding.Particle > 0 ? (ushort)binding.Particle : (ushort)0;
            GraphicEffectType type = binding.Type switch
            {
                BindingEffectType.Fixed => GraphicEffectType.FixedXYZ,
                BindingEffectType.Lightning => GraphicEffectType.Lightning,
                _ => GraphicEffectType.Moving
            };

            Fire(world, type, graphic, particle, tiles);

            return default;
        }

        private static (int dx, int dy) Facing(PlayerMobile p) => ((Direction)((int)p.Direction & 7)) switch
        {
            Direction.North => (0, -1),
            Direction.Right => (1, -1),
            Direction.East => (1, 0),
            Direction.Down => (1, 1),
            Direction.South => (0, 1),
            Direction.Left => (-1, 1),
            Direction.West => (-1, 0),
            _ => (-1, -1)
        };

        public static void Fire(World world, GraphicEffectType type, ushort graphic, ushort particle, int tiles)
        {
            PlayerMobile p = world.Player;
            tiles = Math.Clamp(tiles, 1, 18);
            (int dx, int dy) = Facing(p);

            bool moving = type == GraphicEffectType.Moving;
            ushort tx = moving ? (ushort)(p.X + dx * tiles) : p.X;
            ushort ty = moving ? (ushort)(p.Y + dy * tiles) : p.Y;

            world.SpawnEffect
            (
                type,
                moving ? p.Serial : 0,
                0,
                graphic,
                0,
                p.X,
                p.Y,
                p.Z,
                tx,
                ty,
                p.Z,
                moving ? (byte)7 : (byte)10,
                moving ? 0 : 30,
                false,
                moving,
                false,
                GraphicEffectBlendMode.Normal,
                particle
            );
        }
    }
}
