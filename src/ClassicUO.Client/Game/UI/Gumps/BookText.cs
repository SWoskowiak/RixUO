// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Unicode;
using ClassicUO.Utility;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>How the text of books is read, cleaned and fitted. Widths are in pixels; a character the font lacks has none.</summary>
    internal static class BookText
    {
        /// <summary>Drawn in place of characters the font lacks. The text itself keeps them.</summary>
        public const char MISSING = '?';

        // Words may move this close together in a row that is too wide for its page.
        private const int LEAST_SPACE = 3;

        /// <summary>
        /// Reads what a server sent, up to the first zero: UTF-8, or Windows-1252 where it is not valid UTF-8, as older
        /// servers and books have it.
        /// </summary>
        /// <param name="field">The bytes are a field of a fixed size, whose end may cut through a character.</param>
        public static string Decode(ReadOnlySpan<byte> bytes, bool field = false)
        {
            int end = bytes.IndexOf((byte)0);

            if (end >= 0)
            {
                bytes = bytes[..end];
                field = false;
            }

            if (field && !Utf8.IsValid(bytes))
            {
                for (int cut = 1; cut <= Math.Min(3, bytes.Length); cut++)
                {
                    if (Rune.DecodeFromUtf8(bytes[^cut..], out _, out _) == OperationStatus.NeedMoreData && Utf8.IsValid(bytes[..^cut]))
                    {
                        bytes = bytes[..^cut];

                        break;
                    }
                }
            }

            return Plain(Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : StringHelper.Cp1252ToString(bytes), false);
        }

        /// <summary>What of a text a book can take: line breaks and tabs stay, odd spaces become plain ones.</summary>
        /// <param name="left">How many characters were left out because the font has none for them.</param>
        public static string Clean(string text, Func<char, int> width, out int left)
        {
            left = 0;
            text = Plain(text.ReplaceLineEndings("\n"), true);
            var kept = new StringBuilder(text.Length);

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (c is '\n' or '\t' || !char.IsSurrogate(c) && width(c) > 0)
                {
                    kept.Append(c);

                    continue;
                }

                left++;

                if (char.IsSurrogatePair(text, i))
                {
                    i++;
                }
            }

            return kept.ToString();
        }

        // Without control characters and invisible marks, and with plain spaces only.
        private static string Plain(string text, bool breaks)
        {
            StringBuilder plain = null;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                UnicodeCategory kind = char.GetUnicodeCategory(c);
                bool odd = kind == UnicodeCategory.SpaceSeparator && c != ' ';
                bool drop = kind == UnicodeCategory.Format || c >= 0xFFFE || kind == UnicodeCategory.Control && !(breaks && c is '\n' or '\t');

                if (odd || drop)
                {
                    plain ??= new StringBuilder(text, 0, i, text.Length);
                }

                if (!drop)
                {
                    plain?.Append(odd ? ' ' : c);
                }
            }

            return plain?.ToString() ?? text;
        }

        /// <summary>A row as it is drawn: with <see cref="MISSING"/> for what the font lacks.</summary>
        public static string Shown(string row, Func<char, int> width)
        {
            StringBuilder shown = null;

            for (int i = 0; i < row.Length; i++)
            {
                if (width(row[i]) > 0 && !char.IsSurrogate(row[i]))
                {
                    shown?.Append(row[i]);

                    continue;
                }

                shown ??= new StringBuilder(row, 0, i, row.Length);
                shown.Append(MISSING);

                if (char.IsSurrogatePair(row, i))
                {
                    i++;
                }
            }

            return shown?.ToString() ?? row;
        }

        /// <summary>How wide a row is without the spaces at its end.</summary>
        public static int Width(ReadOnlySpan<char> row, Func<char, int> width)
        {
            int sum = 0;

            foreach (char c in row.TrimEnd(' '))
            {
                sum += width(c);
            }

            return sum;
        }

        /// <summary>How wide a space of a row is to be so that it fits into so much room, or 0 when that is not enough.</summary>
        public static int Space(ReadOnlySpan<char> row, Func<char, int> width, int room)
        {
            int normal = width(' '), over = Width(row, width) - room;

            if (over <= 0)
            {
                return normal;
            }

            int spaces = row.TrimEnd(' ').Count(' ');

            if (spaces == 0)
            {
                return 0;
            }

            int space = normal - (over + spaces - 1) / spaces;

            return space >= LEAST_SPACE ? space : 0;
        }
    }

    /// <summary>What was sent to the server of a page or a cover. Some servers send it back, late or without the spaces at its ends.</summary>
    internal sealed class SentCopies
    {
        /// <summary>Milliseconds after which nothing older than the last copy is still on its way back.</summary>
        public const uint LATE = 10000;

        private readonly List<(string[] Rows, uint At)> _copies = new();

        public string[] Last => _copies.Count == 0 ? null : _copies[^1].Rows;

        public void Add(string[] rows, uint now)
        {
            _copies.RemoveAll(c => now - c.At > LATE);
            _copies.Add((rows, now));
        }

        public bool Has(string[] rows, uint now)
        {
            for (int i = 0; i < _copies.Count; i++)
            {
                if ((i == _copies.Count - 1 || now - _copies[i].At <= LATE) && Same(_copies[i].Rows, rows))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Same(string[] a, string[] b)
        {
            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                if (!(i < a.Length ? a[i] : "").AsSpan().TrimEnd(' ').SequenceEqual((i < b.Length ? b[i] : "").AsSpan().TrimEnd(' ')))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
