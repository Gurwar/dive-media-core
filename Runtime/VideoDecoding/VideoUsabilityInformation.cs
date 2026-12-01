namespace Media.Avc
{
    public sealed class VideoUsabilityInformation
    {
        public uint AspectRatioIdc { get; internal set; }
        public uint SarWidth { get; internal set; }
        public uint SarHeight { get; internal set; }
        public bool? FullRange { get; internal set; }
        public uint ColourPrimaries { get; internal set; } = 2;
        public uint TransferCharacteristics { get; internal set; } = 2;
        public uint MatrixCoefficients { get; internal set; } = 2;
        public uint NumUnitsInTick { get; internal set; }
        public uint TimeScale { get; internal set; }
        public bool FixedFrameRateFlag { get; internal set; }
        /// <summary>Nominal clock-derived rate, not a measured MP4 frame rate.</summary>
        public double? NominalFrameRate { get { return NumUnitsInTick == 0 ? (double?)null : TimeScale / (2d * NumUnitsInTick); } }
        public uint? MaxNumReorderFrames { get; internal set; }
        public uint? MaxDecFrameBuffering { get; internal set; }
    }
}
