using System;
using System.Collections.Generic;
using System.IO;

namespace Media.Avc
{
    internal sealed partial class MacroblockDecoder
    {
        private void RememberReferences(IReadOnlyList<ReferencePicture> list)
        {
            if(list==null)return;
            foreach(var p in list)Picture.MotionReferences[p.Identity]=new ReferenceDescriptor {Order=p.Picture.PictureOrderCount,LongTerm=p.LongTermFrameIndex.HasValue};
        }
        private struct BPartition {internal int X,Y,Width,Height,Group,Mode;internal bool Direct;}
        // H.264 tables 7-14 and 7-18: bit 0 = List0, bit 1 = List1.
        private static readonly int[] BFirst={0,1,2,3,1,1,2,2,1,1,2,2,1,1,2,2,3,3,3,3,3,3};
        private static readonly int[] BSecond={0,1,2,3,1,1,2,2,2,2,1,1,3,3,3,3,1,1,2,2,3,3};
        private static readonly int[] SubMode={0,1,2,3,1,1,2,2,3,3,1,2,3};
        private static readonly int[] SubWidth={8,8,8,8,8,4,8,4,8,4,4,4,4};
        private static readonly int[] SubHeight={8,8,8,8,4,8,4,8,4,8,4,4,4};
        private void DecodeBMotion(RbspBitReader bits,int mb,int type)
        {
            int mx=mb%mbWidth,my=mb/mbWidth;
            var parts=new List<BPartition>(16);int groups=type==22?4:type>=4?2:1;
            var modesB=new int[groups];
            if(type==22)
            {
                for(int g=0;g<4;g++)
                {
                    int t=UE(bits,12,"sub_mb_type"),w=SubWidth[t],h=SubHeight[t];modesB[g]=SubMode[t];
                    for(int y=0;y<8;y+=h)for(int x=0;x<8;x+=w)
                        parts.Add(new BPartition {X=g%2*8+x,Y=g/2*8+y,Width=w,Height=h,Group=g,Mode=SubMode[t],Direct=t==0});
                }
            }
            else for(int g=0;g<groups;g++)
            {
                bool horizontal=type>=4&&(type&1)==0;
                modesB[g]=g==0?BFirst[type]:BSecond[type];
                parts.Add(new BPartition {X=groups==2&&!horizontal?g*8:0,Y=groups==2&&horizontal?g*8:0,
                    Width=groups==2&&!horizontal?8:16,Height=groups==2&&horizontal?8:16,Group=g,Mode=modesB[g],Direct=type==0});
            }
            bool hasDirect=false;
            foreach(var p in parts)if(p.Direct){DeriveDirect(mx,my,p);hasDirect=true;}
            if(hasDirect)Picture.DirectCount++;
            var indices=new[]{new int[groups],new int[groups]};
            for(int list=0;list<2;list++)
            {
                var refs=list==0?references:references1;
                for(int g=0;g<groups;g++)
                    indices[list][g]=(modesB[g]&(1<<list))==0?-1:refs.Count==1?0:refs.Count==2?1-(int)bits.ReadBits(1):UE(bits,refs.Count-1,"ref_idx_l"+list);
            }
            for(int list=0;list<2;list++)foreach(var p in parts)
            {
                if(p.Direct)continue;
                int index=indices[list][p.Group],vx=0,vy=0;
                if(index>=0)
                {
                    int shape=groups==2?(p.Width==16?1:2):0;
                    var prediction=PredictMotion(mx*4+p.X/4,my*4+p.Y/4,p.Width/4,index,shape,p.Group,list);
                    int dx=bits.ReadSignedExpGolomb(),dy=bits.ReadSignedExpGolomb();
                    if(dx < -32768||dx>32767||dy < -32768||dy>32767)throw new InvalidDataException("Motion-vector difference exceeds the supported range.");
                    vx=unchecked((short)(prediction.X+dx));vy=unchecked((short)(prediction.Y+dy));
                }
                SaveBMotion(mx,my,p,list,index,vx,vy);
            }
            // Reconstruct in 4x4 units so direct_8x8_inference_flag=0 retains all collocated vectors.
            for(int y=0;y<4;y++)for(int x=0;x<4;x++)PredictBBlock(mx*4+x,my*4+y);
        }
        private void SaveBMotion(int mx,int my,BPartition p,int list,int index,int vx,int vy)
        {
            var xs=list==0?MotionX:MotionX1;var ys=list==0?MotionY:MotionY1;var ids=list==0?ReferenceIdentity:ReferenceIdentity1;
            var indices=list==0?referenceIndices:referenceIndices1;var known=list==0?motionKnown:motionKnown1;var refs=list==0?references:references1;
            for(int y=0;y<p.Height/4;y++)for(int x=0;x<p.Width/4;x++)
            {
                int at=(my*4+p.Y/4+y)*blockWidth+mx*4+p.X/4+x;
                xs[at]=vx;ys[at]=vy;indices[at]=index;ids[at]=index<0?-1:refs[index].Identity;known[at]=true;
            }
        }
        private void DeriveDirect(int mx,int my,BPartition p)
        {
            var colocated=references1[0];var col=colocated.Picture;
            bool spatial=Get(sliceHeader,"direct_spatial_mv_pred_flag")!=0;
            int r0=-1,r1=-1;Candidate m0=new Candidate(),m1=new Candidate();bool zero=false;
            if(spatial)
            {
                r0=DirectReference(mx,my,0);r1=DirectReference(mx,my,1);zero=r0<0&&r1<0;
                if(zero){r0=r1=0;}
                else
                {
                    if(r0>=0)m0=PredictMotion(mx*4,my*4,4,r0,0,0,0);
                    if(r1>=0)m1=PredictMotion(mx*4,my*4,4,r1,0,0,1);
                }
            }
            bool infer=Get(sequence,"direct_8x8_inference_flag")!=0;
            for(int y=p.Y;y<p.Y+p.Height;y+=4)for(int x=p.X;x<p.X+p.Width;x+=4)
            {
                int cx=infer?(x<8?0:3):x/4,cy=infer?(y<8?0:3):y/4;
                int at=(my*4+cy)*blockWidth+mx*4+cx;
                bool intra=col.IntraMacroblocks==null||col.IntraMacroblocks[my*mbWidth+mx];
                int colList=intra||col.Reference0[at]>=0?0:1;
                int id=intra?-1:(colList==0?col.Reference0:col.Reference1)[at];
                int colIndex=intra?-1:(colList==0?col.ReferenceIndex0:col.ReferenceIndex1)[at];
                int vx=intra?0:(colList==0?col.MotionX0:col.MotionX1)[at],vy=intra?0:(colList==0?col.MotionY0:col.MotionY1)[at];
                ReferenceDescriptor descriptor=default(ReferenceDescriptor);
                if(id>=0&&!col.MotionReferences.TryGetValue(id,out descriptor))throw new InvalidDataException("Collocated reference metadata is missing.");
                int a=r0,b=r1,ax=m0.X,ay=m0.Y,bx=m1.X,by=m1.Y;
                if(spatial)
                {
                    bool colZero=!colocated.LongTermFrameIndex.HasValue&&colIndex==0&&Math.Abs(vx)<=1&&Math.Abs(vy)<=1;
                    if(zero||r0<0||(r0==0&&colZero)){ax=ay=0;}
                    if(zero||r1<0||(r1==0&&colZero)){bx=by=0;}
                }
                else
                {
                    a=0;b=0;
                    if(!intra)
                    {
                        a=-1;for(int i=0;i<references.Count;i++)if(references[i].Identity==id){a=i;break;}
                        if(a<0)throw new InvalidDataException("Temporal direct reference is absent from List0.");
                    }
                    int td=ClipOrder(col.PictureOrderCount-references[a].Picture.PictureOrderCount),tb=ClipOrder(Picture.PictureOrderCount-references[a].Picture.PictureOrderCount);
                    int scale=td==0||references[a].LongTermFrameIndex.HasValue?256:Math.Max(-1024,Math.Min(1023,(tb*((16384+Math.Abs(td/2))/td)+32)>>6));
                    ax=unchecked((short)((scale*vx+128)>>8));ay=unchecked((short)((scale*vy+128)>>8));
                    bx=unchecked((short)(ax-vx));by=unchecked((short)(ay-vy));
                }
                var block=new BPartition {X=x,Y=y,Width=4,Height=4};
                SaveBMotion(mx,my,block,0,a,ax,ay);SaveBMotion(mx,my,block,1,b,bx,by);
            }
        }
        private int DirectReference(int mx,int my,int list)
        {
            var a=MotionAt(mx*4-1,my*4,list);var b=MotionAt(mx*4,my*4-1,list);var c=MotionAt(mx*4+4,my*4-1,list);
            if(!c.Available)c=MotionAt(mx*4-1,my*4-1,list);
            int result=int.MaxValue;if(a.Reference>=0)result=a.Reference;if(b.Reference>=0)result=Math.Min(result,b.Reference);if(c.Reference>=0)result=Math.Min(result,c.Reference);
            return result==int.MaxValue?-1:result;
        }
        private static int ClipOrder(int n){return Math.Max(-128,Math.Min(127,n));}
        private void PredictBBlock(int x,int y)
        {
            int at=y*blockWidth+x,a=referenceIndices[at],b=referenceIndices1[at];
            if(a<0&&b<0)throw new InvalidDataException("B prediction has no reference list.");
            if(a<0||b<0)
            {
                int list=a<0?1:0,index=a<0?b:a;
                MotionCompensation.Predict(Picture,(list==0?references:references1)[index].Picture,x*4,y*4,4,4,
                    (list==0?MotionX:MotionX1)[at],(list==0?MotionY:MotionY1)[at],(list==0?weights:weights1)[index]);return;
            }
            var first=references[a];var second=references1[b];var wa=weights[a];var wb=weights1[b];
            if(biprediction==2)
            {
                int td=ClipOrder(second.Picture.PictureOrderCount-first.Picture.PictureOrderCount),tb=ClipOrder(Picture.PictureOrderCount-first.Picture.PictureOrderCount);
                int scale=td==0?128:Math.Max(-1024,Math.Min(1023,(tb*((16384+Math.Abs(td/2))/td)+32)>>6));
                int w1=scale>>2;
                if(td==0||first.LongTermFrameIndex.HasValue||second.LongTermFrameIndex.HasValue||w1 < -64||w1>128)w1=32;
                wa.LumaDenom=wa.ChromaDenom=wb.LumaDenom=wb.ChromaDenom=5;
                wa.LumaWeight=wa.CbWeight=wa.CrWeight=64-w1;wb.LumaWeight=wb.CbWeight=wb.CrWeight=w1;
            }
            MotionCompensation.Bidirectional(Picture,first.Picture,second.Picture,x*4,y*4,MotionX[at],MotionY[at],MotionX1[at],MotionY1[at],wa,wb);
        }
    }
}
