using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Media.IsoBmff;

namespace Media.Avc
{
    public static class IdrPictureDecoder
    {
        /// <summary>Reconstructs all IDR slices in one MP4 sample. Does not use a platform video decoder.</summary>
        public static DecodedPicture Decode(Stream stream, Track track, int sampleIndex, CancellationToken cancellation = default(CancellationToken))
        {
            if (track == null || track.Samples == null || track.ParameterSets == null) throw new ArgumentException("An AVC track with sample and parameter-set indexes is required.");
            if (sampleIndex < 0 || sampleIndex >= track.Samples.Count) throw new ArgumentOutOfRangeException(nameof(sampleIndex));
            var context = track.ParameterSets.CreateContext(sampleIndex, cancellation);
            MacroblockDecoder decoder = null; SequenceParameterSet firstSequence = null; SliceHeader firstHeader = null;
            foreach (var unit in NalUnitReader.Read(stream, track.Samples[sampleIndex], track.Avc.NalLengthSize, cancellation))
            {
                cancellation.ThrowIfCancellationRequested();
                if (unit.NalUnitType == 7 || unit.NalUnitType == 8) { context.ParseNal(stream, unit); continue; }
                if (unit.NalUnitType == 1 || unit.NalUnitType == 2 || unit.NalUnitType == 3 || unit.NalUnitType == 4 || unit.NalUnitType == 19 || unit.NalUnitType == 20 || unit.NalUnitType == 21)
                    throw new NotSupportedException("Selected sample contains non-IDR or extension slice data. Select an ordinary IDR sample.");
                if (unit.NalUnitType != 5) continue;
                byte[] nal = NalUnitReader.ReadPayload(stream, unit, 4 * 1024 * 1024);
                var parsed = context.ParseNal(nal); var header = parsed.Syntax as SliceHeader;
                if (header == null) throw new InvalidDataException("IDR header could not be resolved: " + parsed.Note);
                var pps = context.GetPictureParameterSet(header.PictureParameterSetId);
                var sps = context.GetSequenceParameterSet(pps.SequenceParameterSetId);
                if (decoder == null) { decoder = new MacroblockDecoder(sps); firstSequence = sps; firstHeader = header; }
                else
                {
                    if (!SameSyntax(firstSequence, sps) || header.IdrPicId != firstHeader.IdrPicId || header.FrameNum != firstHeader.FrameNum ||
                        header.PicOrderCntLsb != firstHeader.PicOrderCntLsb || header.DeltaPicOrderCnt0 != firstHeader.DeltaPicOrderCnt0 || header.DeltaPicOrderCnt1 != firstHeader.DeltaPicOrderCnt1 || header.DeltaPicOrderCntBottom != firstHeader.DeltaPicOrderCntBottom)
                        throw new NotSupportedException("Sample contains inconsistent slice headers or multiple pictures.");
                }
                decoder.DecodeSlice(nal, header, pps, cancellation);
            }
            if (decoder == null) throw new NotSupportedException("Selected sample has no IDR slices. Choose an IDR sample first.");
            var result = decoder.Finish(cancellation);
            var notes = new List<string>();
            if (result.MatrixCoefficients == 2) notes.Add("Unspecified colour matrix: preview uses BT.601.");
            notes.Add("One IDR picture reconstructed; inter-picture playback is not implemented.");
            result.Notes = notes.AsReadOnly(); return result;
        }
        private static bool SameSyntax(SyntaxStructure a, SyntaxStructure b)
        {
            if (a.Elements.Count != b.Elements.Count) return false;
            for (int i = 0; i < a.Elements.Count; i++) if (a.Elements[i].Name != b.Elements[i].Name || a.Elements[i].Value != b.Elements[i].Value) return false;
            return true;
        }
    }
}
