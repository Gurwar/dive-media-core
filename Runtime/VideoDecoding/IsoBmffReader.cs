using Media.Avc;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Media.IsoBmff
{
    /// <summary>Seek-based ISO BMFF inspector; skips media payloads instead of loading the video into memory.</summary>
    public sealed class IsoBmffReader
    {
        private readonly Stream stream;
        private long limit;
        private int boxCount;
        private const int MaxBoxes = 100000;
        private IsoBmffReader(Stream stream) { this.stream = stream; limit = stream.Length; }

        public static IsoBmffFile Read(string path)
        {
            using (var file = File.OpenRead(path)) return Read(file);
        }

        /// <summary>Reads from the start. Leaves the caller's stream open; its position is changed.</summary>
        public static IsoBmffFile Read(Stream stream)
        {
            if (stream == null || !stream.CanRead || !stream.CanSeek)
                throw new ArgumentException("MP4 inspection requires a readable, seekable stream.");
            return new IsoBmffReader(stream).Inspect();
        }

        private IsoBmffFile Inspect()
        {
            var result = new IsoBmffFile { FileSize = stream.Length };
            result.Boxes.AddRange(ReadBoxes(0, stream.Length, 0));
            var ftyp = Find(result.Boxes, "ftyp");
            if (ftyp == null) throw Invalid("Missing ftyp box; expected an MP4 file.");
            At(ftyp);
            result.MajorBrand = FourCC();
            result.MinorVersion = U32();
            while (stream.Position < limit) result.CompatibleBrands.Add(FourCC());
            var moov = Find(result.Boxes, "moov");
            if (moov == null) throw Invalid("Missing moov box; movie metadata is unavailable.");
            var mvhd = Find(moov.Children, "mvhd");
            if (mvhd != null)
            {
                uint scale; ulong duration;
                ReadTime(mvhd, out scale, out duration);
                result.Timescale = scale; result.Duration = duration;
            }
            foreach (var box in moov.Children)
                if (box.Type == "trak") result.Tracks.Add(ReadTrack(box, result));
            if (Find(moov.Children, "mvex") != null || Find(result.Boxes, "moof") != null)
                result.Warnings.Add("Fragmented MP4 detected. Fragment sample information is not extracted in this milestone.");
            bool h264 = false;
            foreach (var track in result.Tracks) if (track.Avc != null) h264 = true;
            if (!h264) result.Warnings.Add("No supported avc1/avc3 H.264 video description was found.");
            return result;
        }

        private List<Box> ReadBoxes(long start, long end, int depth)
        {
            if (depth > 32) throw Invalid("Box nesting exceeds the supported depth.");
            var boxes = new List<Box>();
            long position = start;
            while (position < end)
            {
                stream.Position = position; limit = end;
                uint shortSize = U32(); string type = FourCC();
                ulong size = shortSize == 1 ? U64() : shortSize == 0 ? (ulong)(end - position) : shortSize;
                if (type == "uuid") Skip(16);
                long headerSize = stream.Position - position;
                if (size < (ulong)headerSize || size > (ulong)(end - position))
                    throw Invalid("Invalid size for box " + type + " at " + position + ".");
                if (++boxCount > MaxBoxes) throw Invalid("Box count exceeds the inspection limit.");
                var box = new Box { Type = type, Offset = position, Size = (long)size, PayloadOffset = stream.Position };
                if (IsContainer(type)) box.Children.AddRange(ReadBoxes(box.PayloadOffset, box.End, depth + 1));
                boxes.Add(box); position = box.End;
            }
            return boxes;
        }

        private Track ReadTrack(Box trak, IsoBmffFile file)
        {
            var track = new Track();
            var tkhd = Find(trak.Children, "tkhd");
            if (tkhd != null)
            {
                At(tkhd); byte version = FullBoxVersion(); CheckVersion(version, 1);
                Skip(version == 1 ? 16 : 8); track.Id = U32();
            }
            var mdia = Find(trak.Children, "mdia");
            if (mdia == null) throw Invalid("Track is missing mdia.");
            var mdhd = Find(mdia.Children, "mdhd");
            if (mdhd != null)
            {
                uint scale; ulong duration; ReadTime(mdhd, out scale, out duration);
                track.Timescale = scale; track.Duration = duration;
            }
            var hdlr = Find(mdia.Children, "hdlr");
            if (hdlr != null) { At(hdlr); CheckVersion(FullBoxVersion(), 0); Skip(4); track.Handler = FourCC(); }
            var minf = Find(mdia.Children, "minf");
            var stbl = minf == null ? null : Find(minf.Children, "stbl");
            if (stbl == null) return track;
            track.SampleTables.AddRange(stbl.Children);
            foreach (var table in stbl.Children)
            {
                if (table.Type == "stsd") ReadDescriptions(table, track, file);
                else if (table.Type == "stsz")
                {
                    At(table); CheckVersion(FullBoxVersion(), 0);
                    uint fixedSize = U32(); track.SampleCount = U32();
                    if (fixedSize == 0) RequireEntries(track.SampleCount, 4);
                }
                else if (table.Type == "stz2")
                {
                    At(table); CheckVersion(FullBoxVersion(), 0); Skip(3); byte bits = U8();
                    track.SampleCount = U32();
                    if (bits != 4 && bits != 8 && bits != 16) throw Invalid("Invalid stz2 field size.");
                    Need(((long)track.SampleCount * bits + 7) / 8);
                }
                else if (table.Type == "stco" || table.Type == "co64" || table.Type == "stss")
                {
                    At(table); CheckVersion(FullBoxVersion(), 0); uint count = U32();
                    RequireEntries(count, table.Type == "co64" ? 8 : 4);
                    if (table.Type == "stss") track.SyncSampleCount = count; else track.ChunkCount = count;
                }
                else if (table.Type == "stts" || table.Type == "ctts" || table.Type == "stsc")
                {
                    At(table); CheckVersion(FullBoxVersion(), table.Type == "ctts" ? 1 : 0);
                    RequireEntries(U32(), table.Type == "stsc" ? 12 : 8);
                }
            }
            track.HasLocalDataReference = SampleTableReader.IsLocalDataReference(stream, Find(minf.Children, "dinf"), track.DataReferenceIndex);
            if (track.Avc != null && !track.HasLocalDataReference)
                file.Warnings.Add("Track " + track.Id + " does not declare a self-contained local data reference; sample extraction is unavailable.");
            if (Find(trak.Children, "edts") != null)
                file.Warnings.Add("Track " + track.Id + " has an edit list; durations shown are media time, without movie timeline edits.");
            return track;
        }

        private void ReadDescriptions(Box stsd, Track track, IsoBmffFile file)
        {
            At(stsd); CheckVersion(FullBoxVersion(), 0); uint count = U32();
            long entriesStart = stream.Position;
            RequireEntries(count, 8);
            var entries = ReadBoxes(entriesStart, stsd.End, 0);
            if ((uint)entries.Count != count) throw Invalid("stsd entry count does not match its contents.");
            stsd.Children.AddRange(entries);
            if (count > 1) file.Warnings.Add("Track " + track.Id + " has multiple sample descriptions; only the first is extracted.");
            if (entries.Count == 0) return;
            var entry = entries[0]; track.Codec = entry.Type;
            if (track.Handler != "vide") return;
            if (entry.Type != "avc1" && entry.Type != "avc3")
            {
                file.Warnings.Add("Track " + track.Id + " uses unsupported video codec " + entry.Type + "."); return;
            }
            At(entry); Skip(6); ushort reference = U16();
            track.DataReferenceIndex = reference;
            Skip(16); track.Width = U16(); track.Height = U16(); Skip(50);
            entry.Children.AddRange(ReadBoxes(stream.Position, entry.End, 0));
            var avcc = Find(entry.Children, "avcC");
            if (avcc == null) throw Invalid("H.264 sample description is missing avcC.");
            At(avcc);
            if (U8() != 1) throw Invalid("Unsupported avcC configuration version.");
            var config = new AVCDecoderConfigurationRecord { Profile = U8(), Compatibility = U8(), Level = U8() };
            config.NalLengthSize = (U8() & 3) + 1;
            if (config.NalLengthSize == 3) throw Invalid("Reserved AVC NAL length size.");
            int spsCount = U8() & 31;
            for (int i = 0; i < spsCount; i++) config.SequenceParameterSets.Add(Bytes(U16()));
            int ppsCount = U8();
            for (int i = 0; i < ppsCount; i++) config.PictureParameterSets.Add(Bytes(U16()));
            // Optional high-profile avcC extension bytes remain in the box for a later codec milestone.
            track.Avc = config;
        }

        private void ReadTime(Box box, out uint timescale, out ulong duration)
        {
            At(box); byte version = FullBoxVersion(); CheckVersion(version, 1);
            Skip(version == 1 ? 16 : 8); timescale = U32(); duration = version == 1 ? U64() : U32();
            if (timescale == 0) throw Invalid(box.Type + " has a zero timescale.");
        }

        private static bool IsContainer(string type)
        {
            return type == "moov" || type == "trak" || type == "mdia" || type == "minf" ||
                type == "stbl" || type == "edts" || type == "dinf" || type == "mvex" ||
                type == "moof" || type == "traf";
        }
        private static Box Find(List<Box> boxes, string type) { return boxes.Find(box => box.Type == type); }
        private void At(Box box) { stream.Position = box.PayloadOffset; limit = box.End; }
        private byte FullBoxVersion() { byte version = U8(); Skip(3); return version; }
        private void CheckVersion(byte version, int max) { if (version > max) throw Invalid("Unsupported full-box version " + version + "."); }
        private void RequireEntries(uint count, int width) { Need((long)count * width); }
        private void Need(long count)
        {
            if (count < 0 || count > limit - stream.Position) throw Invalid("Truncated box at byte " + stream.Position + ".");
        }
        private void Skip(long count) { Need(count); stream.Position += count; }
        private byte U8() { Need(1); int value = stream.ReadByte(); if (value < 0) throw Invalid("Unexpected end of file."); return (byte)value; }
        private ushort U16() { return (ushort)((U8() << 8) | U8()); }
        private uint U32() { return ((uint)U16() << 16) | U16(); }
        private ulong U64() { return ((ulong)U32() << 32) | U32(); }
        private string FourCC() { return Encoding.ASCII.GetString(Bytes(4)); }
        private byte[] Bytes(int count)
        {
            Need(count); var bytes = new byte[count]; int read = 0;
            while (read < count)
            {
                int n = stream.Read(bytes, read, count - read);
                if (n == 0) throw Invalid("Unexpected end of file."); read += n;
            }
            return bytes;
        }
        private static InvalidDataException Invalid(string message) { return new InvalidDataException(message); }
    }
}
