namespace Media.Avc
{
    internal sealed class ReferencePicture
    {
        internal DecodedPicture Picture;
        internal int FrameNum;
        internal int? LongTermFrameIndex;
        internal int Identity;
        internal int PicNum(int current, int maximum) { return FrameNum > current ? FrameNum - maximum : FrameNum; }
    }
}
