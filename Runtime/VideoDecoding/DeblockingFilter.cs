using System;
using System.Threading;

namespace Media.Avc
{
    internal static class DeblockingFilter
    {
        // H.264 Tables 8-16 / 8-17. Intra and inter boundary strengths are derived per 4x4 edge.

        private static readonly int[] Alpha = {0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,4,4,5,6,7,8,9,10,12,13,15,17,20,22,25,28,32,36,40,45,50,56,63,71,80,90,101,113,127,144,162,182,203,226,255,255};
        private static readonly int[] Beta = {0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,2,2,2,3,3,3,3,4,4,4,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13,14,14,15,15,16,16,17,17,18,18};
        private static readonly int[] Tc3 = {0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,2,2,2,2,3,3,3,4,4,4,5,6,6,7,8,9,10,11,13,14,16,18,20,23,25};
        private static readonly int[] Tc1 = {0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,2,2,2,2,3,3,3,4,4,4,5,6,6,7,8,9,10,11,13};
        private static readonly int[] Tc2 = {0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1,1,1,2,2,2,2,3,3,3,4,4,5,5,6,7,8,8,10,11,12,13,15,17};
        internal static void Apply(MacroblockDecoder state, int width, int height, CancellationToken cancellation)
        {
            var frame=state.Picture;int blockWidth=width*4;
            for(int mb=0;mb<width*height;mb++)
            {
                cancellation.ThrowIfCancellationRequested();if(state.DisableFilter[mb]==1)continue;
                int mx=mb%width,my=mb/width;
                for(int direction=0;direction<2;direction++)for(int edge=0;edge<16;edge+=4)
                {
                    bool external=edge==0;
                    if(external&&(direction==0?mx==0:my==0))continue;
                    int neighbour=external?mb-(direction==0?1:width):mb;
                    if(external&&state.DisableFilter[mb]==2&&state.SliceMap[mb]!=state.SliceMap[neighbour])continue;
                    for(int segment=0;segment<4;segment++)
                    {
                        int qBlock=direction==0?(my*4+segment)*blockWidth+mx*4+edge/4:(my*4+edge/4)*blockWidth+mx*4+segment;
                        int pBlock=qBlock-(direction==0?1:blockWidth);
                        int strength;
                        if(state.IsIntra[mb]||state.IsIntra[neighbour])strength=external?4:3;
                        else if(state.LumaCounts[qBlock]!=0||state.LumaCounts[pBlock]!=0)strength=2;
                        else if(MotionBoundary(state,pBlock,qBlock))strength=1;
                        else strength=0;
                        if(strength==0)continue;
                        for(int plane=0;plane<3;plane++)
                        {
                            bool chroma=plane!=0;if(chroma&&edge%8!=0)continue;
                            var data=plane==0?frame.Y:plane==1?frame.Cb:frame.Cr;
                            int stride=chroma?frame.Stride/2:frame.Stride,size=chroma?8:16,e=chroma?edge/2:edge;
                            var qps=plane==0?state.QpY:plane==1?state.QpCb:state.QpCr;
                            int qp=(qps[mb]+qps[neighbour]+1)>>1;
                            int indexA=Clip(qp+state.AlphaOffset[mb],0,51),indexB=Clip(qp+state.BetaOffset[mb],0,51);
                            int alpha=Alpha[indexA],beta=Beta[indexB];if(alpha==0||beta==0)continue;
                            int x=mx*size+(direction==0?e:0),y=my*size+(direction==1?e:0);
                            int step=direction==0?1:stride,along=direction==0?stride:1,length=chroma?2:4;
                            int origin=y*stride+x+segment*length*along;
                            int tc=strength==1?Tc1[indexA]:strength==2?Tc2[indexA]:Tc3[indexA];
                            for(int i=0;i<length;i++)Filter(data,origin+i*along,step,alpha,beta,tc,strength==4,chroma);
                        }
                    }
                }
            }
        }
        private static bool MotionBoundary(MacroblockDecoder s,int p,int q)
        {
            int p0=s.ReferenceIdentity[p],p1=s.ReferenceIdentity1[p],q0=s.ReferenceIdentity[q],q1=s.ReferenceIdentity1[q];
            bool same=p0==q0&&p1==q1,swapped=p0==q1&&p1==q0;
            if(!same&&!swapped)return true;
            bool direct=Different(s.MotionX[p],s.MotionY[p],s.MotionX[q],s.MotionY[q])||Different(s.MotionX1[p],s.MotionY1[p],s.MotionX1[q],s.MotionY1[q]);
            bool cross=Different(s.MotionX[p],s.MotionY[p],s.MotionX1[q],s.MotionY1[q])||Different(s.MotionX1[p],s.MotionY1[p],s.MotionX[q],s.MotionY[q]);
            return same&&swapped?direct&&cross:same?direct:cross;
        }
        private static bool Different(int ax,int ay,int bx,int by){return Math.Abs(ax-bx)>=4||Math.Abs(ay-by)>=4;}
        private static void Filter(byte[] data, int q, int step, int alpha, int beta, int tc0, bool strong, bool chroma)
        {
            int p0 = data[q - step], p1 = data[q - 2 * step], p2 = data[q - 3 * step];
            int q0 = data[q], q1 = data[q + step], q2 = data[q + 2 * step];
            if (Math.Abs(p0 - q0) >= alpha || Math.Abs(p1 - p0) >= beta || Math.Abs(q1 - q0) >= beta) return;
            if (strong)
            {
                bool small = !chroma && Math.Abs(p0 - q0) < (alpha / 4 + 2);
                if (small && Math.Abs(p2 - p0) < beta)
                {
                    int p3 = data[q - 4 * step];
                    data[q - step] = (byte)((p2 + 2 * p1 + 2 * p0 + 2 * q0 + q1 + 4) >> 3);
                    data[q - 2 * step] = (byte)((p2 + p1 + p0 + q0 + 2) >> 2);
                    data[q - 3 * step] = (byte)((2 * p3 + 3 * p2 + p1 + p0 + q0 + 4) >> 3);
                }
                else data[q - step] = (byte)((2 * p1 + p0 + q1 + 2) >> 2);
                if (small && Math.Abs(q2 - q0) < beta)
                {
                    int q3 = data[q + 3 * step];
                    data[q] = (byte)((q2 + 2 * q1 + 2 * q0 + 2 * p0 + p1 + 4) >> 3);
                    data[q + step] = (byte)((q2 + q1 + q0 + p0 + 2) >> 2);
                    data[q + 2 * step] = (byte)((2 * q3 + 3 * q2 + q1 + q0 + p0 + 4) >> 3);
                }
                else data[q] = (byte)((2 * q1 + q0 + p1 + 2) >> 2);
                return;
            }
            bool ap = Math.Abs(p2 - p0) < beta, aq = Math.Abs(q2 - q0) < beta;
            int tc = tc0 + (chroma ? 1 : (ap ? 1 : 0) + (aq ? 1 : 0));
            int delta = Clip(((q0 - p0) * 4 + p1 - q1 + 4) >> 3, -tc, tc);
            data[q - step] = (byte)Clip(p0 + delta, 0, 255); data[q] = (byte)Clip(q0 - delta, 0, 255);
            if (!chroma)
            {
                int average = (p0 + q0 + 1) >> 1;
                if (ap) data[q - 2 * step] = (byte)(p1 + Clip((p2 + average - 2 * p1) >> 1, -tc0, tc0));
                if (aq) data[q + step] = (byte)(q1 + Clip((q2 + average - 2 * q1) >> 1, -tc0, tc0));
            }
        }
        private static int Clip(int value, int low, int high) { return Math.Max(low, Math.Min(high, value)); }
    }
}
