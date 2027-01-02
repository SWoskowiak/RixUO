// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Text;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.IO;
using ClassicUO.Network;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class BookTextTests
    {
        // 26 letters to a row; the euro and what lies past it is not in this font.
        private static int Font(char c) => c >= '\u20AC' ? 0 : c == ' ' ? 8 : 6;

        private static int Glyph(char c) => Font(c) is var width and > 0 ? width : Font(BookText.MISSING);

        private static byte[] Bytes(string text, Encoding encoding = null) => (encoding ?? Encoding.UTF8).GetBytes(text);

        [Fact]
        public void TextOfEitherEncodingIsRead()
        {
            Assert.Equal("Café à l'été", BookText.Decode(Bytes("Café à l'été")));
            Assert.Equal("Café à l'été", BookText.Decode(Bytes("Café à l'été", Encoding.Latin1)));
            Assert.Equal("Grüße 界", BookText.Decode(Bytes("Grüße 界")));
            // Curly quotes and a dash of Windows-1252.
            Assert.Equal("\u201CAye\u201D \u2014 he", BookText.Decode([0x93, (byte)'A', (byte)'y', (byte)'e', 0x94, 0x20, 0x97, 0x20, (byte)'h', (byte)'e']));
            Assert.Equal("one", BookText.Decode(Bytes("one\0two")));
            Assert.Equal("", BookText.Decode([]));
        }

        [Fact]
        public void AFieldThatEndsInsideACharacterIsStillUtf8()
        {
            byte[] full = Bytes("Émile界");

            for (int cut = 1; cut <= 2; cut++)
            {
                Assert.Equal("Émile", BookText.Decode(full.AsSpan()[..^cut], true));
            }

            Assert.Equal("Émile", BookText.Decode(Bytes("Émile", Encoding.Latin1), true));
            Assert.Equal("Café", BookText.Decode([.. Bytes("Café", Encoding.Latin1), 0, 0], true));
        }

        [Fact]
        public void PagesAndCoversOfOldServersAreRead()
        {
            byte[] page = [0, 1, 0, 2, .. Bytes("Café", Encoding.Latin1), 0, .. Bytes("été"), 0];
            var reader = new StackDataReader(page);
            var pages = PacketHandlers.ReadBookPages(ref reader, 1, 1, true);
            Assert.Equal(new[] { "Café", "été" }, Assert.Single(pages).Rows);
            Assert.Equal(0, reader.Remaining);

            byte[] cover = new byte[90];
            Bytes("Gedanken über Vögel", Encoding.Latin1).CopyTo(cover, 0);
            Bytes("Jörg", Encoding.Latin1).CopyTo(cover, 60);
            reader = new StackDataReader(cover);
            Assert.True(PacketHandlers.ReadBookFields(ref reader, true, out string title, out string author));
            Assert.Equal(("Gedanken über Vögel", "Jörg"), (title, author));
            Assert.Equal(0, reader.Remaining);
        }

        [Fact]
        public void WideRowsOfWritableBooksAreWrappedAndNoneIsLost()
        {
            string wide = string.Join(' ', Enumerable.Repeat("word", 8));
            var book = new BookPages(3, Glyph);
            // The empty rows of the first page take what is added; the second is full and pushes one row on.
            book.Receive(0, ["a", wide, "b", "", "", "", "", ""]);
            book.Receive(1, [wide, "2", "3", "4", "5", "6", "7", "8"]);
            book.Receive(2, ["end"]);
            book.Refresh();
            Assert.NotNull(book.Document);

            string Row(int i) => book.Document.Text.Substring(book.Document.Rows[i].Start, book.Document.Rows[i].Length);

            Assert.Equal("a", Row(0));
            Assert.Equal(wide, Row(1) + Row(2));
            Assert.Equal("b", Row(3));
            Assert.Equal(wide, Row(8) + Row(9));
            Assert.Equal("8", Row(16));
            Assert.Equal("end", Row(17));
            book.Flush((_, _) => throw new Exception("Opening a book must not write to it"));
        }

        [Fact]
        public void OwnPagesThatComeBackAreNoConflict()
        {
            uint now = 1000;
            var book = new BookPages(1, Glyph, () => now);
            string[] first = null;

            void Write(string text)
            {
                Assert.True(book.Document.Replace(text));
                book.MarkEdited();
                book.Flush((_, rows) => (first ??= rows) != null);
            }

            Write("Hello ");
            now += 1500;
            Write("world");
            now += 200;
            book.Receive(0, first);
            Assert.False(book.Conflict, "an earlier save, late");
            book.Receive(0, ["Hello world"]);
            Assert.False(book.Conflict);
            Write(" ");
            book.Receive(0, ["Hello world"]);
            Assert.False(book.Conflict, "without its last space");
            Assert.Equal("Hello world ", book.Document.Text);

            // So long after, it is somebody else's doing.
            now += SentCopies.LATE + 1;
            book.Receive(0, ["Hello world"]);
            Assert.False(book.Conflict);
            book.Receive(0, ["Hello"]);
            Assert.True(book.Conflict);
        }
    }
}
