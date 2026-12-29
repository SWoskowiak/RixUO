// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.Audio
{
    /// <summary>A stream of interleaved 16-bit stereo PCM.</summary>
    internal interface IPcmSource : IDisposable
    {
        /// <summary>Reads up to <paramref name="frames"/> stereo frames into <paramref name="buffer"/> at <paramref name="offset"/> (in samples). Returns the frames read; 0 at the end.</summary>
        int Read(short[] buffer, int offset, int frames);
    }

    /// <summary>
    /// Mixes the rain ambience: loops a recording with a crossfade at the seam, fades the rain in
    /// and out as it starts and stops, follows its intensity, and blends to a muffled (low-passed),
    /// quieter sound while the player is indoors. Knows nothing about the device: the caller
    /// pulls PCM from <see cref="Mix"/> and plays it.
    /// </summary>
    internal sealed class RainAmbienceMixer : IDisposable
    {
        private readonly Func<IPcmSource> _open;
        private readonly long _loopFrames;
        private readonly int _sampleRate;

        private RainAmbienceSettings _settings;
        private long _crossfadeFrames;

        private IPcmSource _current, _next;
        private long _position, _nextPosition;

        private short[] _a = Array.Empty<short>(), _b = Array.Empty<short>();
        private float[] _dryL = Array.Empty<float>(), _dryR = Array.Empty<float>();

        // Smoothed state: values at the end of the last mixed chunk.
        private float _fade;   // 0 silent .. 1 raining (start/stop fade)
        private float _level;  // loudness for the rain's intensity
        private float _master; // the player's sound volume
        private float _indoor; // 0 outdoors .. 1 indoors (linear progress; eased when applied)
        private bool _started;

        private Biquad _lowL, _lowR;

        /// <param name="open">Opens the recording from its start.</param>
        /// <param name="loopFrames">Frames in one pass of the recording; the crossfade ends a pass this many frames in.</param>
        public RainAmbienceMixer(Func<IPcmSource> open, long loopFrames, int sampleRate, RainAmbienceSettings settings)
        {
            _open = open;
            _loopFrames = Math.Max(1, loopFrames);
            _sampleRate = Math.Max(1, sampleRate);
            Settings = settings;
        }

        public RainAmbienceSettings Settings
        {
            get => _settings;
            set
            {
                _settings = value ?? new RainAmbienceSettings();
                _crossfadeFrames = Math.Clamp((long)(_settings.LoopCrossfadeSeconds * _sampleRate), 1, _loopFrames / 4 + 1);
                _lowL.SetLowPass(_settings.IndoorCutoffHz, _sampleRate);
                _lowR.SetLowPass(_settings.IndoorCutoffHz, _sampleRate);
            }
        }

        /// <summary>Loudness for the rain's intensity (see <see cref="RainAmbienceSettings.VolumeFor"/>); 0 when it is not raining.</summary>
        public float TargetLevel { get; set; }

        /// <summary>The player's sound volume, 0..1 (0 when sound is off).</summary>
        public float MasterVolume { get; set; } = 1f;

        public bool Indoors { get; set; }

        /// <summary>How indoor the sound is right now, 0..1 (eased): the muffle and volume drop applied.</summary>
        public float IndoorMix => Ease(_indoor);

        /// <summary>Current loudness before the recording's gain: fade x level x master x indoor volume.</summary>
        public float Loudness => Amplitude(_fade, _level, _master, IndoorMix);

        /// <summary>The rain has stopped and faded out completely: the caller can stop playing.</summary>
        public bool IsSilent => _started && _fade <= 0f && TargetLevel <= 0f;

        /// <summary>Fills <paramref name="output"/> with <paramref name="frames"/> interleaved stereo frames.</summary>
        public void Mix(short[] output, int frames)
        {
            _started = true;
            EnsureBuffers(frames);
            ReadLooped(frames);

            float dt = frames / (float)_sampleRate;
            RainAmbienceSettings s = _settings;

            // Chunk start and end values of every smoothed control; samples interpolate between them.
            float fade0 = _fade, level0 = _level, master0 = _master, indoor0 = _indoor;

            bool raining = TargetLevel > 0f;
            _fade = Step(_fade, raining ? 1f : 0f, dt / Math.Max(0.01f, raining ? s.FadeInSeconds : s.FadeOutSeconds));

            if (raining)
            {
                // From silence the level jumps (the fade brings it in); otherwise it eases toward the new intensity.
                _level = fade0 <= 0f ? TargetLevel : Approach(_level, TargetLevel, dt, s.LevelSeconds);
            }

            _master = fade0 <= 0f ? MasterVolume : Approach(_master, MasterVolume, dt, 0.1f);
            _indoor = Step(_indoor, Indoors ? 1f : 0f, dt / Math.Max(0.01f, s.IndoorSeconds));

            float gain = s.Gain;

            for (int i = 0; i < frames; i++)
            {
                float t = (i + 1) / (float)frames;
                float m = Ease(Lerp(indoor0, _indoor, t));
                float amp = gain * Amplitude(Lerp(fade0, _fade, t), Lerp(level0, _level, t), Lerp(master0, _master, t), m);

                float l = _dryL[i], r = _dryR[i];
                float lowL = _lowL.Process(l), lowR = _lowR.Process(r);

                output[i * 2] = ToShort((l + (lowL - l) * m) * amp);
                output[i * 2 + 1] = ToShort((r + (lowR - r) * m) * amp);
            }
        }

        /// <summary>Forgets the playback position, so the next <see cref="Mix"/> starts the recording from the top.</summary>
        public void Reset()
        {
            _current?.Dispose();
            _next?.Dispose();
            _current = _next = null;
            _position = _nextPosition = 0;
            _fade = _level = _master = _indoor = 0f;
            _started = false;
            _lowL.Clear();
            _lowR.Clear();
        }

        public void Dispose()
        {
            Reset();
        }

        private float Amplitude(float fade, float level, float master, float indoorMix)
        {
            // Squared fade: a gentler start and a tail that dies away instead of cutting off.
            return fade * fade * level * master * Lerp(1f, _settings.IndoorVolume, indoorMix);
        }

        /// <summary>Reads the next frames into the dry buffers, crossfading into a fresh pass near the end of each pass.</summary>
        private void ReadLooped(int frames)
        {
            _current ??= _open();

            int done = 0;
            long crossfadeAt = _loopFrames - _crossfadeFrames;

            while (done < frames)
            {
                if (_next == null && _position >= crossfadeAt)
                {
                    _next = _open();
                    _nextPosition = 0;
                }

                if (_next == null)
                {
                    int want = (int)Math.Min(frames - done, crossfadeAt - _position);
                    ReadFrames(_current, _a, want);

                    for (int k = 0; k < want; k++)
                    {
                        _dryL[done + k] = _a[k * 2] / 32768f;
                        _dryR[done + k] = _a[k * 2 + 1] / 32768f;
                    }

                    _position += want;
                    done += want;

                    continue;
                }

                int n = (int)Math.Min(frames - done, _crossfadeFrames - _nextPosition);
                ReadFrames(_current, _a, n);
                ReadFrames(_next, _b, n);

                for (int k = 0; k < n; k++)
                {
                    // Equal power: the two passes are different stretches of rain, uncorrelated noise.
                    float x = (_nextPosition + k + 0.5f) / _crossfadeFrames * MathF.PI * 0.5f;
                    float gOut = MathF.Cos(x), gIn = MathF.Sin(x);
                    _dryL[done + k] = (_a[k * 2] * gOut + _b[k * 2] * gIn) / 32768f;
                    _dryR[done + k] = (_a[k * 2 + 1] * gOut + _b[k * 2 + 1] * gIn) / 32768f;
                }

                _position += n;
                _nextPosition += n;
                done += n;

                if (_nextPosition >= _crossfadeFrames)
                {
                    _current?.Dispose();
                    _current = _next;
                    _next = null;
                    _position = _nextPosition;
                }
            }
        }

        /// <summary>Reads exactly <paramref name="frames"/> frames, padding with silence past the end (or without a source).</summary>
        private static void ReadFrames(IPcmSource source, short[] buffer, int frames)
        {
            int got = 0;

            while (source != null && got < frames)
            {
                int n = source.Read(buffer, got * 2, frames - got);

                if (n <= 0)
                {
                    break;
                }

                got += n;
            }

            Array.Clear(buffer, got * 2, (frames - got) * 2);
        }

        private void EnsureBuffers(int frames)
        {
            if (_dryL.Length < frames)
            {
                _a = new short[frames * 2];
                _b = new short[frames * 2];
                _dryL = new float[frames];
                _dryR = new float[frames];
            }
        }

        private static float Step(float value, float target, float maxStep)
        {
            return value < target ? Math.Min(target, value + maxStep) : Math.Max(target, value - maxStep);
        }

        private static float Approach(float value, float target, float dt, float seconds)
        {
            return seconds <= 0f ? target : target + (value - target) * MathF.Exp(-dt * 3f / seconds);
        }

        private static float Ease(float t)
        {
            t = Math.Clamp(t, 0f, 1f);

            return t * t * (3f - 2f * t);
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static short ToShort(float v)
        {
            return (short)Math.Clamp(MathF.Round(v * 32767f), -32768f, 32767f);
        }

        /// <summary>A second-order Butterworth low-pass (RBJ cookbook), transposed direct form II.</summary>
        private struct Biquad
        {
            private float _b0, _b1, _b2, _a1, _a2, _z1, _z2;

            public void SetLowPass(float cutoffHz, int sampleRate)
            {
                float fc = Math.Clamp(cutoffHz, 20f, sampleRate * 0.45f);
                float w0 = 2f * MathF.PI * fc / sampleRate;
                float cos = MathF.Cos(w0);
                float alpha = MathF.Sin(w0) / (2f * 0.70710678f);
                float a0 = 1f + alpha;

                _b0 = (1f - cos) * 0.5f / a0;
                _b1 = (1f - cos) / a0;
                _b2 = _b0;
                _a1 = -2f * cos / a0;
                _a2 = (1f - alpha) / a0;
            }

            public float Process(float x)
            {
                float y = _b0 * x + _z1;
                _z1 = _b1 * x - _a1 * y + _z2;
                _z2 = _b2 * x - _a2 * y;

                return y;
            }

            public void Clear()
            {
                _z1 = _z2 = 0f;
            }
        }
    }
}
