namespace Media.Avc
{
    /// <summary>A parsed syntax element and its location in the unescaped RBSP (NAL header excluded).</summary>
    public sealed class SyntaxElement
    {
        public string Name { get; internal set; }
        public string Value { get; internal set; }
        public int BitOffset { get; internal set; }
        public int BitLength { get; internal set; }
    }
}
