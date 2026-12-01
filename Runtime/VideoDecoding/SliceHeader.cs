namespace Media.Avc
{
    /// <summary>Parsed slice header only; no macroblock data or reconstructed POC is implied.</summary>
    public sealed class SliceHeader : SyntaxStructure
    {
        public uint FirstMbInSlice { get; internal set; }
        public uint SliceType { get; internal set; }
        public string SliceTypeName { get { return new[] { "P", "B", "I", "SP", "SI" }[SliceType % 5]; } }
        public uint PictureParameterSetId { get; internal set; }
        public uint SequenceParameterSetId { get; internal set; }
        public uint FrameNum { get; internal set; }
        public bool FieldPicFlag { get; internal set; }
        public bool BottomFieldFlag { get; internal set; }
        public bool IsIdr { get; internal set; }
        public uint? IdrPicId { get; internal set; }
        public uint? PicOrderCntLsb { get; internal set; }
        public int? DeltaPicOrderCntBottom { get; internal set; }
        public int? DeltaPicOrderCnt0 { get; internal set; }
        public int? DeltaPicOrderCnt1 { get; internal set; }
        public uint NumRefIdxL0Active { get; internal set; }
        public uint NumRefIdxL1Active { get; internal set; }
        public uint? CabacInitIdc { get; internal set; }
        public int SliceQp { get; internal set; }
        public uint? DisableDeblockingFilterIdc { get; internal set; }
    }
}
