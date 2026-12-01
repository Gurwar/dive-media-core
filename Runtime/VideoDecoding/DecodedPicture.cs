using System.Collections.Generic;

namespace Media.Avc
{
    /// <summary>Reconstructed 8-bit planar 4:2:0 picture, top row first, including coded padding.</summary>
    public sealed class DecodedPicture
    {
        public byte[] Y { get; internal set; }
        public byte[] Cb { get; internal set; }
        public byte[] Cr { get; internal set; }
        public int Stride { get; internal set; }
        public int CodedHeight { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public int CropLeft { get; internal set; }
        public int CropTop { get; internal set; }
        public int MacroblockCount { get; internal set; }
        public int Intra4x4Count { get; internal set; }
        public int Intra16x16Count { get; internal set; }
        public int PcmCount { get; internal set; }
        public int InterCount { get; internal set; }
        public int SkippedCount { get; internal set; }
        public int SliceCount { get; internal set; }
        public int PictureOrderCount { get; internal set; }
        public string SliceType { get; internal set; }
        public int DirectCount { get; internal set; }
        internal int[] MotionX0, MotionY0, MotionX1, MotionY1, Reference0, Reference1;
        internal int[] ReferenceIndex0,ReferenceIndex1;
        internal bool[] IntraMacroblocks;
        // Snapshot reference descriptors, never whole reference pictures (avoids retaining an unbounded graph).
        internal Dictionary<int, ReferenceDescriptor> MotionReferences;
        internal long StorageBytes {get{return (long)Y.Length+Cb.Length+Cr.Length+(MotionX0==null?0:(long)MotionX0.Length*8*sizeof(int));}}
        public uint MatrixCoefficients { get; internal set; }
        public bool FullRange { get; internal set; }
        public IReadOnlyList<string> Notes { get; internal set; }
    }
    internal struct ReferenceDescriptor { internal int Order; internal bool LongTerm; }
}
