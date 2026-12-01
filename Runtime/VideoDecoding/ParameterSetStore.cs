using System;
using System.Collections.Generic;
using System.IO;

namespace Media.Avc
{
    /// <summary>Decode-order SPS/PPS state. Invalid replacements never fall back to an older definition.</summary>
    public sealed class ParameterSetStore
    {
        private readonly Dictionary<uint, SequenceParameterSet> sequenceSets = new Dictionary<uint, SequenceParameterSet>();
        private readonly Dictionary<uint, byte[]> pictureSets = new Dictionary<uint, byte[]>();

        public SyntaxParseResult ParseNal(Stream stream, NalUnit unit)
        {
            if (unit == null) throw new ArgumentNullException(nameof(unit));
            try
            {
                bool header = unit.NalUnitType == 1 || unit.NalUnitType == 5 || unit.NalUnitType == 7 || unit.NalUnitType == 8;
                return ParseNal(header ? NalUnitReader.ReadPayload(stream, unit, 4 * 1024 * 1024) : unit.Preview);
            }
            catch (NotSupportedException ex) { return new SyntaxParseResult { NalUnitType = unit.NalUnitType, Status = "Unsupported", Note = ex.Message }; }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is OverflowException)
            {
                return new SyntaxParseResult { NalUnitType = unit.NalUnitType, Status = "Invalid / unresolved", Note = ex.Message };
            }
        }

        public SyntaxParseResult ParseNal(byte[] nal)
        {
            byte type = nal == null || nal.Length == 0 ? (byte)0 : (byte)(nal[0] & 31);
            var result = new SyntaxParseResult { NalUnitType = type };
            try
            {
                if (nal == null || nal.Length == 0 || (nal[0] & 128) != 0)
                {
                    if (type == 7) sequenceSets.Clear();
                    if (type == 8) pictureSets.Clear();
                    throw new InvalidDataException("Invalid NAL header.");
                }
                if (type == 7)
                {
                    uint id;
                    try
                    {
                        var prefix = Prefix(nal); prefix.ReadBits(24); id = prefix.ReadUnsignedExpGolomb();
                        if (id > 31) throw new InvalidDataException("SPS id is out of range.");
                    }
                    catch { sequenceSets.Clear(); throw; }
                    sequenceSets[id] = null;
                    var sps = SequenceParameterSetParser.Parse(nal); sequenceSets[id] = sps; result.Syntax = sps;
                }
                else if (type == 8)
                {
                    uint id;
                    try
                    {
                        id = Prefix(nal).ReadUnsignedExpGolomb();
                        if (id > 255) throw new InvalidDataException("PPS id is out of range.");
                    }
                    catch { pictureSets.Clear(); throw; }
                    // Keep the replacement even if invalid or its SPS is not available yet.
                    pictureSets[id] = (byte[])nal.Clone(); result.Syntax = ParsePictureSet(nal);
                }
                else if (type == 1 || type == 5)
                {
                    var bits = Prefix(nal); bits.ReadUnsignedExpGolomb(); bits.ReadUnsignedExpGolomb();
                    uint id = bits.ReadUnsignedExpGolomb();
                    byte[] ppsNal;
                    if (!pictureSets.TryGetValue(id, out ppsNal)) throw new InvalidDataException("Missing PPS " + id + " for slice.");
                    var pps = ParsePictureSet(ppsNal);
                    result.Syntax = SliceHeaderParser.Parse(nal, pps, GetSequence(pps.SequenceParameterSetId));
                }
                else if (type == 2 || type == 3 || type == 4 || type == 13 || type == 14 || type == 15 || type == 19 || type == 20 || type == 21)
                    throw new NotSupportedException("Partitioned, auxiliary, SPS-extension, SVC/MVC and depth syntax are outside this milestone.");
                else
                {
                    result.Status = "Not inspected"; result.Note = "This NAL does not carry an SPS, PPS, or supported slice header."; return result;
                }
                result.Status = "Parsed";
            }
            catch (NotSupportedException exception) { result.Status = "Unsupported"; result.Note = exception.Message; }
            catch (Exception exception) when (exception is InvalidDataException || exception is EndOfStreamException || exception is OverflowException)
            {
                result.Status = "Invalid / unresolved"; result.Note = exception.Message;
            }
            return result;
        }

        private PictureParameterSet ParsePictureSet(byte[] nal)
        {
            var bits = Prefix(nal); bits.ReadUnsignedExpGolomb(); uint spsId = bits.ReadUnsignedExpGolomb();
            return PictureParameterSetParser.Parse(nal, GetSequence(spsId));
        }
        public PictureParameterSet GetPictureParameterSet(uint id)
        {
            byte[] nal;
            if (!pictureSets.TryGetValue(id, out nal)) throw new InvalidDataException("Missing PPS " + id + ".");
            return ParsePictureSet(nal);
        }
        public SequenceParameterSet GetSequenceParameterSet(uint id) { return GetSequence(id); }
        private SequenceParameterSet GetSequence(uint id)
        {
            SequenceParameterSet sps;
            if (!sequenceSets.TryGetValue(id, out sps) || sps == null) throw new InvalidDataException("Missing or invalid SPS " + id + ".");
            return sps;
        }
        private static RbspBitReader Prefix(byte[] nal) { return new RbspBitReader(RbspBitReader.FromNalUnit(nal)); }
    }
}
