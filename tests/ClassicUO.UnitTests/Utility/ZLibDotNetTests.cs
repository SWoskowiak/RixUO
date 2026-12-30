using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ClassicUO.Utility;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Utility
{
    public class ZLibDotNetTests
    {
        private static readonly byte[] _data = Enumerable.Range(0, 100_000).Select(i => (byte) (i * i >> 7)).ToArray();

        private static byte[] Compress(byte[] data)
        {
            using var output = new MemoryStream();

            using (var stream = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                stream.Write(data);
            }

            return output.ToArray();
        }

        [Fact]
        public void GivesTheDataBack()
        {
            byte[] dest = new byte[_data.Length];

            ZLibDotNet.Decompress(Compress(_data), dest, out int written).Should().Be(ZLib.ZLibError.Ok);

            written.Should().Be(_data.Length);
            dest.AsSpan().SequenceEqual(_data).Should().BeTrue();
        }

        [Fact]
        public void AnswersLikeTheNativeLibrary()
        {
            byte[] good = Compress(_data);
            byte[] broken = (byte[]) good.Clone();
            broken[0] = 0x12;

            // trailing bytes, room to spare, too little room, not zlib at all
            foreach ((byte[] source, int room) in new[]
            {
                (good.Concat(new byte[20]).ToArray(), _data.Length),
                (good, _data.Length + 500),
                (good, _data.Length - 1),
                (broken, _data.Length)
            })
            {
                byte[] a = new byte[room];
                byte[] b = new byte[room];

                ZLib.ZLibError expected = ZLib.Decompress(source, a);

                ZLibDotNet.Decompress(source, b, out _).Should().Be(expected);

                if (expected == ZLib.ZLibError.Ok)
                {
                    b.AsSpan().SequenceEqual(a).Should().BeTrue();
                }
            }
        }

        [Fact]
        public void DataCutShortGivesWhatThereIs()
        {
            byte[] source = Compress(_data);
            byte[] dest = new byte[_data.Length];

            ZLibDotNet.Decompress(source.AsSpan(0, source.Length / 2), dest, out int written);

            written.Should().BeInRange(1, _data.Length - 1);
            dest.AsSpan(0, written).SequenceEqual(_data.AsSpan(0, written)).Should().BeTrue();
        }
    }
}
