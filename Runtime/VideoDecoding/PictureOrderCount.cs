using System;
using System.IO;

namespace Media.Avc
{
    /// <summary>H.264 8.2.1, progressive picture order counts, independent of MP4 timestamps.</summary>
    internal sealed class PictureOrderCount
    {
        private int previousLsb, previousMsb, previousFrame, previousOffset;
        private int lastTop,lastOrder;
        internal int Decode(SliceHeader h, SequenceParameterSet s, bool reference)
        {
            int offset = h.IsIdr ? 0 : previousFrame > h.FrameNum ? checked(previousOffset + (1 << s.Log2MaxFrameNum)) : previousOffset;
            int top, bottom;
            if (s.PicOrderCntType == 0)
            {
                int maximum = 1 << s.Log2MaxPicOrderCntLsb, lsb = (int)(h.PicOrderCntLsb ?? 0);
                int lastLsb = h.IsIdr ? 0 : previousLsb, lastMsb = h.IsIdr ? 0 : previousMsb;
                int msb = lsb < lastLsb && lastLsb-lsb >= maximum/2 ? checked(lastMsb+maximum) :
                    lsb > lastLsb && lsb-lastLsb > maximum/2 ? checked(lastMsb-maximum) : lastMsb;
                top=checked(msb+lsb);bottom=checked(top+(h.DeltaPicOrderCntBottom??0));
                if(reference){previousLsb=lsb;previousMsb=msb;}
            }
            else if(s.PicOrderCntType == 1)
            {
                int cycle=SyntaxValues.Get(s,"num_ref_frames_in_pic_order_cnt_cycle"), absolute=cycle==0?0:checked(offset+(int)h.FrameNum);
                if(!reference&&absolute>0)absolute--;
                long expected=0,sum=0;
                for(int i=0;i<cycle;i++)sum+=SyntaxValues.Get(s,"offset_for_ref_frame["+i+"]");
                if(absolute>0){expected=(absolute-1)/cycle*sum;for(int i=0;i<=(absolute-1)%cycle;i++)expected+=SyntaxValues.Get(s,"offset_for_ref_frame["+i+"]");}
                if(!reference)expected+=SyntaxValues.Get(s,"offset_for_non_ref_pic");
                top=checked((int)expected+(h.DeltaPicOrderCnt0??0));
                bottom=checked(top+SyntaxValues.Get(s,"offset_for_top_to_bottom_field")+(h.DeltaPicOrderCnt1??0));
            }
            else top=bottom=h.IsIdr?0:checked(2*(offset+(int)h.FrameNum)-(reference?0:1));
            previousFrame=(int)h.FrameNum;previousOffset=offset;
            lastTop=top;lastOrder=Math.Min(top,bottom);return lastOrder;
        }
        internal void ResetAfterMarking() { previousFrame=previousOffset=previousMsb=0;previousLsb=lastTop-lastOrder; }
    }
}
