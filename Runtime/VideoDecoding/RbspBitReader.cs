using System;
using System.IO;

namespace Media.Avc
{
    /// <summary>H.264 RBSP bit reads, Exp-Golomb codes, and emulation-prevention removal.</summary>
    public sealed class RbspBitReader
    {
        private readonly byte[] bytes;
        public int Position { get; private set; }
        public int Remaining { get { return bytes.Length * 8 - Position; } }
        public RbspBitReader(byte[] rbsp)
        {
            if (rbsp == null) throw new ArgumentNullException(nameof(rbsp));
            if (rbsp.Length > 4 * 1024 * 1024) throw new NotSupportedException("RBSP exceeds the 4 MiB header-inspection limit.");
            bytes = rbsp;
        }

        /// <summary>Input is one complete NAL including its one-byte header, without an AVC length prefix.</summary>
        public static byte[] FromNalUnit(byte[] nal)
        {
            if (nal == null || nal.Length < 2) throw new InvalidDataException("Missing NAL header or RBSP payload.");
            if ((nal[0] & 128) != 0) throw new InvalidDataException("forbidden_zero_bit is set.");
            if (nal.Length > 4 * 1024 * 1024) throw new NotSupportedException("NAL exceeds the 4 MiB syntax-inspection limit.");
            var output = new byte[nal.Length - 1]; int count = 0, zeros = 0;
            int zeroTailStart = nal.Length;
            while (zeroTailStart > 1 && nal[zeroTailStart - 1] == 0) zeroTailStart--;
            for (int i = 1; i < nal.Length; i++)
            {
                byte value = nal[i];
                if (zeros == 2)
                {
                    if (value == 3)
                    {
                        if (i + 1 == nal.Length || nal[i + 1] > 3) throw new InvalidDataException("Invalid emulation_prevention_three_byte.");
                        zeros = 0; continue;
                    }
                    if (value < 3)
                    {
                        bool slice = (nal[0] & 31) == 1 || (nal[0] & 31) == 5;
                        bool zeroTail = slice && value == 0 && i >= zeroTailStart;
                        if (!zeroTail) throw new InvalidDataException("Unescaped start-code sequence in NAL payload.");
                    }
                }
                output[count++] = value;
                zeros = value == 0 ? Math.Min(zeros + 1, 2) : 0;
            }
            Array.Resize(ref output, count); return output;
        }

        public uint ReadBits(int count)
        {
            if (count < 0 || count > 32) throw new ArgumentOutOfRangeException(nameof(count));
            if (count > Remaining) throw new InvalidDataException("Truncated RBSP at bit " + Position + ".");
            uint result = 0;
            for (int i = 0; i < count; i++, Position++) result = (result << 1) | (uint)((bytes[Position >> 3] >> (7 - (Position & 7))) & 1);
            return result;
        }
        public bool ReadFlag() { return ReadBits(1) != 0; }
        public void SkipBits(int count)
        {
            if (count < 0 || count > Remaining) throw new InvalidDataException("Bit skip exceeds the RBSP boundary.");
            Position += count;
        }
        public uint ReadUnsignedExpGolomb()
        {
            int zeros = 0;
            while (!ReadFlag()) if (++zeros > 31) throw new InvalidDataException("Exp-Golomb value exceeds the supported uint range.");
            return ((1u << zeros) - 1) + ReadBits(zeros);
        }
        public int ReadSignedExpGolomb()
        {
            uint value = ReadUnsignedExpGolomb();
            long signed = (value & 1) == 0 ? -(long)(value / 2) : ((long)value + 1) / 2;
            if (signed < int.MinValue || signed > int.MaxValue) throw new InvalidDataException("Signed Exp-Golomb value overflows int.");
            return (int)signed;
        }
        public bool MoreRbspData()
        {
            if (Remaining == 0) throw new InvalidDataException("Missing rbsp_trailing_bits.");
            if (Remaining > 8) return true;
            int saved = Position;
            bool trailing = ReadFlag();
            while (Remaining > 0) if (ReadFlag()) trailing = false;
            Position = saved; return !trailing;
        }
        public void ReadTrailingBits()
        {
            if (!ReadFlag()) throw new InvalidDataException("Missing rbsp_stop_one_bit.");
            while ((Position & 7) != 0) if (ReadFlag()) throw new InvalidDataException("Invalid RBSP alignment bit.");
            if (Remaining != 0) throw new InvalidDataException("Unexpected data after RBSP trailing bits.");
        }
    }
}
