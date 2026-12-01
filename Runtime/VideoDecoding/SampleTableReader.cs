using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Media.IO;

namespace Media.IsoBmff
{
    /// <summary>Expands classic MP4 sample tables without reading the compressed media payload.</summary>
    public static class SampleTableReader
    {
        public const int MaximumSamples = 2000000;
        private struct ChunkRun { internal uint First, Count, Description; }
        private struct ChunkRange { internal long Start, End; }

        /// <summary>Attaches an index or an actionable extraction error to a metadata track.</summary>
        public static void Populate(Stream stream, IsoBmffFile file, Track track, CancellationToken cancellation = default(CancellationToken))
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            track.Samples = null; track.SampleExtractionError = null;
            try { track.Samples = Read(stream, file, track, cancellation); }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is NotSupportedException || exception is OverflowException)
            {
                track.SampleExtractionError = exception.Message;
            }
        }

        public static IReadOnlyList<Sample> Read(string path, IsoBmffFile file, Track track, CancellationToken cancellation = default(CancellationToken))
        {
            using (var stream = File.OpenRead(path)) return Read(stream, file, track, cancellation);
        }

        /// <summary>Validates sample locations against mdat; leaves caller's stream open.</summary>
        public static IReadOnlyList<Sample> Read(Stream stream, IsoBmffFile file, Track track, CancellationToken cancellation = default(CancellationToken))
        {
            if (file == null || track == null) throw new ArgumentNullException(file == null ? nameof(file) : nameof(track));
            var r = new BigEndianReader(stream);
            if (stream.Length != file.FileSize) throw new InvalidDataException("Source length changed; inspect the file again.");
            if (file.Boxes.Exists(b => b.Type == "moof") || file.Boxes.Exists(b => b.Type == "moov" && b.Children.Exists(c => c.Type == "mvex")))
                throw new NotSupportedException("Fragmented MP4 sample extraction is not supported yet.");
            if (track.Avc == null || (track.Codec != "avc1" && track.Codec != "avc3"))
                throw new NotSupportedException("Sample extraction currently supports unencrypted AVC video tracks only.");
            if (track.Timescale == 0) throw new InvalidDataException("Track timescale is zero.");
            var stsd = One(track, "stsd", true);
            Header(r, stsd, 0);
            if (r.U32() != 1 || stsd.Children.Count != 1)
                throw new NotSupportedException("Multiple sample descriptions are not supported for extraction yet.");
            if (!track.HasLocalDataReference)
                throw new NotSupportedException("Extraction requires a self-contained local data reference (dref).");
            if (stsd.Children[0].Children.Exists(b => b.Type == "sinf") || One(track, "senc", false) != null)
                throw new NotSupportedException("Encrypted samples are not supported.");
            var sizes = ReadSizes(r, track);
            var offsets = ReadOffsets(r, track);
            var runs = ReadChunkRuns(r, track, offsets.Length);
            var samples = new Sample[sizes.Length];
            var ranges = new List<ChunkRange>(offsets.Length);
            int sampleIndex = 0, runIndex = 0;
            for (int chunk = 0; chunk < offsets.Length; chunk++)
            {
                cancellation.ThrowIfCancellationRequested();
                while (runIndex + 1 < runs.Length && runs[runIndex + 1].First <= chunk + 1) runIndex++;
                var run = runs[runIndex];
                if (run.Count > sizes.Length - sampleIndex) throw Invalid("stsc maps more samples than the size table contains.");
                long position = offsets[chunk];
                long chunkStart = position;
                for (uint i = 0; i < run.Count; i++)
                {
                    uint size = sizes[sampleIndex];
                    samples[sampleIndex] = new Sample { Number = (uint)sampleIndex + 1, ChunkNumber = (uint)chunk + 1,
                        SampleDescriptionIndex = run.Description, Offset = position, Size = size };
                    position = checked(position + size); sampleIndex++;
                }
                bool contained = file.Boxes.Exists(b => b.Type == "mdat" && chunkStart >= b.PayloadOffset && position <= b.End);
                if (!contained) throw Invalid("Chunk " + (chunk + 1) + " points outside an mdat payload.");
                ranges.Add(new ChunkRange { Start = chunkStart, End = position });
            }
            if (sampleIndex != sizes.Length) throw Invalid("Chunk map does not cover the declared sample count.");
            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            for (int i = 1; i < ranges.Count; i++)
                if (ranges[i].Start < ranges[i - 1].End) throw Invalid("Sample chunks overlap.");
            ReadTiming(r, track, samples, false, cancellation);
            if (One(track, "ctts", false) != null) ReadTiming(r, track, samples, true, cancellation);
            ReadSync(r, track, samples);
            return Array.AsReadOnly(samples);
        }

        private static uint[] ReadSizes(BigEndianReader r, Track track)
        {
            var stsz = One(track, "stsz", false); var stz2 = One(track, "stz2", false);
            if ((stsz == null) == (stz2 == null)) throw Invalid("Expected exactly one stsz or stz2 table.");
            uint fixedSize = 0; byte bits = 0;
            if (stsz != null) { Header(r, stsz, 0); fixedSize = r.U32(); }
            else
            {
                Header(r, stz2, 0); r.Skip(3); bits = r.U8();
                if (bits != 4 && bits != 8 && bits != 16) throw Invalid("Invalid compact sample size width.");
            }
            int count = Count(r.U32());
            if (count != track.SampleCount) throw Invalid("Sample count changed since metadata inspection.");
            if (stsz != null && fixedSize == 0) r.Need((long)count * 4);
            if (stz2 != null) r.Need(((long)count * bits + 7) / 8);
            var result = new uint[count]; byte packed = 0;
            for (int i = 0; i < count; i++)
            {
                if (stsz != null) result[i] = fixedSize == 0 ? r.U32() : fixedSize;
                else if (bits == 16) result[i] = r.U16();
                else if (bits == 8) result[i] = r.U8();
                else { if ((i & 1) == 0) packed = r.U8(); result[i] = (uint)(((i & 1) == 0 ? packed >> 4 : packed) & 15); }
                if (result[i] == 0) throw Invalid("Zero-byte AVC samples are not supported.");
            }
            return result;
        }

        private static long[] ReadOffsets(BigEndianReader r, Track track)
        {
            var stco = One(track, "stco", false); var co64 = One(track, "co64", false);
            if ((stco == null) == (co64 == null)) throw Invalid("Expected exactly one stco or co64 table.");
            Header(r, stco ?? co64, 0); int count = Count(r.U32()); r.Need((long)count * (co64 == null ? 4 : 8));
            var result = new long[count];
            for (int i = 0; i < count; i++) result[i] = checked((long)(co64 == null ? r.U32() : r.U64()));
            return result;
        }

        private static ChunkRun[] ReadChunkRuns(BigEndianReader r, Track track, int chunks)
        {
            Header(r, One(track, "stsc", true), 0); int count = Count(r.U32()); r.Need((long)count * 12);
            if ((chunks == 0) != (count == 0)) throw Invalid("Chunk run count does not match chunk offsets.");
            var result = new ChunkRun[count];
            for (int i = 0; i < count; i++)
            {
                var run = new ChunkRun { First = r.U32(), Count = r.U32(), Description = r.U32() };
                if (run.First == 0 || run.First > chunks || (i == 0 && run.First != 1) || (i > 0 && run.First <= result[i - 1].First) || run.Count == 0)
                    throw Invalid("Invalid or unordered stsc chunk run.");
                if (run.Description != 1) throw new NotSupportedException("Unsupported sample description index " + run.Description + ".");
                result[i] = run;
            }
            return result;
        }

        private static void ReadTiming(BigEndianReader r, Track track, Sample[] samples, bool composition, CancellationToken cancellation)
        {
            byte version = Header(r, One(track, composition ? "ctts" : "stts", true), composition ? 1 : 0);
            int count = Count(r.U32()); r.Need((long)count * 8);
            int position = 0; long decodeTime = 0;
            for (int run = 0; run < count; run++)
            {
                cancellation.ThrowIfCancellationRequested();
                uint repeats = r.U32(); uint raw = r.U32();
                long value = composition && version == 1 ? unchecked((int)raw) : (long)raw;
                if (repeats == 0 || repeats > samples.Length - position) throw Invalid("Timing run has an invalid sample count.");
                for (uint i = 0; i < repeats; i++, position++)
                {
                    if (composition) samples[position].CompositionTime = checked(samples[position].DecodeTime + value);
                    else
                    {
                        samples[position].DecodeTime = decodeTime;
                        samples[position].CompositionTime = decodeTime;
                        samples[position].Duration = raw; decodeTime = checked(decodeTime + raw);
                    }
                }
            }
            if (position != samples.Length) throw Invalid("Timing table does not cover every sample.");
        }

        private static void ReadSync(BigEndianReader r, Track track, Sample[] samples)
        {
            var stss = One(track, "stss", false);
            if (stss == null) { for (int i = 0; i < samples.Length; i++) samples[i].IsSync = true; return; }
            Header(r, stss, 0); int count = Count(r.U32()); r.Need((long)count * 4); uint previous = 0;
            for (int i = 0; i < count; i++)
            {
                uint number = r.U32();
                if (number <= previous || number > samples.Length) throw Invalid("Invalid or unordered sync sample number.");
                samples[(int)number - 1].IsSync = true; previous = number;
            }
        }

        internal static bool IsLocalDataReference(Stream stream, Box dinf, ushort reference)
        {
            if (dinf == null || reference == 0) return false;
            var dref = dinf.Children.Find(b => b.Type == "dref");
            if (dref == null) return false;
            var r = new BigEndianReader(stream); Header(r, dref, 0); uint count = r.U32();
            if (count > 100000 || reference > count) return false;
            for (uint i = 1; i <= count; i++)
            {
                long start = stream.Position; uint size = r.U32(); uint type = r.U32();
                if (size < 12 || size > dref.End - start) throw Invalid("Invalid data reference entry.");
                uint flags = r.U32();
                if (i == reference) return type == 0x75726C20 && flags == 1; // url + self-contained flag, version 0
                r.Skip(size - 12);
            }
            return false;
        }

        private static Box One(Track track, string type, bool required)
        {
            Box result = null;
            foreach (var box in track.SampleTables)
                if (box.Type == type) { if (result != null) throw Invalid("Duplicate " + type + " table."); result = box; }
            if (required && result == null) throw Invalid("Missing " + type + " table.");
            return result;
        }
        private static byte Header(BigEndianReader r, Box box, int maximumVersion)
        {
            r.Range(box.PayloadOffset, box.End); byte version = r.U8(); r.Skip(3);
            if (version > maximumVersion) throw Invalid("Unsupported " + box.Type + " version."); return version;
        }
        private static int Count(uint count)
        {
            if (count > MaximumSamples) throw new NotSupportedException("Table exceeds the " + MaximumSamples + " entry inspection limit.");
            return (int)count;
        }
        private static InvalidDataException Invalid(string message) { return new InvalidDataException(message); }
    }
}
