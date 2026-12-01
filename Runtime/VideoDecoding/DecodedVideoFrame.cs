namespace Media.Avc
{
    public sealed class DecodedVideoFrame
    {
        public DecodedPicture Picture {get;internal set;}
        public int SampleIndex {get;internal set;}
        public long DecodeTime {get;internal set;}
        public long PresentationTime {get;internal set;}
        public uint Duration {get;internal set;}
        public uint Timescale {get;internal set;}
        public bool IsIdr {get;internal set;}
        public double PresentationSeconds {get{return PresentationTime/(double)Timescale;}}
    }
}
