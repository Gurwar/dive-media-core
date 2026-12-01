using System;
using System.Collections.Generic;
using System.IO;

namespace Media.Avc
{
    internal sealed class DecodedPictureBuffer
    {
        private readonly List<ReferencePicture> pictures = new List<ReferencePicture>();
        private int identity;
        private int maxLongTermIndex = -1;
        internal int Count { get { return pictures.Count; } }
        internal void Clear() { pictures.Clear(); maxLongTermIndex = -1; }

        internal IReadOnlyList<ReferencePicture> List0(SliceHeader header, SequenceParameterSet sps, int order=0) { return List(header,sps,order,0); }
        internal IReadOnlyList<ReferencePicture> List1(SliceHeader header, SequenceParameterSet sps, int order) { return List(header,sps,order,1); }
        private IReadOnlyList<ReferencePicture> List(SliceHeader header, SequenceParameterSet sps, int order, int list)
        {
            int current = (int)header.FrameNum, maximum = 1 << sps.Log2MaxFrameNum;
            var result = new List<ReferencePicture>(pictures);
            result.Sort((a,b) => a.LongTermFrameIndex.HasValue ? b.LongTermFrameIndex.HasValue ? a.LongTermFrameIndex.Value.CompareTo(b.LongTermFrameIndex.Value) : 1 :
                b.LongTermFrameIndex.HasValue ? -1 : b.PicNum(current, maximum).CompareTo(a.PicNum(current, maximum)));
            if(header.SliceType%5==1)
            {
                result.Sort((a,b)=>CompareB(a,b,order,list));
                if(list==1&&result.Count>1)
                {
                    var zero=new List<ReferencePicture>(pictures);zero.Sort((a,b)=>CompareB(a,b,order,0));
                    bool same=true;for(int i=0;i<zero.Count;i++)if(zero[i]!=result[i])same=false;
                    if(same){var first=result[0];result[0]=result[1];result[1]=first;}
                }
            }
            if (SyntaxValues.Get(header,"ref_pic_list_modification_flag_l"+list) != 0)
            {
                int predicted = current, insertion = 0;
                for (int i = 0; i < 64; i++)
                {
                    string prefix = "ref_pic_list_modification_l"+list+"[" + i + "].";
                    int operation = SyntaxValues.Get(header,prefix+"modification_of_pic_nums_idc",3);
                    if (operation == 3) break;
                    ReferencePicture selected;
                    if (operation == 0 || operation == 1)
                    {
                        int difference = checked(SyntaxValues.Get(header,prefix+"abs_diff_pic_num_minus1") + 1);
                        if (difference > maximum) throw new InvalidDataException("Reference-list difference exceeds MaxPicNum.");
                        predicted = (predicted + (operation == 0 ? -difference : difference) + maximum) % maximum;
                        int picNum = predicted > current ? predicted - maximum : predicted;
                        selected = pictures.Find(p => !p.LongTermFrameIndex.HasValue && p.PicNum(current,maximum) == picNum);
                    }
                    else if (operation == 2)
                    {
                        int index = SyntaxValues.Get(header,prefix+"long_term_pic_num");
                        selected = pictures.Find(p => p.LongTermFrameIndex == index);
                    }
                    else throw new InvalidDataException("Invalid reference-list operation.");
                    if (selected == null) throw new InvalidDataException("Reference-list modification selects a missing reference picture.");
                    if (insertion > result.Count) throw new InvalidDataException("Invalid reference-list insertion index.");
                    result.Insert(insertion++,selected);
                    for (int j = result.Count - 1; j >= insertion; j--) if (result[j] == selected) result.RemoveAt(j);
                }
            }
            uint active=list==0?header.NumRefIdxL0Active:header.NumRefIdxL1Active;
            if (active > result.Count) throw new InvalidDataException("Not enough decoded reference pictures for this inter slice.");
            return result.GetRange(0,(int)active).AsReadOnly();
        }

        private static int CompareB(ReferencePicture a,ReferencePicture b,int order,int list)
        {
            if(a.LongTermFrameIndex.HasValue)return b.LongTermFrameIndex.HasValue?a.LongTermFrameIndex.Value.CompareTo(b.LongTermFrameIndex.Value):1;
            if(b.LongTermFrameIndex.HasValue)return -1;
            int x=a.Picture.PictureOrderCount,y=b.Picture.PictureOrderCount;
            bool ax=x<order,bx=y<order;
            if(ax!=bx)return ax?(list==0?-1:1):(list==0?1:-1);
            return ax?y.CompareTo(x):x.CompareTo(y);
        }

        internal bool Store(DecodedPicture picture, SliceHeader header, SequenceParameterSet sps, bool reference)
        {
            if (!reference) return false;
            int capacity = (int)sps.MaxNumRefFrames;
            if (capacity <= 0) throw new InvalidDataException("A reference picture requires max_num_ref_frames greater than zero.");
            int current = (int)header.FrameNum, maximum = 1 << sps.Log2MaxFrameNum;
            int? currentLong = null; bool reset = false;
            if (header.IsIdr)
            {
                Clear();
                if (SyntaxValues.Get(header,"long_term_reference_flag") != 0) { currentLong = 0; maxLongTermIndex = 0; }
            }
            else if (SyntaxValues.Get(header,"adaptive_ref_pic_marking_mode_flag") != 0)
            {
                for (int i = 0; i < 64; i++)
                {
                    string name = "dec_ref_pic_marking["+i+"].";
                    int operation = SyntaxValues.Get(header,name+"memory_management_control_operation");
                    if (operation == 0) break;
                    ReferencePicture target = null;
                    if (operation == 1 || operation == 3)
                    {
                        int difference = checked(SyntaxValues.Get(header,name+"difference_of_pic_nums_minus1") + 1);
                        if (difference > maximum) throw new InvalidDataException("Reference marking difference exceeds MaxPicNum.");
                        int number = current - difference;
                        target = pictures.Find(p => !p.LongTermFrameIndex.HasValue && p.PicNum(current,maximum) == number);
                        if (target == null) throw new InvalidDataException("Reference marking selects a missing short-term picture.");
                    }
                    if (operation == 1) pictures.Remove(target);
                    else if (operation == 2)
                    {
                        int number = SyntaxValues.Get(header,name+"long_term_pic_num");
                        if (pictures.RemoveAll(p=>p.LongTermFrameIndex == number) == 0) throw new InvalidDataException("Reference marking selects a missing long-term picture.");
                    }
                    else if (operation == 3 || operation == 6)
                    {
                        int index = SyntaxValues.Get(header,name+"long_term_frame_idx");
                        if (index > maxLongTermIndex) throw new InvalidDataException("Long-term reference index exceeds MaxLongTermFrameIdx.");
                        pictures.RemoveAll(p=>p != target && p.LongTermFrameIndex == index);
                        if (operation == 3) target.LongTermFrameIndex = index; else currentLong = index;
                    }
                    else if (operation == 4)
                    {
                        int plusOne = SyntaxValues.Get(header,name+"max_long_term_frame_idx_plus1");
                        if (plusOne > capacity) throw new InvalidDataException("Long-term reference limit exceeds decoded picture capacity.");
                        maxLongTermIndex = plusOne - 1;
                        pictures.RemoveAll(p=>p.LongTermFrameIndex.HasValue && p.LongTermFrameIndex.Value > maxLongTermIndex);
                    }
                    else if (operation == 5) { Clear(); currentLong=null; current = 0; reset = true; }
                    else if (operation != 1) throw new InvalidDataException("Invalid reference-picture marking operation.");
                }
            }
            else if (pictures.Count >= capacity)
            {
                ReferencePicture oldest = null;
                foreach (var p in pictures)
                    if (!p.LongTermFrameIndex.HasValue && (oldest == null || p.PicNum(current,maximum) < oldest.PicNum(current,maximum))) oldest = p;
                if (oldest == null) throw new InvalidDataException("Sliding-window marking has no short-term picture to evict.");
                pictures.Remove(oldest);
            }
            if (pictures.Count >= capacity) throw new InvalidDataException("Reference marking exceeds max_num_ref_frames.");
            pictures.Add(new ReferencePicture {Picture=picture,FrameNum=current,LongTermFrameIndex=currentLong,Identity=++identity});
            return reset;
        }
    }
}
