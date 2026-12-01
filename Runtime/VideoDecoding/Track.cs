using System.Collections.Generic;
using Media.Avc;

namespace Media.IsoBmff
{
    public sealed class Track
    {
        public uint Id { get; internal set; }
        public string Handler { get; internal set; }
        public string Codec { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public uint Timescale { get; internal set; }
        public ulong Duration { get; internal set; }
        public double DurationSeconds { get { return Timescale == 0 ? 0 : (double)Duration / Timescale; } }
        public uint SampleCount { get; internal set; }
        public uint ChunkCount { get; internal set; }
        public uint? SyncSampleCount { get; internal set; }
        public AVCDecoderConfigurationRecord Avc { get; internal set; }
        public ushort DataReferenceIndex { get; internal set; }
        public bool HasLocalDataReference { get; internal set; }
        public IReadOnlyList<Sample> Samples { get; internal set; }
        public string SampleExtractionError { get; internal set; }
        public ParameterSetIndex ParameterSets { get; internal set; }
        public string ParameterSetError { get; internal set; }
        public IReadOnlyList<SyntaxParseResult> ConfigurationSyntax { get; internal set; }
        // The original table boxes retain offsets for the next milestone's sample iterator.
        public List<Box> SampleTables { get; private set; } = new List<Box>();
    }
}
