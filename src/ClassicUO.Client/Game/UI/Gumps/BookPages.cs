// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Text;

namespace ClassicUO.Game.UI.Gumps
{
    internal sealed class BookPages
    {
        internal const int MaxRows = 19;
        private readonly Func<char, int> _width;
        private readonly string[][] _received;
        private readonly SentCopies[] _sent;
        private readonly Func<uint> _now;
        private bool _keepRows;
        private bool _changed;
        private bool _edited;
        private bool _refreshing;

        /// <param name="now">The time in milliseconds.</param>
        public BookPages(int count, Func<char, int> width, Func<uint> now = null)
        {
            _width = width;
            _now = now ?? (() => 0);
            _received = new string[count][];
            _sent = new SentCopies[count];
            // A writable book can arrive as just a header, with no page packets at all.
            Document = new BookDocument(count * Lines, width);
        }

        public int Count => _received.Length;
        public int Lines { get; private set; } = 8;
        public BookDocument Document { get; private set; }
        public bool Conflict { get; private set; }
        public bool Dirty { get; private set; }
        public bool Known(int page) => _received[page] != null;
        // UOX3 treats 0x66 requests for writable books as page writes.
        public bool NeedsRequest(int page, bool editable) =>
            !editable && (uint)page < Count && !Known(page);

        public string[] Original(int page) => _received[page] ?? Array.Empty<string>();

        public void BeginRefresh() => _refreshing = true;

        public void Receive(int page, string[] rows)
        {
            if (Equal(_received[page], rows) && (!_refreshing || _sent[page] == null))
            {
                return;
            }
            if (_edited)
            {
                // A late blank response confirms the implicit blank baseline.
                if (!Known(page) && (!_refreshing || _sent[page] == null) && Equal(Original(page), rows))
                {
                    _received[page] = rows;
                    return;
                }
                if (_sent[page]?.Has(rows, _now()) != true)
                {
                    Conflict = true;
                }
                return;
            }
            _received[page] = rows;
            _changed = true;
        }

        private static bool Equal(string[] a, string[] b)
        {
            if (a == null || b == null)
            {
                return false;
            }
            for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            {
                if ((i < a.Length ? a[i] : "") != (i < b.Length ? b[i] : ""))
                {
                    return false;
                }
            }
            return true;
        }

        /// <param name="keepRows">
        /// For books that cannot be written in: rows that are too wide stay as the server has them where their words can
        /// move closer together. Otherwise they are wrapped.
        /// </param>
        public void Refresh(bool keepRows = false)
        {
            if (!_changed && (_edited || keepRows == _keepRows))
            {
                return;
            }
            _changed = false;
            _keepRows = keepRows;
            Lines = 8;
            foreach (var page in _received)
            {
                if (page == null)
                {
                    continue;
                }
                if (page.Length > 10)
                {
                    Document = null;
                    return;
                }
                if (page.Length > 8)
                {
                    Lines = 10;
                }
            }

            bool wrapped = false, squeezable = true;
            foreach (var page in _received)
            {
                foreach (string row in page ?? Array.Empty<string>())
                {
                    if (IsWide(row))
                    {
                        wrapped = true;
                        squeezable &= BookText.Space(row, _width, BookDocument.Room) > 0;
                    }
                }
            }
            if (wrapped && keepRows && squeezable)
            {
                Document = null;
                return;
            }

            var text = new StringBuilder();
            int previous = 0, free = 0;
            for (int p = 0; p < Count; p++)
            {
                string[] rows = Original(p);
                // What wrapped rows add uses up the empty rows below them first, then pushes the next page down.
                int down = Math.Max(0, free - p * Lines);
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Length == 0)
                    {
                        continue;
                    }
                    int index = p * Lines + i + down;
                    text.Append('\n', index - previous);
                    text.Append(rows[i]);
                    previous = index;
                    if (IsWide(rows[i]))
                    {
                        var row = new BookDocument(Count * Lines, _width);
                        if (!row.Load(rows[i]))
                        {
                            Document = null;
                            return;
                        }
                        previous += row.Rows.Count - 1;
                        down += row.Rows.Count - 1;
                    }
                    free = previous + 1;
                }
            }

            var doc = new BookDocument(Count * Lines, _width);
            if (!doc.Load(text.ToString()))
            {
                Document = null;
                return;
            }
            // An embedded break must never silently repaginate a book.
            for (int p = 0; p < Count && !wrapped; p++)
            {
                if (Known(p) && !Equal(_received[p], Page(doc, p)))
                {
                    Document = null;
                    return;
                }
            }
            if (Document != null)
            {
                doc.Move(Document.Anchor, false);
                doc.Move(Document.Cursor, true);
            }
            Document = doc;
        }

        private bool IsWide(string row) => row.Length > BookDocument.MaxLineLength || BookText.Width(row, _width) > BookDocument.Width;

        private string[] Page(BookDocument doc, int page)
        {
            var rows = new string[Lines];
            for (int i = 0; i < Lines; i++)
            {
                int index = page * Lines + i;
                if (index < doc.Rows.Count)
                {
                    var row = doc.Rows[index];
                    rows[i] = doc.Text.Substring(row.Start, row.Length);
                }
                else
                {
                    rows[i] = "";
                }
            }
            if (Lines == 10 && rows[9] == "" && rows[8] == "")
            {
                Array.Resize(ref rows, 8);
            }
            return rows;
        }

        public void MarkEdited()
        {
            _edited = Dirty = true;
        }

        public void Flush(Func<int, string[], bool> send)
        {
            if (!Dirty || Conflict || Document == null)
            {
                return;
            }
            for (int p = 0; p < Count; p++)
            {
                // An omitted page starts blank. Once sent, compare against the last
                // successful write so that clearing it is also a real change.
                if (!Known(p) && _sent[p] == null && p * Lines >= Document.Rows.Count)
                {
                    continue;
                }
                var rows = Page(Document, p);
                if (!Equal(rows, _sent[p]?.Last ?? Original(p)))
                {
                    if (!send(p + 1, rows))
                    {
                        return;
                    }
                    (_sent[p] ??= new SentCopies()).Add(rows, _now());
                }
            }
            Dirty = false;
        }
    }
}
