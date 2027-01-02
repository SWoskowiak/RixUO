// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer;

namespace ClassicUO.Configuration.Setup
{
    /// <summary>One line of text being typed: the text, the place in it, and how much of it is shown.</summary>
    internal sealed class TextField
    {
        private readonly int _longest;
        private int _start;

        public TextField(int longest)
        {
            _longest = longest;
        }

        public string Text { get; private set; } = string.Empty;
        public int Caret { get; private set; }

        /// <summary>All of it is marked: the next key replaces it.</summary>
        public bool Marked { get; set; }

        public void Set(string text)
        {
            Text = text;
            Caret = text.Length;
            Marked = false;
        }

        public void Write(string text)
        {
            if (Marked)
            {
                Set(string.Empty);
            }

            foreach (char c in text)
            {
                if (!char.IsControl(c) && Text.Length < _longest)
                {
                    Text = Text.Insert(Caret++, c.ToString());
                }
            }
        }

        public void Delete(bool before)
        {
            if (Marked)
            {
                Set(string.Empty);
            }
            else if (before && Caret > 0)
            {
                Text = Text.Remove(--Caret, 1);
            }
            else if (!before && Caret < Text.Length)
            {
                Text = Text.Remove(Caret, 1);
            }
        }

        public void MoveTo(int place)
        {
            Caret = Math.Clamp(place, 0, Text.Length);
            Marked = false;
        }

        /// <summary>The part that fits into the width, with the caret in it.</summary>
        public ReadOnlySpan<char> Shown(SpriteFont font, float width)
        {
            _start = Math.Min(_start, Caret); // it may have been shortened

            while (_start < Caret && font.MeasureString(Text.AsSpan(_start, Caret - _start)).X > width)
            {
                _start++;
            }

            // No room is left empty on the right while there is text hidden on the left.
            while (_start > 0 && font.MeasureString(Text.AsSpan(_start - 1)).X <= width)
            {
                _start--;
            }

            int end = Text.Length;

            while (end > _start && font.MeasureString(Text.AsSpan(_start, end - _start)).X > width)
            {
                end--;
            }

            return Text.AsSpan(_start, end - _start);
        }

        /// <summary>How far the caret is from the left of the part shown.</summary>
        public float CaretAt(SpriteFont font) => Caret > _start ? font.MeasureString(Text.AsSpan(_start, Caret - _start)).X : 0;

        /// <summary>Puts the caret where it was clicked, so far from the left of the part shown.</summary>
        public void Click(SpriteFont font, float x)
        {
            int place = _start;

            while (place < Text.Length && font.MeasureString(Text.AsSpan(_start, place + 1 - _start)).X - 3 < x)
            {
                place++;
            }

            MoveTo(place);
        }
    }
}
