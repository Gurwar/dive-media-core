using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Media.IsoBmff;

namespace Media.Avc
{
    /// <summary>Stateful sequential I/P/B decoding. A new session must start at an IDR sample.</summary>
    public sealed class AvcDecoder
    {
        private readonly Track track;
        private readonly ParameterSetStore context;
        private readonly DecodedPictureBuffer buffer=new DecodedPictureBuffer();
        private PictureOrderCount orderCount=new PictureOrderCount();
        private int nextSample,previousReferenceFrameNum;
        private SequenceParameterSet sequence;
        private bool started,faulted;
        public AvcDecoder(Track track,int firstSampleIndex=0,CancellationToken cancellation=default(CancellationToken))
        {
            if(track==null||track.Samples==null||track.ParameterSets==null)throw new ArgumentException("An AVC track with sample and parameter-set indexes is required.");
            if(firstSampleIndex<0||firstSampleIndex>=track.Samples.Count)throw new ArgumentOutOfRangeException(nameof(firstSampleIndex));
            this.track=track;nextSample=firstSampleIndex;context=track.ParameterSets.CreateContext(firstSampleIndex,cancellation);
        }
        public DecodedVideoFrame DecodeSample(Stream stream,int sampleIndex,CancellationToken cancellation=default(CancellationToken))
        {
            if(faulted)throw new InvalidOperationException("Decoder session stopped after a decode failure; start a new session at an IDR.");
            if(sampleIndex!=nextSample||sampleIndex>=track.Samples.Count)throw new ArgumentException("Samples must be decoded consecutively in decode order.");
            try{return Decode(stream,sampleIndex,cancellation);}
            catch{faulted=true;throw;}
        }
        private DecodedVideoFrame Decode(Stream stream,int sampleIndex,CancellationToken cancellation)
        {
            MacroblockDecoder decoder=null;SliceHeader firstHeader=null;SequenceParameterSet firstSequence=null;bool reference=false;
            foreach(var unit in NalUnitReader.Read(stream,track.Samples[sampleIndex],track.Avc.NalLengthSize,cancellation))
            {
                cancellation.ThrowIfCancellationRequested();
                if(unit.NalUnitType==7||unit.NalUnitType==8){context.ParseNal(stream,unit);continue;}
                if(unit.NalUnitType==2||unit.NalUnitType==3||unit.NalUnitType==4||unit.NalUnitType==19||unit.NalUnitType==20||unit.NalUnitType==21)
                    throw new NotSupportedException("Partitioned and extension slice pictures are not supported.");
                if(unit.NalUnitType!=1&&unit.NalUnitType!=5)continue;
                byte[] nal=NalUnitReader.ReadPayload(stream,unit,4*1024*1024);
                var parsed=context.ParseNal(nal);var h=parsed.Syntax as SliceHeader;
                if(h==null)throw new InvalidDataException("Slice header could not be resolved: "+parsed.Note);
                if(h.SliceType%5>2)throw new NotSupportedException("SP and SI slices are not supported.");
                var pps=context.GetPictureParameterSet(h.PictureParameterSetId);var sps=context.GetSequenceParameterSet(pps.SequenceParameterSetId);
                bool isReference=unit.NalRefIdc!=0;
                if(decoder==null)
                {
                    if(!started&&!h.IsIdr)throw new NotSupportedException("Start decoding at an IDR sample to establish reference pictures.");
                    if(h.IsIdr){buffer.Clear();sequence=sps;orderCount=new PictureOrderCount();}
                    else
                    {
                        if(!SameSyntax(sequence,sps))throw new NotSupportedException("Sequence changes require a new IDR picture.");
                        int maximum=1<<sps.Log2MaxFrameNum;
                        if(h.FrameNum!=(previousReferenceFrameNum+1)%maximum&&(!isReference&&h.FrameNum!=previousReferenceFrameNum || isReference))throw new NotSupportedException("frame_num gaps or unsupported reference sequence; seek to an IDR.");
                    }
                    if((long)sps.CodedWidth*sps.CodedHeight*7/2*Math.Max(1,sps.MaxNumRefFrames)>256L*1024*1024)
                        throw new NotSupportedException("Decoded reference pictures exceed the 256 MiB reference-buffer allocation limit.");
                    decoder=new MacroblockDecoder(sps);firstHeader=h;firstSequence=sps;reference=isReference;
                    decoder.Picture.PictureOrderCount=orderCount.Decode(h,sps,isReference);decoder.Picture.SliceType=h.SliceTypeName;
                }
                else if(!SameSyntax(firstSequence,sps)||h.FrameNum!=firstHeader.FrameNum||h.IsIdr!=firstHeader.IsIdr||h.IdrPicId!=firstHeader.IdrPicId||
                    h.PicOrderCntLsb!=firstHeader.PicOrderCntLsb||h.DeltaPicOrderCnt0!=firstHeader.DeltaPicOrderCnt0||h.DeltaPicOrderCnt1!=firstHeader.DeltaPicOrderCnt1||
                    h.DeltaPicOrderCntBottom!=firstHeader.DeltaPicOrderCntBottom||reference!=isReference||!SameMarking(firstHeader,h))
                    throw new InvalidDataException("Sample contains inconsistent picture headers or reference marking.");
                var references=h.SliceType%5<2?buffer.List0(h,sps,decoder.Picture.PictureOrderCount):null;
                var list1=h.SliceType%5==1?buffer.List1(h,sps,decoder.Picture.PictureOrderCount):null;
                decoder.DecodeSlice(nal,h,pps,cancellation,references,list1);
            }
            if(decoder==null)throw new NotSupportedException("Sample contains no supported coded picture.");
            var picture=decoder.Finish(cancellation);
            bool reset=buffer.Store(picture,firstHeader,firstSequence,reference);
            if(reset){orderCount.ResetAfterMarking();picture.PictureOrderCount=0;}
            if(reference)previousReferenceFrameNum=reset?0:(int)firstHeader.FrameNum;
            started=true;nextSample++;
            var notes=new List<string>();if(picture.MatrixCoefficients==2)notes.Add("Unspecified colour matrix: preview uses BT.601.");
            notes.Add("Progressive CAVLC I/P/B reconstruction; audio and CABAC are not implemented.");picture.Notes=notes.AsReadOnly();
            var sample=track.Samples[sampleIndex];
            return new DecodedVideoFrame {Picture=picture,SampleIndex=sampleIndex,DecodeTime=sample.DecodeTime,PresentationTime=sample.CompositionTime,Duration=sample.Duration,Timescale=track.Timescale,IsIdr=firstHeader.IsIdr};
        }
        private static bool SameSyntax(SyntaxStructure a,SyntaxStructure b)
        {
            if(a==null||b==null||a.Elements.Count!=b.Elements.Count)return false;
            for(int i=0;i<a.Elements.Count;i++)if(a.Elements[i].Name!=b.Elements[i].Name||a.Elements[i].Value!=b.Elements[i].Value)return false;
            return true;
        }
        private static bool SameMarking(SliceHeader a,SliceHeader b)
        {
            foreach(var field in a.Elements)
                if(field.Name.StartsWith("dec_ref_pic_marking",StringComparison.Ordinal)||field.Name=="adaptive_ref_pic_marking_mode_flag"||field.Name=="long_term_reference_flag"||field.Name=="no_output_of_prior_pics_flag")
                {
                    bool match=false;foreach(var other in b.Elements)if(other.Name==field.Name&&other.Value==field.Value){match=true;break;}
                    if(!match)return false;
                }
            return true;
        }
    }
}
