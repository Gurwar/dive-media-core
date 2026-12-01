namespace Media.Avc
{
    /// <summary>Length excludes the AVC length prefix; Offset points at the NAL header byte.</summary>
    public sealed class NalUnit
    {
        public long Offset { get; internal set; }
        public uint Length { get; internal set; }
        public byte NalRefIdc { get; internal set; }
        public byte NalUnitType { get; internal set; }
        public byte[] Preview { get; internal set; }
        public string Name
        {
            get
            {
                switch (NalUnitType)
                {
                    case 1: return "Non-IDR slice";
                    case 2: return "Slice data partition A";
                    case 3: return "Slice data partition B";
                    case 4: return "Slice data partition C";
                    case 5: return "IDR slice";
                    case 6: return "SEI";
                    case 7: return "SPS";
                    case 8: return "PPS";
                    case 9: return "Access unit delimiter";
                    case 10: return "End of sequence";
                    case 11: return "End of stream";
                    case 12: return "Filler data";
                    case 13: return "SPS extension";
                    case 14: return "Prefix NAL";
                    case 15: return "Subset SPS";
                    case 19: return "Auxiliary coded picture slice";
                    case 20: return "Slice extension";
                    case 21: return "Depth slice extension";
                    default: return "Reserved / unspecified";
                }
            }
        }
    }
}
