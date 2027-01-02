// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>What <see cref="FrameTimesPanel"/> is drawn with.</summary>
    internal interface IPanelCanvas
    {
        int LineHeight { get; }
        int Measure(string text);
        void Box(int x, int y, int width, int height, Color colour, float alpha);
        void Text(string text, int x, int y, ushort hue, float alpha);
    }

    /// <summary>
    /// The look and the words of the window of -fps: the last frames as a moving graph, and a table of what they were made of
    /// (<see cref="PassTimes"/>). The words are made anew a few times a second only, to be readable and cheap.
    /// </summary>
    internal sealed class FrameTimesPanel
    {
        private const int PAD = 8, GRAPH = PassTimes.HISTORY, GRAPH_HEIGHT = 90, REFRESH_MS = 250;
        private const ushort PLAIN = 0, YELLOW = 0x35, RED = 0x21;

        // So long a frame takes at 60 and at 30 a second.
        private const float FRAME_60 = 1000f / 60f, FRAME_30 = 1000f / 30f;

        private static readonly Color Back = new Color(15, 15, 15), Title = new Color(41, 74, 122), Head = new Color(48, 48, 51),
            Well = new Color(29, 47, 73), Whole = new Color(230, 179, 0), Work = new Color(66, 150, 250), Line = new Color(110, 110, 128);

        private readonly List<(string Text, int X, int Y, ushort Hue, float Alpha)> _texts = new();
        private readonly List<int> _rows = new();
        private readonly float[] _sorted = new float[PassTimes.HISTORY];
        private long _madeAt;
        private bool _madeSmall;
        private int _tableTop, _graphTop;
        private float _scale = FRAME_60;

        public int Width => GRAPH + PAD * 2;
        public int Height { get; private set; } = 100;

        /// <summary>Only the graph, without the table.</summary>
        public bool Small { get; set; }

        /// <summary>A line for the foot: the card, the size of the window.</summary>
        public Func<string> Foot { get; set; }

        public void Draw(IPanelCanvas canvas, int x, int y)
        {
            if (_madeAt == 0 || _madeSmall != Small || Stopwatch.GetElapsedTime(_madeAt).TotalMilliseconds >= REFRESH_MS)
            {
                Make(canvas);
                _madeAt = Stopwatch.GetTimestamp();
                _madeSmall = Small;
            }

            int line = canvas.LineHeight;
            canvas.Box(x, y, Width, Height, Back, 0.88f);
            canvas.Box(x, y, Width, line + 4, Title, 1f);

            if (_rows.Count > 0)
            {
                canvas.Box(x, y + _tableTop, Width, line + 2, Head, 1f);
                canvas.Box(x, y + Height - PAD - line * 2 - 1, Width, line + 2, Head, 1f);
            }

            DrawGraph(canvas, x + PAD, y + _graphTop);

            foreach ((string text, int tx, int ty, ushort hue, float alpha) in _texts)
            {
                canvas.Text(text, x + tx, y + ty, hue, alpha);
            }
        }

        private void DrawGraph(IPanelCanvas canvas, int x, int y)
        {
            canvas.Box(x, y, GRAPH, GRAPH_HEIGHT, Well, 0.6f);
            Bars(canvas, PassTimes.Intervals, x, y, Whole, 0.85f);
            Bars(canvas, PassTimes.Works, x, y, Work, 1f);

            foreach (float ms in stackalloc float[] { FRAME_60, FRAME_30 })
            {
                if (ms < _scale * 0.97f)
                {
                    canvas.Box(x, y + GRAPH_HEIGHT - (int)(ms / _scale * GRAPH_HEIGHT), GRAPH, 1, Line, 0.9f);
                }
            }
        }

        private void Bars(IPanelCanvas canvas, ReadOnlySpan<float> ring, int x, int y, Color colour, float alpha)
        {
            for (int i = 0; i < GRAPH; i++)
            {
                // The newest at the right.
                float ms = ring[(PassTimes.Newest + 1 + i) % PassTimes.HISTORY];

                if (ms > 0f)
                {
                    int height = Math.Clamp((int)MathF.Round(ms / _scale * GRAPH_HEIGHT), 1, GRAPH_HEIGHT);
                    canvas.Box(x + i, y + GRAPH_HEIGHT - height, 1, height, colour, alpha);
                }
            }
        }

        private static string Ms(double ms) => ms.ToString(ms < 99.95 ? "0.00" : "0", CultureInfo.InvariantCulture);

        private static ushort Warn(double ms) => ms >= 5 ? RED : ms >= 2 ? YELLOW : PLAIN;

        private void Make(IPanelCanvas canvas)
        {
            _texts.Clear();
            _rows.Clear();
            int line = canvas.LineHeight, right = PAD + GRAPH;

            void Left(string text, int x, int y, ushort hue = PLAIN, float alpha = 1f) => _texts.Add((text, x, y, hue, alpha));
            void Right(string text, int x, int y, ushort hue = PLAIN, float alpha = 1f) => _texts.Add((text, x - canvas.Measure(text), y, hue, alpha));

            PassTimes.Intervals.CopyTo(_sorted);
            Array.Sort(_sorted);
            int known = Array.FindIndex(_sorted, ms => ms > 0f);
            known = known < 0 ? 0 : _sorted.Length - known;
            float worst = _sorted[^1], slow = known == 0 ? 0 : _sorted[^Math.Max(1, known / 100)];
            double usual = PassTimes.Average(Math.Clamp(known, 1, 60));

            Left("Frame times", PAD, 2);
            Right(Small ? "double-click: more" : "double-click: less", right, 2, PLAIN, 0.6f);

            int y = line + 8;
            Left(usual > 0 ? $"{1000 / usual:0} FPS,  {Ms(usual)} ms a frame" : "measuring", PAD, y);
            Right($"slowest 1%: {Ms(slow)} ms,  worst: {Ms(worst)} ms", right, y, worst > usual * 2 && worst > FRAME_60 ? YELLOW : PLAIN);
            y += line + 2;

            // Steps that stay put, or the graph would jump with every frame.
            _scale = worst <= 7.5f ? 8.5f : worst <= FRAME_60 * 1.1f ? 20f : worst <= FRAME_30 * 1.1f ? 40f : worst <= 90f ? 100f : 250f;
            _graphTop = y;
            Left($"{_scale:0.#} ms", PAD + 3, y + 1, PLAIN, 0.7f);

            if (_scale > FRAME_30)
            {
                Left("30 FPS", PAD + 3, y + GRAPH_HEIGHT - (int)(FRAME_30 / _scale * GRAPH_HEIGHT), PLAIN, _scale > 100f ? 0f : 0.7f);
            }
            else if (_scale > FRAME_60)
            {
                Left("60 FPS", PAD + 3, y + GRAPH_HEIGHT - (int)(FRAME_60 / _scale * GRAPH_HEIGHT), PLAIN, 0.7f);
            }

            y += GRAPH_HEIGHT + 3;
            Left("yellow: whole frame    blue: the processor's work in it", PAD, y, PLAIN, 0.7f);
            y += line;
            (double hitch, string by, double byMs, long at) = PassTimes.LastHitch;
            Left(by == null ? "No hitch yet" : $"Last hitch: {Ms(hitch)} ms, {Stopwatch.GetElapsedTime(at).TotalSeconds:0} s ago: {by} {Ms(byMs)} ms", PAD, y, by != null && Stopwatch.GetElapsedTime(at).TotalSeconds < 5 ? YELLOW : PLAIN);
            y += line + 4;

            if (!Small)
            {
                y = MakeTable(y, line, right, Left, Right);
            }

            Height = y + PAD - 2;
        }

        private delegate void Put(string text, int x, int y, ushort hue = PLAIN, float alpha = 1f);

        private int MakeTable(int y, int line, int right, Put left, Put aligned)
        {
            const int COLUMN = 54;
            int gpu = right, most = right - COLUMN, cpu = most - COLUMN, shader = PAD + 172;
            double cpuSum = 0, gpuSum = 0;

            _tableTop = y - 1;
            left("Pass", PAD, y);
            left("Shader", shader, y);
            aligned("CPU ms", cpu, y);
            aligned("worst", most, y);
            aligned("GPU ms", gpu, y);
            y += line + 2;

            ReadOnlySpan<PassTimes.Entry> entries = PassTimes.Entries;

            for (int i = 0; i < entries.Length; i++)
            {
                ref readonly PassTimes.Entry e = ref entries[i];

                if (!e.Runs)
                {
                    continue;
                }

                // Waiting is not work.
                bool waits = i == (int)FramePass.Present;
                (string name, string by) = PassTimes.Passes[i];
                _rows.Add(i);
                left(name, PAD, y, PLAIN, waits ? 0.6f : 1f);
                aligned(Ms(e.Cpu), cpu, y, waits ? PLAIN : Warn(e.Cpu), waits ? 0.6f : 1f);
                aligned(Ms(e.CpuPeak), most, y, waits ? PLAIN : Warn(e.CpuPeak), waits ? 0.6f : 1f);

                if (by != null)
                {
                    left(by, shader, y, PLAIN, 0.6f);
                    aligned(e.HasGpu ? Ms(e.Gpu) : "-", gpu, y, Warn(e.Gpu));
                }

                cpuSum += waits ? 0 : e.Cpu;
                gpuSum += e.Gpu;
                y += line;
            }

            y += 3;
            left("Together", PAD, y);
            aligned(Ms(cpuSum), cpu, y);
            aligned(PassTimes.MeasuresGpu ? Ms(gpuSum) : "-", gpu, y);
            y += line + 2;
            left(PassTimes.MeasuresGpu ? Foot?.Invoke() ?? string.Empty : "GPU times cannot be measured with OpenGL", PAD, y, PLAIN, 0.7f);

            return y + line;
        }
    }
}
