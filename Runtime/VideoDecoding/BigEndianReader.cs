using System;
using System.IO;

namespace Media.IO
{
    /// <summary>Bounded big-endian reads without taking ownership of the source stream.</summary>
    internal sealed class BigEndianReader
    {
        internal readonly Stream Stream;
        internal long End;
        internal BigEndianReader(Stream stream)
        {
            if (stream == null || !stream.CanRead || !stream.CanSeek)
                throw new ArgumentException("A readable, seekable stream is required.");
            Stream = stream; End = stream.Length;
        }
        internal void Range(long start, long end)
        {
            if (start < 0 || end < start || end > Stream.Length) throw new InvalidDataException("Invalid read range.");
            End = end; Stream.Position = start;
        }
        internal void Need(long count)
        {
            if (count < 0 || Stream.Position > End || count > End - Stream.Position)
                throw new InvalidDataException("Truncated data at byte " + Stream.Position + ".");
        }
        internal void Skip(long count) { Need(count); Stream.Position += count; }
        internal byte U8()
        {
            Need(1); int value = Stream.ReadByte();
            if (value < 0) throw new EndOfStreamException();
            return (byte)value;
        }
        internal ushort U16() { return (ushort)((U8() << 8) | U8()); }
        internal uint U32() { return ((uint)U16() << 16) | U16(); }
        internal ulong U64() { return ((ulong)U32() << 32) | U32(); }
        internal byte[] Bytes(int count)
        {
            Need(count); var result = new byte[count]; int position = 0;
            while (position < count)
            {
                int read = Stream.Read(result, position, count - position);
                if (read == 0) throw new EndOfStreamException();
                position += read;
            }
            return result;
        }
    }
}
