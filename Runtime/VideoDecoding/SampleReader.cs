using System;
using System.IO;
using Media.IO;

namespace Media.IsoBmff
{
    public static class SampleReader
    {
        /// <summary>Returns exact compressed bytes, including AVC length prefixes. Leaves stream open.</summary>
        public static byte[] Read(Stream stream, Sample sample, int maximumBytes = 64 * 1024 * 1024)
        {
            if (maximumBytes < 0 || sample.Size > maximumBytes)
                throw new NotSupportedException("Sample exceeds the configured payload allocation limit.");
            var reader = new BigEndianReader(stream);
            reader.Range(sample.Offset, checked(sample.Offset + sample.Size));
            return reader.Bytes((int)sample.Size);
        }
    }
}
