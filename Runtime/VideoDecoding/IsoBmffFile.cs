using System.Collections.Generic;

namespace Media.IsoBmff
{
    public sealed class IsoBmffFile
    {
        public long FileSize { get; internal set; }
        public string MajorBrand { get; internal set; }
        public uint MinorVersion { get; internal set; }
        public uint Timescale { get; internal set; }
        public ulong Duration { get; internal set; }
        public double DurationSeconds { get { return Timescale == 0 ? 0 : (double)Duration / Timescale; } }
        public List<string> CompatibleBrands { get; private set; } = new List<string>();
        public List<Box> Boxes { get; private set; } = new List<Box>();
        public List<Track> Tracks { get; private set; } = new List<Track>();
        public List<string> Warnings { get; private set; } = new List<string>();
    }
}
