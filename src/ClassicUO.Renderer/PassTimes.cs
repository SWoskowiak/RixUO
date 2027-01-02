// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    /// <summary>What a frame is made of, for <see cref="PassTimes"/>. In the order they are listed.</summary>
    public enum FramePass
    {
        Update,
        Plugins,
        Particles,
        InView,
        LightPrepare,
        World,
        Shapes,
        Air,
        Fire,
        SunMap,
        Spread,
        SnowMaps,
        Snow,
        Wet,
        Sky,
        Lamps,
        EffectLights,
        Compose,
        Mirror,
        CutFade,
        Interface,
        Panel,
        Screen,
        Present,
        Other
    }

    /// <summary>
    /// How long each part of a frame takes, on the processor and on the graphics card (-fps). Costs nothing while it is off.
    /// <para>
    /// There are no timers of the card to ask, so its times are made by waiting for it: before a pass until it is idle, and after it
    /// until it is done. One pass at a time, a few times a second, so that frames stay nearly as fast as they are.
    /// </para>
    /// </summary>
    public static class PassTimes
    {
        /// <summary>So many frames are kept for the graph.</summary>
        public const int HISTORY = 450;

        private const double SAMPLE_MS = 100, AVERAGE_MS = 500, PEAK_MS = 2000;

        /// <summary>What they are called, the shader that draws them (none: only the processor works), by <see cref="FramePass"/>.</summary>
        public static readonly (string Name, string Shader)[] Passes =
        {
            ("Game logic and network", null),
            ("Plugins (Razor)", null),
            ("Particle movement", null),
            ("Finding what is in view", null),
            ("Light preparation", null),
            ("Ground, buildings, people", "IsometricWorld"),
            ("Furniture shading", "ShapeLight"),
            ("Smoke, rain, falling snow", "Particles: Air"),
            ("Fire and glow", "Particles: Emissive"),
            ("Sun shadow map", "WorldLight: Caster"),
            ("Light spreading in rooms", null),
            ("Snow and road maps", null),
            ("Snow on the ground", "WorldLight: Snow"),
            ("Wet surfaces", "WorldLight: Wet"),
            ("Sun, sky and room light", "WorldLight: Sky"),
            ("Lamps and windows", "IsometricWorld: Light"),
            ("Torches and spell light", "Particles: Light"),
            ("Joining light, water, snow", "WorldLight: Composite"),
            ("Reflections in the rain", "WorldLight: Mirror"),
            ("Roof fading", "CutFade"),
            ("Interface", "IsometricWorld"),
            ("This window", null),
            ("Copy to the screen", "IsometricWorld"),
            ("Waiting for card or screen", null),
            ("Everything else", null)
        };

        public struct Entry
        {
            /// <summary>Milliseconds a frame, lately.</summary>
            public double Cpu, Gpu;

            /// <summary>The most it took in one frame of the last few seconds.</summary>
            public double CpuPeak => Math.Max(_peak, _peakBefore);

            /// <summary>Whether it was part of a frame lately, and whether the card's time is known.</summary>
            public bool Runs, HasGpu;

            internal double _now, _gpuNow, _peak, _peakBefore, _idle;
            internal bool _ran;
        }

        /// <summary>A measurement: it ends when disposed.</summary>
        public struct Scope : IDisposable
        {
            internal int Pass;   // one more than it is: 0 measures nothing
            internal long Start, Stalled, Children;

            public void Dispose()
            {
                if (Pass != 0)
                {
                    End(ref this);
                    Pass = 0;
                }
            }
        }

        private static readonly Entry[] _entries = new Entry[Passes.Length];
        private static readonly float[] _intervals = new float[HISTORY], _works = new float[HISTORY];
        private static readonly byte[] _pixel = new byte[4];
        private static GraphicsDevice _device;
        private static Texture2D _texture;
        private static bool _wanted;
        private static long _frameStart, _stalled, _children;
        private static double _calm, _sinceSample, _sincePeak, _baseline;
        private static int _sampled = -1, _next;
        private static TimeSpan _pauses;

        public static bool On { get; private set; }

        /// <summary>Whether the card's times are measured.</summary>
        public static bool MeasuresGpu { get; private set; }

        public static ReadOnlySpan<Entry> Entries => _entries;

        /// <summary>Of the last frames, the time from one to the next and the processor's part in it, in milliseconds: rings, <see cref="Newest"/> the place of the last.</summary>
        public static ReadOnlySpan<float> Intervals => _intervals;
        public static ReadOnlySpan<float> Works => _works;
        public static int Newest { get; private set; }

        /// <summary>The last frame that took much longer than those before: how long, what made it so and how long that took, and when (Stopwatch).</summary>
        public static (double Ms, string By, double ByMs, long At) LastHitch { get; private set; }

        /// <summary>Starts with the next frame. <paramref name="gpu"/>: the card's times too (OpenGL cannot be waited for this way).</summary>
        public static void Start(GraphicsDevice device, bool gpu)
        {
            _device = device;
            MeasuresGpu = gpu && device != null;
            _wanted = true;
        }

        public static void Stop() => _wanted = false;

        /// <summary>Measures what is done until the result is disposed. What is measured inside it counts for that alone.</summary>
        public static Scope Measure(FramePass pass)
        {
            if (!On)
            {
                return default;
            }

            if (_sampled == (int)pass)
            {
                Wait();
            }

            var scope = new Scope { Pass = (int)pass + 1, Stalled = _stalled, Children = _children, Start = Stopwatch.GetTimestamp() };
            _children = 0;

            return scope;
        }

        private static void End(ref Scope scope)
        {
            long total = Stopwatch.GetTimestamp() - scope.Start - (_stalled - scope.Stalled);
            Add((FramePass)(scope.Pass - 1), Ms(total - _children));
            _children = scope.Children + total;

            if (On && _sampled == scope.Pass - 1)
            {
                // All that was drawn since is sent to the card now.
                _entries[_sampled]._gpuNow += Math.Max(0, Wait() - _baseline);
            }
        }

        private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        /// <summary>Waits until the card has done all it was given; how long that took.</summary>
        private static double Wait()
        {
            long start = Stopwatch.GetTimestamp();

            try
            {
                if (_texture == null || _texture.IsDisposed)
                {
                    _texture = new Texture2D(_device, 1, 1);
                    _texture.SetData(_pixel);
                }

                // Reading anything back waits for everything before it.
                _texture.GetData(_pixel);
            }
            catch (Exception)
            {
                MeasuresGpu = false;
                _sampled = -1;
            }

            long took = Stopwatch.GetTimestamp() - start;
            _stalled += took;

            return Ms(took);
        }

        /// <summary>A frame begins, and the one before it is over.</summary>
        public static void NextFrame()
        {
            if (!On && !_wanted)
            {
                return;
            }

            long now = Stopwatch.GetTimestamp();

            if (On && _wanted)
            {
                TimeSpan pauses = GC.GetTotalPauseDuration();
                Finish(Ms(now - _frameStart), Ms(_stalled), (pauses - _pauses).TotalMilliseconds, _sampled >= 0 || _stalled > 0);
                _pauses = pauses;
            }
            else
            {
                Reset();
                On = _wanted;
                _pauses = GC.GetTotalPauseDuration();
            }

            _frameStart = now;
            _stalled = _children = 0;
            _sampled = -1;

            if (On && MeasuresGpu && _sinceSample >= SAMPLE_MS)
            {
                _sinceSample = 0;
                PickSample();
            }
        }

        internal static void Reset()
        {
            Array.Clear(_entries);
            Array.Clear(_intervals);
            Array.Clear(_works);
            Newest = HISTORY - 1;
            LastHitch = default;
            _calm = _sinceSample = _sincePeak = _baseline = 0;
            _next = 0;
        }

        private static void PickSample()
        {
            for (int i = 0; i < _entries.Length; i++, _next++)
            {
                if (_next >= _entries.Length)
                {
                    _next = 0;
                }

                if (_next == 0)
                {
                    // What waiting itself takes, with nothing to wait for.
                    Wait();
                    double empty = Wait();
                    _baseline = _baseline == 0 ? empty : _baseline + (empty - _baseline) * 0.3;
                }

                if (_entries[_next].Runs && Passes[_next].Shader != null)
                {
                    _sampled = _next++;

                    return;
                }
            }
        }

        /// <summary>Takes a frame into the averages. <paramref name="waited"/>: how long of it was spent in measuring.</summary>
        internal static void Finish(double interval, double waited, double paused, bool measured)
        {
            // A frame measured in would not have waited; but what makes it longer than the last one beyond that is real.
            double took = measured ? Math.Max(interval - waited, Math.Min(interval, _calm)) : interval;

            if (!measured)
            {
                _calm = interval;
            }

            double usual = Average(30), work = 0, most = 0;
            int by = -1;
            double share = 1 - Math.Exp(-took / AVERAGE_MS);
            _sinceSample += interval;
            _sincePeak += interval;
            bool turn = _sincePeak >= PEAK_MS;

            for (int i = 0; i < _entries.Length; i++)
            {
                ref Entry e = ref _entries[i];

                if (e._now - e.Cpu > most)
                {
                    most = e._now - e.Cpu;
                    by = i;
                }

                e.Cpu += (e._now - e.Cpu) * (e.Runs ? share : 1);
                e._idle = e._ran ? 0 : e._idle + interval;
                e.Runs = e._ran || e.Runs && e._idle < PEAK_MS;

                if (turn)
                {
                    e._peakBefore = e._peak;
                    e._peak = 0;
                }

                e._peak = Math.Max(e._peak, e._now);

                if (i == _sampled && e._ran)
                {
                    e.Gpu = e.HasGpu ? e.Gpu + (e._gpuNow - e.Gpu) * 0.4 : e._gpuNow;
                    e.HasGpu = true;
                }

                if (!e.Runs)
                {
                    e.HasGpu = false;
                    e.Gpu = e.Cpu = 0;
                }

                if (i != (int)FramePass.Present)
                {
                    work += e._now;
                }

                e._now = e._gpuNow = 0;
                e._ran = false;
            }

            if (turn)
            {
                _sincePeak = 0;
            }

            if (usual > 0 && took > usual * 1.8 && took - usual > 4)
            {
                double more = took - usual;
                LastHitch = paused > more * 0.4 && paused > most * 0.5 ? (took, "memory clean-up", paused, Stopwatch.GetTimestamp())
                    : most > more * 0.3 ? (took, Passes[by].Name, most, Stopwatch.GetTimestamp())
                    : (took, "outside of the client", more, Stopwatch.GetTimestamp());
            }

            Newest = (Newest + 1) % HISTORY;
            _intervals[Newest] = (float)took;
            _works[Newest] = (float)Math.Min(work, took);
        }

        /// <summary>The time from one frame to the next, over the last <paramref name="frames"/>; 0 when there are not as many yet.</summary>
        public static double Average(int frames)
        {
            double sum = 0;

            for (int i = 0; i < frames; i++)
            {
                float one = _intervals[(Newest - i + HISTORY) % HISTORY];

                if (one <= 0)
                {
                    return 0;
                }

                sum += one;
            }

            return sum / frames;
        }

        internal static void Add(FramePass pass, double ms)
        {
            _entries[(int)pass]._now += ms;
            _entries[(int)pass]._ran = true;
        }
    }
}
