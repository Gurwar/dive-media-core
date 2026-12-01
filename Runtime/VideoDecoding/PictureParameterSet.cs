namespace Media.Avc
{
    public sealed class PictureParameterSet : SyntaxStructure
    {
        public uint Id { get; internal set; }
        public uint SequenceParameterSetId { get; internal set; }
        public bool EntropyCodingModeFlag { get; internal set; }
        public bool BottomFieldPicOrderInFramePresentFlag { get; internal set; }
        public uint NumRefIdxL0DefaultActive { get; internal set; }
        public uint NumRefIdxL1DefaultActive { get; internal set; }
        public bool WeightedPredFlag { get; internal set; }
        public uint WeightedBipredIdc { get; internal set; }
        public int PicInitQp { get; internal set; }
        public int PicInitQs { get; internal set; }
        public int ChromaQpIndexOffset { get; internal set; }
        public int SecondChromaQpIndexOffset { get; internal set; }
        public bool DeblockingFilterControlPresentFlag { get; internal set; }
        public bool ConstrainedIntraPredFlag { get; internal set; }
        public bool RedundantPicCntPresentFlag { get; internal set; }
        public bool Transform8x8ModeFlag { get; internal set; }
    }
}
