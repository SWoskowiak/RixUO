// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Game;
using ClassicUO.Game.Audio;
using ClassicUO.Game.Particles;
using ClassicUO.UnitTests.Game.Particles;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Audio
{
    public class RainAmbienceTests
    {
        private const int RATE = 8000;
        private const int CHUNK = 160; // 20 ms

        /// <summary>White noise at a fixed level; each pass is a different stretch, like the recording's.</summary>
        private sealed class NoiseSource : IPcmSource
        {
            private readonly Random _random;

            public NoiseSource(int seed)
            {
                _random = new Random(seed);
            }

            public int Read(short[] buffer, int offset, int frames)
            {
                for (int i = 0; i < frames * 2; i++)
                {
                    buffer[offset + i] = (short)_random.Next(-3000, 3001);
                }

                return frames;
            }

            public void Dispose()
            {
            }
        }

        private static RainAmbienceSettings Settings() => new RainAmbienceSettings
        {
            Gain = 1f,
            LightVolume = 0.5f,
            HeavyVolume = 1f,
            IndoorVolume = 0.7f,
            IndoorCutoffHz = 500f,
            IndoorSeconds = 0.4f,
            FadeInSeconds = 0.5f,
            FadeOutSeconds = 0.5f,
            LevelSeconds = 0.5f,
            LoopCrossfadeSeconds = 0.5f
        };

        private static (RainAmbienceMixer mixer, List<int> opened) Create(long loopFrames = RATE * 2)
        {
            var opened = new List<int>();
            var mixer = new RainAmbienceMixer(() => { opened.Add(opened.Count); return new NoiseSource(opened.Count); }, loopFrames, RATE, Settings());

            return (mixer, opened);
        }

        private static double Rms(short[] pcm)
        {
            double sum = 0;

            foreach (short s in pcm)
            {
                sum += (double)s * s;
            }

            return Math.Sqrt(sum / pcm.Length);
        }

        /// <summary>Energy of the sample-to-sample change: high frequencies, which the indoor low-pass removes.</summary>
        private static double Hiss(short[] pcm)
        {
            double sum = 0;

            for (int i = 2; i < pcm.Length; i += 2)
            {
                double d = pcm[i] - pcm[i - 2];
                sum += d * d;
            }

            return Math.Sqrt(sum / (pcm.Length / 2));
        }

        private static short[] Mix(RainAmbienceMixer mixer, float seconds)
        {
            int chunks = (int)Math.Round(seconds * RATE / CHUNK);
            var all = new short[chunks * CHUNK * 2];
            var chunk = new short[CHUNK * 2];

            for (int i = 0; i < chunks; i++)
            {
                mixer.Mix(chunk, CHUNK);
                Array.Copy(chunk, 0, all, i * CHUNK * 2, chunk.Length);
            }

            return all;
        }

        [Fact]
        public void LoopsWithoutADipOrBumpAtTheSeam()
        {
            var (mixer, opened) = Create();
            mixer.TargetLevel = 1f;
            Mix(mixer, 1f); // past the fade in

            var windows = new List<double>();

            for (int i = 0; i < 60; i++)
            {
                windows.Add(Rms(Mix(mixer, 0.1f)));
            }

            opened.Count.Should().BeGreaterOrEqualTo(3, "six seconds of a two second loop goes round more than twice");
            double mean = windows.Average();

            foreach (double w in windows)
            {
                (20 * Math.Log10(w / mean)).Should().BeInRange(-1.5, 1.5, "equal-power crossfades keep the loudness steady");
            }
        }

        [Fact]
        public void GoingIndoorsMufflesAndQuietensSmoothlyAndQuickly()
        {
            var (mixer, _) = Create();
            mixer.TargetLevel = 1f;
            Mix(mixer, 1f);

            short[] outdoors = Mix(mixer, 0.5f);

            mixer.Indoors = true;
            Mix(mixer, 0.2f);
            mixer.IndoorMix.Should().BeInRange(0.3f, 0.7f, "halfway through the blend");

            Mix(mixer, 0.3f);
            mixer.IndoorMix.Should().Be(1f, "the blend takes IndoorSeconds");
            short[] indoors = Mix(mixer, 0.5f);

            Rms(indoors).Should().BeLessThan(Rms(outdoors) * 0.7, "quieter indoors");
            (Hiss(indoors) / Rms(indoors)).Should().BeLessThan(Hiss(outdoors) / Rms(outdoors) * 0.5, "muffled: the highs are filtered out");

            mixer.Indoors = false;
            Mix(mixer, 0.4f);
            mixer.IndoorMix.Should().Be(0f, "and back outdoors just as quickly");
        }

        [Fact]
        public void TheBlendHasNoJumps()
        {
            var (mixer, _) = Create();
            mixer.TargetLevel = 1f;
            Mix(mixer, 1f);

            var loudness = new List<float>();
            mixer.Indoors = true;

            for (int i = 0; i < 30; i++)
            {
                Mix(mixer, CHUNK / (float)RATE);
                loudness.Add(mixer.Loudness);
            }

            for (int i = 1; i < loudness.Count; i++)
            {
                Math.Abs(loudness[i] - loudness[i - 1]).Should().BeLessThan(0.05f, "the volume eases over many chunks");
            }
        }

        [Fact]
        public void FadesInWhenRainStartsAndOutWhenItStops()
        {
            var (mixer, _) = Create();
            mixer.TargetLevel = 0.8f;

            Mix(mixer, 0.1f);
            mixer.Loudness.Should().BeLessThan(0.1f, "it fades in");

            Mix(mixer, 0.5f);
            mixer.Loudness.Should().BeApproximately(0.8f, 0.01f);
            mixer.IsSilent.Should().BeFalse();

            mixer.TargetLevel = 0f;
            Mix(mixer, 0.2f);
            mixer.Loudness.Should().BeInRange(0.01f, 0.7f, "it fades out");
            mixer.IsSilent.Should().BeFalse();

            Mix(mixer, 0.4f);
            mixer.IsSilent.Should().BeTrue();
        }

        [Fact]
        public void HeavierRainIsLouder()
        {
            var s = new RainAmbienceSettings();

            s.VolumeFor(0f).Should().Be(0f, "no rain, no sound");
            s.VolumeFor(0.01f).Should().BeApproximately(s.LightVolume, 0.01f);
            s.VolumeFor(1f).Should().Be(s.HeavyVolume);
            s.VolumeFor(0.5f).Should().BeGreaterThan(s.VolumeFor(0.2f));
            s.LightVolume.Should().BeLessThan(s.HeavyVolume);
        }

        [Fact]
        public void RainAmountFollowsTheServerAndThePreview()
        {
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 0, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 35, 40).Should().BeApproximately(0.5f, 0.001f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_RAIN, 70, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_STORM_APPROACH, 20, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_SNOW, 50, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, WeatherType.WT_STORM_BREWING, 50, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.Server, null, 0, 40).Should().Be(0f);

            RainAmbience.RainAmount(WeatherPreview.RainLight, null, 0, 40).Should().BeInRange(0.1f, 0.5f);
            RainAmbience.RainAmount(WeatherPreview.RainHeavy, null, 0, 40).Should().Be(1f);
            RainAmbience.RainAmount(WeatherPreview.None, WeatherType.WT_RAIN, 70, 40).Should().Be(0f);
            RainAmbience.RainAmount(WeatherPreview.SnowHeavy, WeatherType.WT_RAIN, 70, 40).Should().Be(0f);
        }

        private static string SoundsDirectory() => Path.Combine(ParticleTestLibrary.ShippedDataDirectory(), "..", "Sounds");

        [Fact]
        public void ShippedSettingsParse()
        {
            string json = File.ReadAllText(Path.Combine(SoundsDirectory(), RainAmbience.SETTINGS_FILE));
            RainAmbienceSettings s = JsonSerializer.Deserialize(json, AudioJsonContext.Default.RainAmbienceSettings);

            s.Should().NotBeNull();
            s.File.Should().Be("rain-ambience.mp3");
            s.HeavyVolume.Should().BeGreaterThan(s.LightVolume);
            s.IndoorVolume.Should().BeInRange(0.1f, 1f);
            s.Gain.Should().BeInRange(1f, 4.2f, "more clips the recording");
        }

        [Fact]
        public void ShippedRecordingLoopsInsideWhatTheDecoderGives()
        {
            byte[] mp3 = File.ReadAllBytes(Path.Combine(SoundsDirectory(), "rain-ambience.mp3"));
            Mp3Info info = Mp3Info.Read(mp3);

            info.SampleRate.Should().Be(44100);
            info.Frames.Should().Be(4710, "2 minutes 3 seconds of 1152-sample frames, re-encoded after the crackle repair");

            using var stream = new MP3Sharp.MP3Stream(new MemoryStream(mp3));
            var buffer = new byte[1 << 16];
            long bytes = 0;
            int n;

            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                bytes += n;
            }

            (bytes / 4).Should().BeGreaterOrEqualTo(info.DecodedFramesAtLeast, "the loop's crossfade must start before the real end");
        }
    }
}
