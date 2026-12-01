namespace Media.IsoBmff
{
    /// <summary>One compressed sample in decode order. Time values are in the track's media timescale.</summary>
    public struct Sample
    {
        public uint Number { get; internal set; }
        public uint ChunkNumber { get; internal set; }
        public uint SampleDescriptionIndex { get; internal set; }
        public long Offset { get; internal set; }
        public uint Size { get; internal set; }
        public long DecodeTime { get; internal set; }
        public long CompositionTime { get; internal set; }
        public uint Duration { get; internal set; }
        /// <summary>Container sync flag, not a claim that an IDR NAL has been observed.</summary>
        public bool IsSync { get; internal set; }
    }
}
