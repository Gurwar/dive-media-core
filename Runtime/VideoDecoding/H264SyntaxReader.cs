using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Media.Avc
{
    internal sealed class H264SyntaxReader
    {
        internal readonly RbspBitReader Bits;
        private readonly List<SyntaxElement> elements = new List<SyntaxElement>();
        internal H264SyntaxReader(byte[] nal, int type)
        {
            if (nal == null || nal.Length == 0 || (nal[0] & 31) != type) throw new InvalidDataException("Unexpected NAL unit type.");
            if ((type == 7 || type == 8 || type == 5) && (nal[0] & 96) == 0) throw new InvalidDataException("Reference NAL must have nonzero nal_ref_idc.");
            Bits = new RbspBitReader(RbspBitReader.FromNalUnit(nal));
        }
        internal uint U(string name, int count, uint maximum = uint.MaxValue)
        {
            int start = Bits.Position; uint value = Bits.ReadBits(count); Add(name, value.ToString(CultureInfo.InvariantCulture), start);
            if (value > maximum) throw new InvalidDataException(name + " is out of range."); return value;
        }
        internal bool Flag(string name) { return U(name, 1) != 0; }
        internal uint UE(string name, uint maximum = uint.MaxValue)
        {
            int start = Bits.Position; uint value = Bits.ReadUnsignedExpGolomb(); Add(name, value.ToString(CultureInfo.InvariantCulture), start);
            if (value > maximum) throw new InvalidDataException(name + " is out of range."); return value;
        }
        internal int SE(string name, int minimum = int.MinValue, int maximum = int.MaxValue)
        {
            int start = Bits.Position; int value = Bits.ReadSignedExpGolomb(); Add(name, value.ToString(CultureInfo.InvariantCulture), start);
            if (value < minimum || value > maximum) throw new InvalidDataException(name + " is out of range."); return value;
        }
        private void Add(string name, string value, int start)
        {
            if (elements.Count >= 8192) throw new NotSupportedException("Syntax element count exceeds the inspection limit.");
            elements.Add(new SyntaxElement { Name = name, Value = value, BitOffset = start, BitLength = Bits.Position - start });
        }
        internal void Finish(SyntaxStructure result, bool trailing)
        {
            result.HeaderBitLength = Bits.Position;
            if (trailing) Bits.ReadTrailingBits();
            result.Elements = elements.AsReadOnly();
        }
        internal void ScalingList(string name, int count)
        {
            int last = 8, next = 8;
            for (int i = 0; i < count; i++)
            {
                if (next != 0) next = (last + SE(name + ".delta_scale[" + i + "]", -128, 127) + 256) % 256;
                if (next != 0) last = next;
            }
        }
    }
}
