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
    }
}
