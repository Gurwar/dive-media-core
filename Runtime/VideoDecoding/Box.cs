using System.Collections.Generic;

namespace Media.IsoBmff
{
    public sealed class Box
    {
        public string Type { get; internal set; }
        public long Offset { get; internal set; }
        public long Size { get; internal set; }
        public long PayloadOffset { get; internal set; }
        public long End { get { return Offset + Size; } }
        public List<Box> Children { get; private set; } = new List<Box>();
    }
}
