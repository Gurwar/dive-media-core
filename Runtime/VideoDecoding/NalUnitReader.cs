using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Media.IO;
using Media.IsoBmff;

namespace Media.Avc
{
    public static class NalUnitReader
    {
        /// <summary>Scans one AVC sample, retaining NAL locations and small previews instead of entire payloads.</summary>
        public static IReadOnlyList<NalUnit> Read(Stream stream, Sample sample, int lengthSize, CancellationToken cancellation = default(CancellationToken))
        {
            if (lengthSize != 1 && lengthSize != 2 && lengthSize != 4)
                throw new ArgumentException("AVC NAL length field must be 1, 2, or 4 bytes.", nameof(lengthSize));
            var r = new BigEndianReader(stream); r.Range(sample.Offset, checked(sample.Offset + sample.Size));
            var units = new List<NalUnit>();
            while (stream.Position < r.End)
            {
                cancellation.ThrowIfCancellationRequested();
                if (units.Count >= 100000) throw new NotSupportedException("NAL count exceeds the per-sample inspection limit.");
                uint length = 0;
                for (int i = 0; i < lengthSize; i++) length = (length << 8) | r.U8();
                if (length == 0) throw new InvalidDataException("Zero-length NAL unit in sample " + sample.Number + ".");
                r.Need(length); long offset = stream.Position;
                byte[] preview = r.Bytes((int)Math.Min(length, 24u)); byte header = preview[0];
                if ((header & 128) != 0) throw new InvalidDataException("H.264 forbidden_zero_bit is set at byte " + offset + ".");
                units.Add(new NalUnit { Offset = offset, Length = length, NalRefIdc = (byte)((header >> 5) & 3),
                    NalUnitType = (byte)(header & 31), Preview = preview });
                r.Skip(length - preview.Length);
            }
            return units.AsReadOnly();
        }

        /// <summary>Returns one complete raw NAL, without a length prefix or Annex B start code.</summary>
        public static byte[] ReadPayload(Stream stream, NalUnit unit, int maximumBytes = 64 * 1024 * 1024)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            if (maximumBytes < 0 || unit.Length > maximumBytes) throw new NotSupportedException("NAL payload exceeds the allocation limit.");
            var r = new BigEndianReader(stream); r.Range(unit.Offset, checked(unit.Offset + unit.Length));
            return r.Bytes((int)unit.Length);
        }
    }
}
