namespace Media.Avc
{
    public sealed class SequenceParameterSet : SyntaxStructure
    {
        public uint Id { get; internal set; }
        public uint ProfileIdc { get; internal set; }
        public uint LevelIdc { get; internal set; }
        public uint ConstraintFlags { get; internal set; }
        public uint ChromaFormatIdc { get; internal set; } = 1;
        public bool SeparateColourPlaneFlag { get; internal set; }
        public uint BitDepthLuma { get; internal set; } = 8;
        public uint BitDepthChroma { get; internal set; } = 8;
        public int Log2MaxFrameNum { get; internal set; }
        public uint PicOrderCntType { get; internal set; }
        public int Log2MaxPicOrderCntLsb { get; internal set; }
        public bool DeltaPicOrderAlwaysZeroFlag { get; internal set; }
        public uint MaxNumRefFrames { get; internal set; }
        public uint PicWidthInMbs { get; internal set; }
        public uint PicHeightInMapUnits { get; internal set; }
        public bool FrameMbsOnlyFlag { get; internal set; }
        public bool MbAdaptiveFrameFieldFlag { get; internal set; }
        public int CodedWidth { get; internal set; }
        public int CodedHeight { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public int CropLeft { get; internal set; }
        public int CropTop { get; internal set; }
        public VideoUsabilityInformation Vui { get; internal set; }
        public uint ChromaArrayType { get { return SeparateColourPlaneFlag ? 0 : ChromaFormatIdc; } }
        public string ProfileName
        {
            get
            {
                switch (ProfileIdc)
                {
                    case 66: return "Baseline";
                    case 77: return "Main";
                    case 88: return "Extended";
                    case 100: return "High";
                    case 110: return "High 10";
                    case 122: return "High 4:2:2";
                    case 244: return "High 4:4:4 Predictive";
                    case 44: return "CAVLC 4:4:4 Intra";
                    default: return "Profile " + ProfileIdc;
                }
            }
        }
    }
}
