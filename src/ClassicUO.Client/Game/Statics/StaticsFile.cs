// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using ClassicUO.Game.Data;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Statics
{
    /// <summary>Keeps what is remembered of a facet on disk.</summary>
    internal static class StaticsFile
    {
        private const uint MAGIC = 0x31435352; // RSC1

        /// <summary>What the file has; nothing when there is none or it can't be read.</summary>
        public static List<RememberedStatic> Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    // Another client may be about to replace it.
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

                    return Read(file);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"statics cache: can't read {path}: {ex.Message}");
            }

            return new List<RememberedStatic>();
        }

        /// <summary>
        /// Writes all of these, and what else the file has by now: another client on the same shard may have been elsewhere.
        /// Not what is <paramref name="gone"/>, though.
        /// </summary>
        public static void Save(string path, IReadOnlyCollection<RememberedStatic> all, HashSet<uint> gone)
        {
            string next = $"{path}.{Environment.ProcessId}.tmp";

            try
            {
                var merged = new List<RememberedStatic>(all);
                var ours = new HashSet<uint>(all.Count);

                foreach (RememberedStatic it in all)
                {
                    ours.Add(it.Serial);
                }

                foreach (RememberedStatic it in Load(path))
                {
                    if (!ours.Contains(it.Serial) && !gone.Contains(it.Serial))
                    {
                        merged.Add(it);
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path));

                using (FileStream file = File.Create(next))
                {
                    Write(file, merged);
                }

                File.Move(next, path, true);
            }
            catch (Exception ex)
            {
                Log.Warn($"statics cache: can't write {path}: {ex.Message}");
            }
        }

        public static void Write(Stream to, IReadOnlyCollection<RememberedStatic> all)
        {
            using var zip = new GZipStream(to, CompressionLevel.Fastest, true);
            using var w = new BinaryWriter(zip);
            w.Write(MAGIC);
            w.Write(all.Count);

            foreach (RememberedStatic it in all)
            {
                w.Write(it.Serial);
                w.Write(it.Graphic);
                w.Write(it.Hue);
                w.Write(it.X);
                w.Write(it.Y);
                w.Write(it.Z);
                w.Write(it.Amount);
                w.Write(it.LightId);
                w.Write((byte)it.Flags);
                w.Write(it.IsHouse);

                if (!it.IsHouse)
                {
                    continue;
                }

                w.Write(it.Revision);
                w.Write(it.Design?.Length ?? -1);

                foreach (HousePiece p in it.Design ?? Array.Empty<HousePiece>())
                {
                    w.Write(p.Graphic);
                    w.Write(p.Hue);
                    w.Write(p.X);
                    w.Write(p.Y);
                    w.Write(p.Z);
                    w.Write(p.Custom);
                }
            }
        }

        /// <summary>Throws for anything but what <see cref="Write"/> made.</summary>
        public static List<RememberedStatic> Read(Stream from)
        {
            using var zip = new GZipStream(from, CompressionMode.Decompress, true);
            using var r = new BinaryReader(zip);

            if (r.ReadUInt32() != MAGIC)
            {
                throw new InvalidDataException("not a statics cache, or of another version");
            }

            var all = new List<RememberedStatic>();

            for (int left = r.ReadInt32(); left > 0; left--)
            {
                uint serial = r.ReadUInt32();
                ushort graphic = r.ReadUInt16(), hue = r.ReadUInt16(), x = r.ReadUInt16(), y = r.ReadUInt16();
                sbyte z = r.ReadSByte();
                ushort amount = r.ReadUInt16();
                byte light = r.ReadByte();
                var flags = (Flags)r.ReadByte();
                bool house = r.ReadBoolean();
                uint revision = house ? r.ReadUInt32() : 0;

                all.Add(new RememberedStatic
                {
                    Serial = serial,
                    Graphic = graphic,
                    Hue = hue,
                    X = x,
                    Y = y,
                    Z = z,
                    Amount = amount,
                    LightId = light,
                    Flags = flags,
                    IsHouse = house,
                    Revision = revision,
                    Design = house ? ReadDesign(r) : null
                });
            }

            return all;
        }

        private static HousePiece[] ReadDesign(BinaryReader r)
        {
            int count = r.ReadInt32();

            if (count < 0)
            {
                return null;
            }

            var pieces = new List<HousePiece>();

            for (; count > 0; count--)
            {
                pieces.Add(new HousePiece(r.ReadUInt16(), r.ReadUInt16(), r.ReadInt16(), r.ReadInt16(), r.ReadSByte(), r.ReadBoolean()));
            }

            return pieces.ToArray();
        }
    }
}
