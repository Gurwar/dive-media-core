using Media.Avc;

namespace Media.Video
{
    public sealed class PlaybackFrame
    {
        public DecodedVideoFrame Frame {get;internal set;}
        /// <summary>Bottom-up RGBA8 pixels, ready for a Unity texture upload.</summary>
        public byte[] Rgba {get;internal set;}
        public double DecodeSeconds {get;internal set;}
    }
}
