using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Media.IsoBmff;

namespace Media.Avc
{
    /// <summary>Raw parameter-set history, allowing random sample inspection with correct decode-order context.</summary>
    public sealed class ParameterSetIndex
    {
        private sealed class Entry { internal int Sample; internal byte[] Nal; }
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<byte[]> configuration = new List<byte[]>();
        public IReadOnlyList<SyntaxParseResult> ConfigurationSyntax { get; private set; }
        public int InBandParameterSetCount { get { return entries.Count; } }

        public static void Populate(Stream stream, Track track, CancellationToken cancellation = default(CancellationToken))
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            track.ParameterSets = null; track.ParameterSetError = null;
            var context = new ParameterSetStore(); var configured = new List<SyntaxParseResult>();
            if (track.Avc != null)
            {
                foreach (var nal in track.Avc.SequenceParameterSets) configured.Add(context.ParseNal(nal));
                foreach (var nal in track.Avc.PictureParameterSets) configured.Add(context.ParseNal(nal));
            }
            track.ConfigurationSyntax = configured.AsReadOnly();
            if (track.Samples == null) { track.ParameterSetError = "Sample index unavailable; only avcC configuration can be parsed."; return; }
            try { track.ParameterSets = Build(stream, track, cancellation); }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is NotSupportedException || exception is OverflowException)
            {
                track.ParameterSetError = exception.Message;
            }
        }

        public static ParameterSetIndex Build(Stream stream, Track track, CancellationToken cancellation = default(CancellationToken))
        {
            if (track == null || track.Avc == null || track.Samples == null) throw new ArgumentException("An indexed AVC track is required.");
            var result = new ParameterSetIndex();
            long storedBytes = 0;
            foreach (var nal in track.Avc.SequenceParameterSets) { storedBytes += nal.Length; result.configuration.Add((byte[])nal.Clone()); }
            foreach (var nal in track.Avc.PictureParameterSets) { storedBytes += nal.Length; result.configuration.Add((byte[])nal.Clone()); }
            if (storedBytes > 16 * 1024 * 1024) throw new NotSupportedException("Configured parameter sets exceed the 16 MiB inspection limit.");
            var context = new ParameterSetStore(); var syntax = new List<SyntaxParseResult>();
            foreach (var nal in result.configuration) syntax.Add(context.ParseNal(nal));
            result.ConfigurationSyntax = syntax.AsReadOnly();
            for (int i = 0; i < track.Samples.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var unit in NalUnitReader.Read(stream, track.Samples[i], track.Avc.NalLengthSize, cancellation))
                {
                    if (unit.NalUnitType != 7 && unit.NalUnitType != 8) continue;
                    if (result.entries.Count >= 65536 || storedBytes + unit.Length > 16 * 1024 * 1024)
                        throw new NotSupportedException("Parameter-set history exceeds the 65,536 update / 16 MiB inspection limit.");
                    byte[] nal = NalUnitReader.ReadPayload(stream, unit, 256 * 1024);
                    result.entries.Add(new Entry { Sample = i, Nal = nal }); storedBytes += nal.Length;
                }
            }
            return result;
        }

        /// <summary>Context immediately BEFORE the selected sample. Parse that sample's NALs in their original order.</summary>
        public ParameterSetStore CreateContext(int sampleIndex, CancellationToken cancellation = default(CancellationToken))
        {
            if (sampleIndex < 0) throw new ArgumentOutOfRangeException(nameof(sampleIndex));
            var context = new ParameterSetStore();
            foreach (var nal in configuration) { cancellation.ThrowIfCancellationRequested(); context.ParseNal(nal); }
            foreach (var entry in entries)
            {
                if (entry.Sample >= sampleIndex) break;
                cancellation.ThrowIfCancellationRequested(); context.ParseNal(entry.Nal);
            }
            return context;
        }
    }
}
