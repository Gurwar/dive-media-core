using System.Collections.Generic;

namespace Media.Avc
{
    public sealed class AVCDecoderConfigurationRecord
    {
        public byte Profile { get; internal set; }
        public byte Compatibility { get; internal set; }
        public byte Level { get; internal set; }
        public int NalLengthSize { get; internal set; }
        public List<byte[]> SequenceParameterSets { get; private set; } = new List<byte[]>();
        public List<byte[]> PictureParameterSets { get; private set; } = new List<byte[]>();
    }
}
