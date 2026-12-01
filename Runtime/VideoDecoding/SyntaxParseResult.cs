namespace Media.Avc
{
    /// <summary>Parsed structure or an explicit reason why this NAL's syntax was not parsed.</summary>
    public sealed class SyntaxParseResult
    {
        public byte NalUnitType { get; internal set; }
        public SyntaxStructure Syntax { get; internal set; }
        public string Status { get; internal set; }
        public string Note { get; internal set; }
    }
}
