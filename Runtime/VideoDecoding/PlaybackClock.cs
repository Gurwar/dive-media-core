using System;

namespace Media.Video
{
    /// <summary>Presentation clock driven by a caller-supplied monotonic time, independent of Unity Play mode.</summary>
    public sealed class PlaybackClock
    {
        private double mediaOrigin,wallOrigin;
        public bool IsRunning {get;private set;}
        public void Start(double mediaSeconds,double now){mediaOrigin=mediaSeconds;wallOrigin=now;IsRunning=true;}
        public double Position(double now){return mediaOrigin+(IsRunning?Math.Max(0,now-wallOrigin):0);}
        public void Pause(double now){mediaOrigin=Position(now);IsRunning=false;}
        public void Resume(double now){if(!IsRunning){wallOrigin=now;IsRunning=true;}}
    }
}
