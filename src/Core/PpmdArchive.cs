using System;
using System.Buffers.Binary;
using System.IO;
using SharpCompress.Compressors.LZMA;
using SharpCompress.Compressors.PPMd;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    internal static class PpmdArchive
    {
        private const int SignatureHeader = 32;
        private const int MaxSize = 1 << 30;
        private static readonly byte[] PpmdCoder = { 0x23, 0x03, 0x04, 0x01 };

        public static ReadOnlySpan<byte> Unpack(byte[] archive, ref byte[]? buffer)
        {
            try
            {
                return UnpackContents(archive, ref buffer);
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException or EndOfStreamException)
            {
                throw new InvalidDataException("The price archive couldn't be read.", ex);
            }
        }

        private static ReadOnlySpan<byte> UnpackContents(byte[] archive, ref byte[]? buffer)
        {
            var header = Header(archive);
            int at = 0;
            if (header[at++] != 0x01 || header[at++] != 0x04 || header[at++] != 0x06)
                throw Unreadable();
            long start = Number(header, ref at);
            if (Number(header, ref at) != 1 || header[at++] != 0x09)
                throw Unreadable();
            long packedSize = Number(header, ref at);

            int coder = header.AsSpan(at, 32).IndexOf(PpmdCoder);
            if (coder < 0)
                throw Unreadable();
            at += coder + PpmdCoder.Length;
            int length = header[at++];
            byte[] settings = header.AsSpan(at, 5).ToArray();
            at += length;
            if (header[at++] != 0x0C)
                throw Unreadable();
            long size = Number(header, ref at);
            if (size is <= 0 or > MaxSize)
                throw Unreadable();

            if (buffer == null || buffer.Length < size)
                buffer = new byte[size + size / 4];
            var contents = buffer.AsSpan(0, (int)size);
            using var source = new MemoryStream(archive, checked((int)(SignatureHeader + start)), checked((int)packedSize));
            using var ppmd = new PpmdStream(new PpmdProperties(settings), source, false);
            ppmd.ReadExactly(contents);
            return contents;
        }

        private static byte[] Header(byte[] archive)
        {
            int offset = checked((int)(SignatureHeader + BinaryPrimitives.ReadInt64LittleEndian(archive.AsSpan(12))));
            byte[] header = archive.AsSpan(offset, checked((int)BinaryPrimitives.ReadInt64LittleEndian(archive.AsSpan(20)))).ToArray();
            if (header[0] != 0x17)
                return header;

            int at = 1;
            if (header[at++] != 0x06)
                throw Unreadable();
            long start = Number(header, ref at);
            if (Number(header, ref at) != 1 || header[at++] != 0x09)
                throw Unreadable();
            long packedSize = Number(header, ref at);

            while (header[at] != 0x07)
                at++;
            at += 5;
            int idSize = header[at] & 0x0F;
            byte[] id = header.AsSpan(at + 1, idSize).ToArray();
            at += 1 + idSize;
            if (id is not ([0x21] or [0x03, 0x01, 0x01]))
                throw Unreadable();
            int length = header[at++];
            byte[] settings = header.AsSpan(at, length).ToArray();
            at += length;
            if (header[at++] != 0x0C)
                throw Unreadable();
            long size = Number(header, ref at);
            if (size is <= 0 or > MaxSize)
                throw Unreadable();

            var unpacked = new byte[size];
            using var source = new MemoryStream(archive, checked((int)(SignatureHeader + start)), checked((int)packedSize));
            using var lzma = new LzmaStream(settings, source, packedSize, size);
            lzma.ReadExactly(unpacked);
            return unpacked;
        }

        private static InvalidDataException Unreadable() => new("The price archive is in a format this version can't read.");

        private static long Number(ReadOnlySpan<byte> data, ref int at)
        {
            byte first = data[at++];
            long value = 0;
            int mask = 0x80;
            for (int i = 0; i < 8; i++)
            {
                if ((first & mask) == 0)
                    return value | ((long)(first & (mask - 1)) << (8 * i));
                value |= (long)data[at++] << (8 * i);
                mask >>= 1;
            }
            return value;
        }
    }
}
