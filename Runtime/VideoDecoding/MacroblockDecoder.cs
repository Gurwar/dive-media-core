using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;

namespace Media.Avc
{
    /// <summary>Progressive 8-bit 4:2:0 CAVLC I/P/B macroblock reconstruction with flat scaling matrices.</summary>
    internal sealed partial class MacroblockDecoder
    {
        internal readonly DecodedPicture Picture;
        internal readonly int[] SliceMap, QpY, QpCb, QpCr, DisableFilter, AlphaOffset, BetaOffset;
        internal readonly bool[] IsIntra;
        internal readonly int[] MotionX, MotionY, ReferenceIdentity;
        internal int[] LumaCounts {get{return lumaCounts;}}
        private readonly int[] referenceIndices;
        private readonly bool[] motionKnown;
        internal readonly int[] MotionX1,MotionY1,ReferenceIdentity1;
        private readonly int[] referenceIndices1;
        private readonly bool[] motionKnown1;
        private IReadOnlyList<ReferencePicture> references1;
        private PredictionWeight[] weights1;
        private SliceHeader sliceHeader;
        private int biprediction;
        private bool constrainedIntra;
        private IReadOnlyList<ReferencePicture> references;
        private PredictionWeight[] weights;
        private readonly bool[] complete, ready, modeKnown;
        private readonly int[] modes, lumaCounts, cbCounts, crCounts;
        private readonly int mbWidth, mbHeight, blockWidth;
        private int sliceId, decoded;
        private readonly SequenceParameterSet sequence;
        private static readonly int[] IntraCbp = {47,31,15,0,23,27,29,30,7,11,13,14,39,43,45,46,16,3,5,10,12,19,21,26,28,35,37,42,44,1,2,4,8,17,18,20,24,6,9,22,25,32,33,34,36,40,38,41};
        private static readonly int[] InterCbp = {0,16,1,2,4,8,32,3,5,10,12,15,47,7,11,13,14,6,9,31,35,37,42,44,33,34,36,40,39,43,45,46,17,18,20,24,19,21,26,28,23,27,29,30,22,25,38,41};

        internal MacroblockDecoder(SequenceParameterSet sps)
        {
            sequence = sps;
            if (!sps.FrameMbsOnlyFlag || sps.ChromaFormatIdc != 1 || sps.SeparateColourPlaneFlag || sps.BitDepthLuma != 8 || sps.BitDepthChroma != 8)
                throw new NotSupportedException("Picture reconstruction currently requires progressive 8-bit 4:2:0 AVC.");
            if ((long)sps.CodedWidth * sps.CodedHeight > 4096 * 2160) throw new NotSupportedException("Picture exceeds the 4096×2160 pixel allocation limit.");
            if (HasFlag(sps, "seq_scaling_matrix_present_flag") || HasFlag(sps, "qpprime_y_zero_transform_bypass_flag"))
                throw new NotSupportedException("Explicit scaling matrices and transform bypass are not supported for reconstruction yet.");
            mbWidth = (int)sps.PicWidthInMbs; mbHeight = (int)sps.PicHeightInMapUnits; blockWidth = mbWidth * 4;
            int count = mbWidth * mbHeight;
            Picture = new DecodedPicture { Y = new byte[sps.CodedWidth * sps.CodedHeight], Cb = new byte[sps.CodedWidth * sps.CodedHeight / 4], Cr = new byte[sps.CodedWidth * sps.CodedHeight / 4],
                Stride = sps.CodedWidth, CodedHeight = sps.CodedHeight, Width = sps.Width, Height = sps.Height, CropLeft = sps.CropLeft, CropTop = sps.CropTop,
                MatrixCoefficients = sps.Vui == null ? 2 : sps.Vui.MatrixCoefficients, FullRange = sps.Vui != null && sps.Vui.FullRange == true };
            SliceMap = new int[count]; for (int i = 0; i < count; i++) SliceMap[i] = -1;
            QpY = new int[count]; QpCb = new int[count]; QpCr = new int[count]; DisableFilter = new int[count]; AlphaOffset = new int[count]; BetaOffset = new int[count]; complete = new bool[count];
            modes = new int[count * 16]; ready = new bool[count * 16]; modeKnown = new bool[count * 16]; lumaCounts = new int[count * 16]; cbCounts = new int[count * 4]; crCounts = new int[count * 4];
            IsIntra=new bool[count]; MotionX=new int[count*16]; MotionY=new int[count*16]; ReferenceIdentity=new int[count*16]; referenceIndices=new int[count*16]; motionKnown=new bool[count*16];
            MotionX1=new int[count*16];MotionY1=new int[count*16];ReferenceIdentity1=new int[count*16];referenceIndices1=new int[count*16];motionKnown1=new bool[count*16];
            for(int i=0;i<referenceIndices.Length;i++){referenceIndices[i]=referenceIndices1[i]=-1;ReferenceIdentity[i]=ReferenceIdentity1[i]=-1;}
            Picture.MotionX0=MotionX;Picture.MotionY0=MotionY;Picture.MotionX1=MotionX1;Picture.MotionY1=MotionY1;
            Picture.Reference0=ReferenceIdentity;Picture.Reference1=ReferenceIdentity1;Picture.ReferenceIndex0=referenceIndices;Picture.ReferenceIndex1=referenceIndices1;
            Picture.IntraMacroblocks=IsIntra;Picture.MotionReferences=new Dictionary<int,ReferenceDescriptor>();
        }

        internal void DecodeSlice(byte[] nal, SliceHeader header, PictureParameterSet pps, CancellationToken cancellation, IReadOnlyList<ReferencePicture> list0=null, IReadOnlyList<ReferencePicture> list1=null)
        {
            if (pps.EntropyCodingModeFlag || pps.Transform8x8ModeFlag || HasFlag(pps, "pic_scaling_matrix_present_flag"))
                throw new NotSupportedException("Reconstruction currently supports CAVLC, 4×4 transforms and flat scaling matrices.");
            bool bSlice=header.SliceType%5==1,predictive=header.SliceType%5==0||bSlice;
            if ((!predictive && header.SliceType%5!=2)||header.FieldPicFlag)throw new NotSupportedException("Only progressive I/P/B slices can be reconstructed.");
            if(predictive && (list0==null||list0.Count==0))throw new InvalidDataException("P slice has no decoded reference pictures.");
            if(bSlice&&(list1==null||list1.Count==0))throw new InvalidDataException("B slice has no list-1 references.");
            references=list0;references1=list1;sliceHeader=header;biprediction=(int)pps.WeightedBipredIdc; constrainedIntra=pps.ConstrainedIntraPredFlag;
            RememberReferences(list0);RememberReferences(list1);
            weights=new PredictionWeight[list0==null?0:list0.Count];
            for(int i=0;i<weights.Length;i++)weights[i]=PredictionWeight.Read(header,i,bSlice?biprediction==1:pps.WeightedPredFlag);
            weights1=new PredictionWeight[list1==null?0:list1.Count];
            for(int i=0;i<weights1.Length;i++)weights1[i]=PredictionWeight.Read(header,i,biprediction==1,1);
            if (pps.RedundantPicCntPresentFlag && Get(header, "redundant_pic_cnt") != 0) throw new NotSupportedException("Redundant coded pictures are not supported.");
            var bits = new RbspBitReader(RbspBitReader.FromNalUnit(nal)); bits.SkipBits(header.HeaderBitLength);
            int mb = (int)header.FirstMbInSlice, qp = header.SliceQp;
            while (bits.MoreRbspData())
            {
                cancellation.ThrowIfCancellationRequested();
                if(predictive)
                {
                    int skip=UE(bits,SliceMap.Length-mb,"mb_skip_run");
                    for(int i=0;i<skip;i++)
                    {
                        cancellation.ThrowIfCancellationRequested();BeginMacroblock(mb,header);DecodeSkip(mb,pps,qp,bSlice);complete[mb]=true;decoded++;mb++;
                    }
                    if(!bits.MoreRbspData())break;
                }
                BeginMacroblock(mb,header);
                try { DecodeMacroblock(bits, mb, pps, ref qp,predictive,bSlice); }
                catch (Exception e) when (e is InvalidDataException || e is OverflowException) { throw new InvalidDataException("Macroblock " + mb + " at RBSP bit " + bits.Position + ": " + e.Message, e); }
                complete[mb] = true; decoded++; mb++;
            }
            bits.ReadTrailingBits(); sliceId++; Picture.SliceCount++;
        }

        internal DecodedPicture Finish(CancellationToken cancellation)
        {
            if (decoded != SliceMap.Length) throw new InvalidDataException("Picture is incomplete: reconstructed " + decoded + " of " + SliceMap.Length + " macroblocks.");
            DeblockingFilter.Apply(this, mbWidth, mbHeight, cancellation);
            Picture.MacroblockCount = decoded; return Picture;
        }

        private void DecodeMacroblock(RbspBitReader bits, int mb, PictureParameterSet pps, ref int qp, bool predictive,bool bSlice)
        {
            int type = UE(bits, bSlice?48:predictive?30:25, "mb_type"), mx = mb % mbWidth, my = mb / mbWidth, px = mx * 16, py = my * 16;
            bool inter=predictive && type<(bSlice?23:5);
            if(predictive&&!inter)type-=bSlice?23:5;
            IsIntra[mb]=!inter;
            if(inter){if(bSlice)DecodeBMotion(bits,mb,type);else DecodeMotion(bits,mb,type);SetModes(mx,my,2);}
            else for(int i=0;i<16;i++){int at=LumaIndex(mx,my,i);motionKnown[at]=motionKnown1[at]=true;}
            if (!inter && type == 25)
            {
                while ((bits.Position & 7) != 0) if (bits.ReadFlag()) throw new InvalidDataException("Nonzero pcm_alignment_zero_bit.");
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) Picture.Y[(py + y) * Picture.Stride + px + x] = (byte)bits.ReadBits(8);
                for (int c = 0; c < 2; c++) for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) (c == 0 ? Picture.Cb : Picture.Cr)[(my * 8 + y) * (Picture.Stride / 2) + mx * 8 + x] = (byte)bits.ReadBits(8);
                SetModes(mx, my, 2);
                for (int i = 0; i < 16; i++) { int at = LumaIndex(mx, my, i); ready[at] = true; lumaCounts[at] = 16; }
                for (int i = 0; i < 4; i++) { int at = ChromaIndex(mx, my, i); cbCounts[at] = crCounts[at] = 16; }
                QpY[mb] = QpCb[mb] = QpCr[mb] = 0; Picture.PcmCount++; return;
            }
            bool intra16 = !inter && type != 0;
            if (!inter&&!intra16)
                for (int i = 0; i < 16; i++)
                {
                    int at = LumaIndex(mx, my, i), bx = at % blockWidth, by = at / blockWidth;
                    int prediction = Known(bx - 1, by) && Known(bx, by - 1) ? Math.Min(modes[at - 1], modes[at - blockWidth]) : 2;
                    int mode = prediction;
                    if (!bits.ReadFlag()) { int remainder = (int)bits.ReadBits(3); mode = remainder < prediction ? remainder : remainder + 1; }
                    modes[at] = mode; modeKnown[at] = true;
                }
            else SetModes(mx, my, 2);
            int chromaMode = inter?0:UE(bits, 3, "intra_chroma_pred_mode");
            int cbp = intra16 ? (((type - 1) / 12) * 15 + (((type - 1) / 4) % 3) * 16) : (inter?InterCbp:IntraCbp)[UE(bits, 47, "coded_block_pattern")];
            if (cbp != 0 || intra16)
            {
                int delta = bits.ReadSignedExpGolomb(); if (delta < -26 || delta > 25) throw new InvalidDataException("mb_qp_delta is out of range.");
                qp = (qp + delta + 52) % 52;
            }
            QpY[mb] = qp; QpCb[mb] = ChromaQp(qp, pps.ChromaQpIndexOffset); QpCr[mb] = ChromaQp(qp, pps.SecondChromaQpIndexOffset);
            if(inter&&cbp==0){for(int i=0;i<16;i++)ready[LumaIndex(mx,my,i)]=true;Picture.InterCount++;return;}
            int[] dc = null;
            if (intra16)
            {
                int total; dc = InverseTransform.LumaDc(CavlcDecoder.ReadResidualBlock(bits, Nc(lumaCounts, mx * 4, my * 4, 4), 16, out total), qp);
            }
            var luma = new int[16][];
            for (int i = 0; i < 16; i++)
            {
                int at = LumaIndex(mx, my, i), bx = at % blockWidth, by = at / blockWidth;
                int total = 0; int[] scan = null;
                if ((cbp & (1 << (i / 4))) != 0) scan = CavlcDecoder.ReadResidualBlock(bits, Nc(lumaCounts, bx, by, 4), intra16 ? 15 : 16, out total);
                lumaCounts[at] = total;
                luma[i] = scan == null ? new int[16] : InverseTransform.Dequantize(scan, qp, intra16);
                if (intra16) luma[i][0] = dc[(by % 4) * 4 + bx % 4];
            }
            var chroma = new int[2][][];
            int[][] chromaDc = {new int[4], new int[4]};
            if ((cbp >> 4) > 0)
                for (int c = 0; c < 2; c++) { int total; chromaDc[c] = InverseTransform.ChromaDc(CavlcDecoder.ReadResidualBlock(bits, -1, 4, out total), c == 0 ? QpCb[mb] : QpCr[mb]); }
            for (int c = 0; c < 2; c++)
            {
                chroma[c] = new int[4][];
                for (int i = 0; i < 4; i++)
                {
                    int at = ChromaIndex(mx, my, i), width = mbWidth * 2, total = 0; var counts = c == 0 ? cbCounts : crCounts;
                    int[] scan = (cbp >> 4) == 2 ? CavlcDecoder.ReadResidualBlock(bits, Nc(counts, at % width, at / width, 2), 15, out total) : null;
                    counts[at] = total; chroma[c][i] = scan == null ? new int[16] : InverseTransform.Dequantize(scan, c == 0 ? QpCb[mb] : QpCr[mb], true);
                    chroma[c][i][0] = chromaDc[c][i];
                }
            }
            bool top = AvailableMb(mx, my - 1), left = AvailableMb(mx - 1, my), corner = AvailableMb(mx - 1, my - 1);
            if (intra16) IntraPrediction.Luma16x16(Picture.Y, Picture.Stride, px, py, (type - 1) % 4, top, left, corner);
            for (int i = 0; i < 16; i++)
            {
                int at = LumaIndex(mx, my, i), x = at % blockWidth * 4, y = at / blockWidth * 4;
                if (!inter&&!intra16) Predict4(at, x, y);
                InverseTransform.Add4x4(Picture.Y, Picture.Stride, x, y, luma[i]); ready[at] = true;
            }
            for (int c = 0; c < 2; c++)
            {
                var pixels = c == 0 ? Picture.Cb : Picture.Cr; int stride = Picture.Stride / 2;
                if(!inter)IntraPrediction.Chroma8x8(pixels, stride, mx * 8, my * 8, chromaMode, top, left, corner);
                for (int i = 0; i < 4; i++) InverseTransform.Add4x4(pixels, stride, mx * 8 + i % 2 * 4, my * 8 + i / 2 * 4, chroma[c][i]);
            }
            if(inter)Picture.InterCount++;else if (intra16) Picture.Intra16x16Count++; else Picture.Intra4x4Count++;
        }
        private void BeginMacroblock(int mb,SliceHeader header)
        {
            if(mb<0||mb>=SliceMap.Length||SliceMap[mb]>=0)throw new InvalidDataException("Slice overlaps another slice or exceeds the picture.");
            SliceMap[mb]=sliceId;DisableFilter[mb]=(int)(header.DisableDeblockingFilterIdc??0);
            AlphaOffset[mb]=Get(header,"slice_alpha_c0_offset_div2")*2;BetaOffset[mb]=Get(header,"slice_beta_offset_div2")*2;
        }
        private struct Candidate {internal bool Available;internal int Reference,X,Y;}
        private struct Partition {internal int X,Y,Width,Height,Reference,Group;}
        private Candidate MotionAt(int x,int y,int list=0)
        {
            if(x<0||y<0||x>=blockWidth||y>=mbHeight*4)return new Candidate {Reference=-2};
            int at=y*blockWidth+x;
            if(SliceMap[(y/4)*mbWidth+x/4]!=sliceId||!(list==0?motionKnown:motionKnown1)[at])return new Candidate {Reference=-2};
            return new Candidate {Available=true,Reference=(list==0?referenceIndices:referenceIndices1)[at],X=(list==0?MotionX:MotionX1)[at],Y=(list==0?MotionY:MotionY1)[at]};
        }
        private Candidate PredictMotion(int x,int y,int width,int reference,int macroblockType,int partition,int list=0)
        {
            var a=MotionAt(x-1,y,list);var b=MotionAt(x,y-1,list);var c=MotionAt(x+width,y-1,list);
            if(!c.Available)c=MotionAt(x-1,y-1,list);
            if(macroblockType==1)
            {
                if(partition==0&&b.Reference==reference)return b;
                if(partition==1&&a.Reference==reference)return a;
            }
            if(macroblockType==2)
            {
                if(partition==0&&a.Reference==reference)return a;
                if(partition==1&&c.Reference==reference)return c;
            }
            int matches=(a.Reference==reference?1:0)+(b.Reference==reference?1:0)+(c.Reference==reference?1:0);
            if(matches==1)return a.Reference==reference?a:b.Reference==reference?b:c;
            if(!b.Available&&!c.Available&&a.Available)return a;
            return new Candidate {X=Median(a.X,b.X,c.X),Y=Median(a.Y,b.Y,c.Y)};
        }
        private static int Median(int a,int b,int c){return a+b+c-Math.Min(a,Math.Min(b,c))-Math.Max(a,Math.Max(b,c));}
        private void SetMotion(int mx,int my,Partition p,int vx,int vy)
        {
            for(int y=0;y<p.Height/4;y++)for(int x=0;x<p.Width/4;x++)
            {
                int at=(my*4+p.Y/4+y)*blockWidth+mx*4+p.X/4+x;
                MotionX[at]=vx;MotionY[at]=vy;referenceIndices[at]=p.Reference;ReferenceIdentity[at]=references[p.Reference].Identity;motionKnown[at]=true;
            }
            MotionCompensation.Predict(Picture,references[p.Reference].Picture,mx*16+p.X,my*16+p.Y,p.Width,p.Height,vx,vy,weights[p.Reference]);
        }
        private void DecodeSkip(int mb,PictureParameterSet pps,int qp,bool bSlice)
        {
            int mx=mb%mbWidth,my=mb/mbWidth,x=mx*4,y=my*4;
            if(bSlice){DecodeBMotion(null,mb,0);FinishSkip(mb,pps,qp);return;}
            var a=MotionAt(x-1,y);var b=MotionAt(x,y-1);
            bool zero=!a.Available||!b.Available||(a.Reference==0&&a.X==0&&a.Y==0)||(b.Reference==0&&b.X==0&&b.Y==0);
            var prediction=zero?new Candidate():PredictMotion(x,y,4,0,0,0);
            SetMotion(mx,my,new Partition {Width=16,Height=16,Reference=0},prediction.X,prediction.Y);
            FinishSkip(mb,pps,qp);
        }
        private void FinishSkip(int mb,PictureParameterSet pps,int qp)
        {
            int mx=mb%mbWidth,my=mb/mbWidth;
            SetModes(mx,my,2);for(int i=0;i<16;i++)ready[LumaIndex(mx,my,i)]=true;
            QpY[mb]=qp;QpCb[mb]=ChromaQp(qp,pps.ChromaQpIndexOffset);QpCr[mb]=ChromaQp(qp,pps.SecondChromaQpIndexOffset);
            Picture.InterCount++;Picture.SkippedCount++;
        }
        private void DecodeMotion(RbspBitReader bits,int mb,int macroblockType)
        {
            int groups=macroblockType==0?1:macroblockType<3?2:4;
            var subTypes=new int[groups];var refs=new int[groups];
            if(macroblockType>=3)for(int i=0;i<4;i++)subTypes[i]=UE(bits,3,"sub_mb_type");
            if(references.Count>1&&macroblockType!=4)
                for(int i=0;i<groups;i++)refs[i]=references.Count==2?1-(int)bits.ReadBits(1):UE(bits,references.Count-1,"ref_idx_l0");
            var parts=new List<Partition>(16);
            for(int group=0;group<groups;group++)
            {
                if(macroblockType==0)parts.Add(new Partition {Width=16,Height=16,Reference=refs[group],Group=group});
                else if(macroblockType==1)parts.Add(new Partition {Y=group*8,Width=16,Height=8,Reference=refs[group],Group=group});
                else if(macroblockType==2)parts.Add(new Partition {X=group*8,Width=8,Height=16,Reference=refs[group],Group=group});
                else
                {
                    int type=subTypes[group],w=type==2||type==3?4:8,h=type==1||type==3?4:8;
                    for(int y=0;y<8;y+=h)for(int x=0;x<8;x+=w)
                        parts.Add(new Partition {X=group%2*8+x,Y=group/2*8+y,Width=w,Height=h,Reference=refs[group],Group=group});
                }
            }
            int mx=mb%mbWidth,my=mb/mbWidth;
            foreach(var part in parts)
            {
                var prediction=PredictMotion(mx*4+part.X/4,my*4+part.Y/4,part.Width/4,part.Reference,macroblockType,part.Group);
                int dx=bits.ReadSignedExpGolomb(),dy=bits.ReadSignedExpGolomb();
                if(dx < -32768||dx>32767||dy < -32768||dy>32767)throw new InvalidDataException("Motion-vector difference exceeds the supported range.");
                int vx=unchecked((short)(prediction.X+dx)),vy=unchecked((short)(prediction.Y+dy));
                SetMotion(mx,my,part,vx,vy);
            }
        }
        private void Predict4(int at, int x, int y)
        {
            var top = new int[8]; var left = new int[4];
            bool hasTop = PixelAvailable(x, y - 1), hasLeft = PixelAvailable(x - 1, y), hasCorner = PixelAvailable(x - 1, y - 1);
            for (int i = 0; i < 8; i++) top[i] = hasTop && PixelAvailable(x + i, y - 1) ? Picture.Y[(y - 1) * Picture.Stride + x + i] : i >= 4 ? top[3] : 128;
            for (int i = 0; i < 4; i++) left[i] = hasLeft ? Picture.Y[(y + i) * Picture.Stride + x - 1] : 128;
            int corner = hasCorner ? Picture.Y[(y - 1) * Picture.Stride + x - 1] : 128;
            IntraPrediction.Luma4x4(Picture.Y, Picture.Stride, x, y, modes[at], top, left, corner, hasTop, hasLeft, hasCorner);
        }
        private bool PixelAvailable(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Picture.Stride || y >= Picture.CodedHeight) return false;
            int mb=(y/16)*mbWidth+x/16;
            return SliceMap[mb] == sliceId && (!constrainedIntra||IsIntra[mb]) && ready[(y / 4) * blockWidth + x / 4];
        }
        private bool Known(int bx, int by)
        {
            return bx >= 0 && by >= 0 && bx < blockWidth && by < mbHeight * 4 && SliceMap[(by / 4) * mbWidth + bx / 4] == sliceId &&
                (!constrainedIntra||IsIntra[(by/4)*mbWidth+bx/4]) && modeKnown[by * blockWidth + bx];
        }
        private bool AvailableMb(int x, int y) { return x >= 0 && y >= 0 && x < mbWidth && y < mbHeight && SliceMap[y * mbWidth + x] == sliceId && complete[y * mbWidth + x] && (!constrainedIntra||IsIntra[y*mbWidth+x]); }
        private int Nc(int[] counts, int x, int y, int blocksPerMb)
        {
            int width = mbWidth * blocksPerMb;
            bool left = x > 0 && SliceMap[(y / blocksPerMb) * mbWidth + (x - 1) / blocksPerMb] == sliceId;
            bool top = y > 0 && SliceMap[((y - 1) / blocksPerMb) * mbWidth + x / blocksPerMb] == sliceId;
            int a = left ? counts[y * width + x - 1] : 0, b = top ? counts[(y - 1) * width + x] : 0;
            return left && top ? (a + b + 1) >> 1 : a + b;
        }
        private void SetModes(int mx, int my, int mode) { for (int i = 0; i < 16; i++) { int at = LumaIndex(mx, my, i); modes[at] = mode; modeKnown[at] = true; } }
        private int LumaIndex(int mx, int my, int i) { return (my * 4 + (i / 8) * 2 + (i / 2) % 2) * blockWidth + mx * 4 + (i / 4 % 2) * 2 + i % 2; }
        private int ChromaIndex(int mx, int my, int i) { return (my * 2 + i / 2) * (mbWidth * 2) + mx * 2 + i % 2; }
        internal static int ChromaQp(int qp, int offset)
        {
            int value = Math.Max(0, Math.Min(51, qp + offset));
            int[] table = {29,30,31,32,32,33,34,34,35,35,36,36,37,37,37,38,38,38,39,39,39,39};
            return value < 30 ? value : table[value - 30];
        }
        private static int UE(RbspBitReader b, int maximum, string name) { uint value = b.ReadUnsignedExpGolomb(); if (value > maximum) throw new InvalidDataException(name + " is out of range."); return (int)value; }
        private static bool HasFlag(SyntaxStructure syntax, string name) { return Get(syntax, name) != 0; }
        private static int Get(SyntaxStructure syntax, string name)
        {
            foreach (var field in syntax.Elements) if (field.Name == name) return int.Parse(field.Value, System.Globalization.CultureInfo.InvariantCulture);
            return 0;
        }
    }
}

