// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.IO.Compression;

namespace ClassicUO.Utility
{
    /// <summary>
    /// zlib's uncompress() on top of .NET, with the same results, except that data cut short
    /// is not an error: it gives what there is, and <c>written</c> says how much.
    /// </summary>
    public static class ZLibDotNet
    {
        public static unsafe ZLib.ZLibError Decompress(ReadOnlySpan<byte> source, Span<byte> dest, out int written)
        {
            written = 0;

            if (source.IsEmpty)
            {
                return ZLib.ZLibError.BufferError;
            }

            try
            {
                fixed (byte* ptr = source)
                {
                    using var input = new UnmanagedMemoryStream(ptr, source.Length);
                    using var stream = new ZLibStream(input, CompressionMode.Decompress);

                    written = stream.ReadAtLeast(dest, dest.Length, throwOnEndOfStream: false);

                    // more data than there is room for
                    if (written == dest.Length && stream.ReadByte() >= 0)
                    {
                        return ZLib.ZLibError.BufferError;
                    }
                }

                return ZLib.ZLibError.Ok;
            }
            catch (InvalidDataException)
            {
                return ZLib.ZLibError.DataError;
            }
        }
    }
}
