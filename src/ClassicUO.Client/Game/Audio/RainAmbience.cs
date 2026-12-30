// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text.Json;
using ClassicUO.Game.Particles;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework.Audio;
using MP3Sharp;

namespace ClassicUO.Game.Audio
{
    /// <summary>
    /// Plays the rain ambience while it rains: a looping recording, louder for heavier rain and
    /// muffled and quieter indoors (see <see cref="RainAmbienceMixer"/>). Streams the MP3 as it
    /// plays; the recording and its settings live in Data/Sounds.
    /// </summary>
    internal sealed class RainAmbience : IDisposable
    {
        /// <summary>Overrides the sounds folder (else Data/Sounds beside the particles' folder or the client).</summary>
        public const string DIRECTORY_ENV = "RIXUO_SOUNDS_DIR";
        public const string SETTINGS_FILE = "rain-ambience.json";

        private const int CHUNK_FRAMES = 1600;      // about 36 ms at 44.1 kHz
        private const int QUEUED_CHUNKS = 4;        // keep about 145 ms queued: changes are heard that soon
        private const float SETTINGS_CHECK_SECONDS = 1f;
        private const float RETRY_SECONDS = 10f;

        private readonly string _directory;
        private readonly short[] _pcm = new short[CHUNK_FRAMES * 2];
        private readonly byte[] _bytes = new byte[CHUNK_FRAMES * 4];

        private RainAmbienceSettings _settings = new RainAmbienceSettings();
        private DateTime _settingsTime;
        private float _sinceCheck, _retryIn;

        private byte[] _mp3;
        private string _mp3Path;
        private Mp3Info _info;

        private RainAmbienceMixer _mixer;
        private DynamicSoundEffectInstance _instance;

        public RainAmbience(string directory = null)
        {
            _directory = directory ?? ResolveDirectory();
        }

        public bool IsPlaying => _instance != null;

        public static string ResolveDirectory()
        {
            string fromEnv = Environment.GetEnvironmentVariable(DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return Path.GetFullPath(fromEnv);
            }

            // In development the particles' folder points into the repo; its sibling holds the sounds.
            string particles = Environment.GetEnvironmentVariable(ParticleLibrary.DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(particles))
            {
                string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(particles).TrimEnd('\\', '/')) ?? "", "Sounds");

                if (Directory.Exists(sibling))
                {
                    return sibling;
                }
            }

            return Path.Combine(AppContext.BaseDirectory, "Data", "Sounds");
        }

        /// <summary>
        /// How much it rains, 0..1, for the sound: 0 for none (snow, a brewing storm, a preview of
        /// no weather), the server's density for rain, 1 for a storm. Previews of rain count too.
        /// </summary>
        public static float RainAmount(WeatherPreview preview, WeatherType? weather, byte count, int heavyAt)
        {
            switch (preview)
            {
                case WeatherPreview.RainLight: return Math.Clamp(heavyAt * 0.5f / ParticleWeather.MAX_DENSITY, 0.01f, 1f);
                case WeatherPreview.RainHeavy: return 1f;
                case WeatherPreview.Server:
                case WeatherPreview.Biomes:
                case WeatherPreview.Classic: break;
                default: return 0f;
            }

            if (count == 0)
            {
                return 0f;
            }

            return weather switch
            {
                WeatherType.WT_RAIN => Math.Clamp(count / (float)ParticleWeather.MAX_DENSITY, 0.01f, 1f),
                WeatherType.WT_STORM_APPROACH => 1f,
                _ => 0f
            };
        }

        /// <param name="amount">How much it rains (see <see cref="RainAmount"/>); 0 fades the sound out.</param>
        /// <param name="share">How much of that is heard, 0..1: less near the edge of the rain.</param>
        /// <param name="indoors">The player is under a roof or ceiling.</param>
        /// <param name="masterVolume">The player's sound volume, 0..1; 0 stops at once.</param>
        public void Update(float amount, float share, bool indoors, float masterVolume, float dt)
        {
            if (masterVolume <= 0f)
            {
                Stop();

                return;
            }

            if (_mixer == null)
            {
                _retryIn -= dt;

                if (amount <= 0f || _retryIn > 0f || !Start())
                {
                    return;
                }
            }

            CheckSettings(dt);

            _mixer.TargetLevel = _settings.VolumeFor(amount) * Math.Clamp(share, 0f, 1f);
            _mixer.MasterVolume = Math.Clamp(masterVolume, 0f, 1f);
            _mixer.Indoors = indoors;

            try
            {
                while (_instance.PendingBufferCount < QUEUED_CHUNKS)
                {
                    _mixer.Mix(_pcm, CHUNK_FRAMES);
                    Buffer.BlockCopy(_pcm, 0, _bytes, 0, _bytes.Length);
                    _instance.SubmitBuffer(_bytes, 0, _bytes.Length);
                }

                if (_instance.State != SoundState.Playing)
                {
                    _instance.Play();
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"Rain ambience stopped: {ex.Message}");
                Stop();
                _retryIn = RETRY_SECONDS;

                return;
            }

            if (_mixer.IsSilent)
            {
                Stop();
            }
        }

        public void Stop()
        {
            if (_instance != null)
            {
                _instance.Stop();
                _instance.Dispose();
                _instance = null;
            }

            _mixer?.Dispose();
            _mixer = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private bool Start()
        {
            try
            {
                LoadSettings();

                string path = Path.Combine(_directory, _settings.File ?? "");

                if (_mp3 == null || !string.Equals(_mp3Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    byte[] data = File.ReadAllBytes(path);
                    Mp3Info info = Mp3Info.Read(data);

                    if (info.Frames < 8)
                    {
                        throw new InvalidDataException($"{path} has no MPEG-1 layer III audio");
                    }

                    _mp3 = data;
                    _mp3Path = path;
                    _info = info;
                }

                byte[] mp3 = _mp3;
                _mixer = new RainAmbienceMixer(() => new Mp3Source(mp3), _info.DecodedFramesAtLeast, _info.SampleRate, _settings);
                _instance = new DynamicSoundEffectInstance(_info.SampleRate, AudioChannels.Stereo);

                return true;
            }
            catch (Exception ex)
            {
                Log.Warn($"Rain ambience unavailable: {ex.Message}");
                Stop();
                _retryIn = RETRY_SECONDS;

                return false;
            }
        }

        private void LoadSettings()
        {
            string path = Path.Combine(_directory, SETTINGS_FILE);
            _sinceCheck = 0f;

            if (!File.Exists(path))
            {
                _settingsTime = default;

                return;
            }

            _settingsTime = File.GetLastWriteTimeUtc(path);

            try
            {
                _settings = JsonSerializer.Deserialize(File.ReadAllText(path), AudioJsonContext.Default.RainAmbienceSettings) ?? new RainAmbienceSettings();
            }
            catch (Exception ex)
            {
                Log.Warn($"{SETTINGS_FILE}: {ex.Message}");
            }
        }

        /// <summary>Reloads the settings when the file changes, so they can be tuned while it rains.</summary>
        private void CheckSettings(float dt)
        {
            _sinceCheck += dt;

            if (_sinceCheck < SETTINGS_CHECK_SECONDS)
            {
                return;
            }

            _sinceCheck = 0f;
            string path = Path.Combine(_directory, SETTINGS_FILE);
            DateTime time = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;

            if (time != _settingsTime)
            {
                LoadSettings();
                _mixer.Settings = _settings;
            }
        }

        /// <summary>Decodes an MP3 held in memory.</summary>
        private sealed class Mp3Source : IPcmSource
        {
            private readonly MP3Stream _stream;
            private byte[] _bytes = Array.Empty<byte>();

            public Mp3Source(byte[] mp3)
            {
                _stream = new MP3Stream(new MemoryStream(mp3, false));
            }

            public int Read(short[] buffer, int offset, int frames)
            {
                int count = frames * 4;

                if (_bytes.Length < count)
                {
                    _bytes = new byte[count];
                }

                int got = _stream.Read(_bytes, 0, count) / 4;
                Buffer.BlockCopy(_bytes, 0, buffer, offset * 2, got * 4);

                return got;
            }

            public void Dispose()
            {
                _stream.Dispose();
            }
        }
    }

    /// <summary>Frame count and format of an MPEG-1 layer III file, from its frame headers.</summary>
    internal readonly struct Mp3Info
    {
        private static readonly int[] BITRATES = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] RATES = { 44100, 48000, 32000 };

        public readonly int Frames;
        public readonly int SampleRate;

        private Mp3Info(int frames, int sampleRate)
        {
            Frames = frames;
            SampleRate = sampleRate;
        }

        /// <summary>
        /// Frames the decoder gives at least: 1152 per MP3 frame, less two frames for the one the
        /// decoder holds back and a margin, so a loop's crossfade starts before the real end.
        /// </summary>
        public long DecodedFramesAtLeast => Math.Max(0, Frames - 2) * 1152L;

        public static Mp3Info Read(byte[] data)
        {
            int p = 0;

            if (data.Length >= 10 && data[0] == 'I' && data[1] == 'D' && data[2] == '3')
            {
                p = 10 + ((data[6] & 0x7F) << 21 | (data[7] & 0x7F) << 14 | (data[8] & 0x7F) << 7 | (data[9] & 0x7F));
            }

            int frames = 0, rate = 0;

            while (p + 4 <= data.Length)
            {
                // MPEG-1, layer III: 0xFFFA or 0xFFFB.
                if (data[p] != 0xFF || (data[p + 1] & 0xFE) != 0xFA)
                {
                    p++;

                    continue;
                }

                int bitrate = data[p + 2] >> 4, rateIndex = (data[p + 2] >> 2) & 3, pad = (data[p + 2] >> 1) & 1;

                if (bitrate == 0 || bitrate == 15 || rateIndex == 3)
                {
                    p++;

                    continue;
                }

                rate = RATES[rateIndex];
                p += 144 * BITRATES[bitrate] * 1000 / rate + pad;
                frames++;
            }

            return new Mp3Info(frames, rate);
        }
    }
}
