using System;

namespace Media.Avc
{
    public static class MotionCompensation
    {
        internal static void Bidirectional(DecodedPicture destination,DecodedPicture a,DecodedPicture b,int x,int y,int ax,int ay,int bx,int by,PredictionWeight wa,PredictionWeight wb)
        {
            for(int plane=0;plane<3;plane++)
            {
                bool c=plane!=0;int stride=c?destination.Stride/2:destination.Stride,px=c?x/2:x,py=c?y/2:y,size=c?2:4;
                byte[] target=plane==0?destination.Y:plane==1?destination.Cb:destination.Cr;
                byte[] p=plane==0?a.Y:plane==1?a.Cb:a.Cr,q=plane==0?b.Y:plane==1?b.Cb:b.Cr;
                int ps=c?a.Stride/2:a.Stride,qs=c?b.Stride/2:b.Stride,ph=c?a.CodedHeight/2:a.CodedHeight,qh=c?b.CodedHeight/2:b.CodedHeight;
                int denom=c?wa.ChromaDenom:wa.LumaDenom,w0=plane==0?wa.LumaWeight:plane==1?wa.CbWeight:wa.CrWeight,w1=plane==0?wb.LumaWeight:plane==1?wb.CbWeight:wb.CrWeight;
                int o0=plane==0?wa.LumaOffset:plane==1?wa.CbOffset:wa.CrOffset,o1=plane==0?wb.LumaOffset:plane==1?wb.CbOffset:wb.CrOffset;
                for(int row=0;row<size;row++)for(int col=0;col<size;col++)
                {
                    int u=c?Chroma(p,ps,ph,(px+col)*8+ax,(py+row)*8+ay):Luma(p,ps,ph,(px+col)*4+ax,(py+row)*4+ay);
                    int v=c?Chroma(q,qs,qh,(px+col)*8+bx,(py+row)*8+by):Luma(q,qs,qh,(px+col)*4+bx,(py+row)*4+by);
                    target[(py+row)*stride+px+col]=(byte)Clip(((w0*u+w1*v+(1<<denom))>>(denom+1))+((o0+o1+1)>>1));
                }
            }
        }
        internal static void Predict(DecodedPicture destination, DecodedPicture reference, int x, int y, int width, int height, int motionX, int motionY, PredictionWeight weight)
        {
            for (int plane = 0; plane < 3; plane++)
            {
                bool chroma = plane != 0;
                byte[] target = plane == 0 ? destination.Y : plane == 1 ? destination.Cb : destination.Cr;
                byte[] source = plane == 0 ? reference.Y : plane == 1 ? reference.Cb : reference.Cr;
                int stride = chroma ? destination.Stride / 2 : destination.Stride;
                int referenceStride = chroma ? reference.Stride / 2 : reference.Stride;
                int referenceHeight = chroma ? reference.CodedHeight / 2 : reference.CodedHeight;
                int px = chroma ? x/2 : x, py = chroma ? y/2 : y, w = chroma ? width/2 : width, h = chroma ? height/2 : height;
                int denominator = chroma ? weight.ChromaDenom : weight.LumaDenom;
                int factor = plane == 0 ? weight.LumaWeight : plane == 1 ? weight.CbWeight : weight.CrWeight;
                int offset = plane == 0 ? weight.LumaOffset : plane == 1 ? weight.CbOffset : weight.CrOffset;
                bool identity = factor == (1 << denominator) && offset == 0;
                int fractionBits = chroma ? 3 : 2;
                int sx = px + (motionX >> fractionBits), sy = py + (motionY >> fractionBits);
                bool integer = (motionX & ((1<<fractionBits)-1)) == 0 && (motionY & ((1<<fractionBits)-1)) == 0;
                if (integer && identity && sx >= 0 && sy >= 0 && sx+w <= referenceStride && sy+h <= referenceHeight)
                {
                    for (int row=0;row<h;row++) Buffer.BlockCopy(source,(sy+row)*referenceStride+sx,target,(py+row)*stride+px,w);
                    continue;
                }
                for (int row = 0; row < h; row++) for (int col = 0; col < w; col++)
                {
                    int value = chroma ? Chroma(source,referenceStride,referenceHeight,(px+col)*8+motionX,(py+row)*8+motionY) :
                        Luma(source,referenceStride,referenceHeight,(px+col)*4+motionX,(py+row)*4+motionY);
                    if (!identity) value = Clip(((factor*value+(denominator == 0 ? 0 : 1<<(denominator-1))) >> denominator)+offset);
                    target[(py+row)*stride+px+col]=(byte)value;
                }
            }
        }
        public static int Luma(byte[] pixels, int stride, int height, int quarterX, int quarterY)
        {
            int x=quarterX>>2,y=quarterY>>2,fx=quarterX&3,fy=quarterY&3;
            if(fx==0 && fy==0)return At(pixels,stride,height,x,y);
            if(fy==0)
            {
                int h=Horizontal(pixels,stride,height,x,y);
                return fx==2?h:(h+At(pixels,stride,height,x+(fx==3?1:0),y)+1)>>1;
            }
            if(fx==0)
            {
                int v=Vertical(pixels,stride,height,x,y);
                return fy==2?v:(v+At(pixels,stride,height,x,y+(fy==3?1:0))+1)>>1;
            }
            if(fx==2 || fy==2)
            {
                int diagonal=Diagonal(pixels,stride,height,x,y);
                if(fx==2 && fy==2)return diagonal;
                int side=fx==2?Horizontal(pixels,stride,height,x,y+(fy==3?1:0)):Vertical(pixels,stride,height,x+(fx==3?1:0),y);
                return (diagonal+side+1)>>1;
            }
            return (Horizontal(pixels,stride,height,x,y+(fy==3?1:0))+Vertical(pixels,stride,height,x+(fx==3?1:0),y)+1)>>1;
        }
        public static int Chroma(byte[] pixels,int stride,int height,int eighthX,int eighthY)
        {
            int x=eighthX>>3,y=eighthY>>3,fx=eighthX&7,fy=eighthY&7;
            return ((8-fx)*(8-fy)*At(pixels,stride,height,x,y)+fx*(8-fy)*At(pixels,stride,height,x+1,y)+
                (8-fx)*fy*At(pixels,stride,height,x,y+1)+fx*fy*At(pixels,stride,height,x+1,y+1)+32)>>6;
        }
        private static int HorizontalRaw(byte[] p,int s,int h,int x,int y)
        {
            return At(p,s,h,x-2,y)-5*At(p,s,h,x-1,y)+20*At(p,s,h,x,y)+20*At(p,s,h,x+1,y)-5*At(p,s,h,x+2,y)+At(p,s,h,x+3,y);
        }
        private static int Horizontal(byte[] p,int s,int h,int x,int y) {return Clip((HorizontalRaw(p,s,h,x,y)+16)>>5);}
        private static int Vertical(byte[] p,int s,int h,int x,int y)
        {
            return Clip((At(p,s,h,x,y-2)-5*At(p,s,h,x,y-1)+20*At(p,s,h,x,y)+20*At(p,s,h,x,y+1)-5*At(p,s,h,x,y+2)+At(p,s,h,x,y+3)+16)>>5);
        }
        private static int Diagonal(byte[] p,int s,int h,int x,int y)
        {
            return Clip((HorizontalRaw(p,s,h,x,y-2)-5*HorizontalRaw(p,s,h,x,y-1)+20*HorizontalRaw(p,s,h,x,y)+20*HorizontalRaw(p,s,h,x,y+1)-5*HorizontalRaw(p,s,h,x,y+2)+HorizontalRaw(p,s,h,x,y+3)+512)>>10);
        }
        private static int At(byte[] p,int s,int h,int x,int y) {return p[Math.Max(0,Math.Min(h-1,y))*s+Math.Max(0,Math.Min(s-1,x))];}
        private static int Clip(int value){return Math.Max(0,Math.Min(255,value));}
    }
}
