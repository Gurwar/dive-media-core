using System.Collections.Generic;

namespace Media.Avc
{
    public abstract class SyntaxStructure
    {
        public IReadOnlyList<SyntaxElement> Elements { get; internal set; }
        public int HeaderBitLength { get; internal set; }
    }
}
