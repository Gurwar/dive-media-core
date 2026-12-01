using System;
using System.Collections.Generic;
using System.IO;
using Media.IsoBmff;

namespace Media.Video
{
    /// <summary>MP4 presentation order mapped to decode-order sample indices, including signed composition offsets.</summary>
    public sealed class SampleTimeline
    {
        private readonly IReadOnlyList<Sample> samples;
        private readonly uint timescale;
        private readonly int[] order,rank;
        internal int[] PresentationOrder {get{return order;}}
        public double StartSeconds {get;private set;}
        public double EndSeconds {get;private set;}
        public double DurationSeconds {get{return EndSeconds-StartSeconds;}}
        public SampleTimeline(Track track)
        {
            if(track==null||track.Samples==null||track.Samples.Count==0||track.Timescale==0)throw new ArgumentException("A nonempty indexed track with a media timescale is required.");
            samples=track.Samples;timescale=track.Timescale;
            order=new int[samples.Count];rank=new int[samples.Count];for(int i=0;i<order.Length;i++)order[i]=i;
            Array.Sort(order,(a,b)=>{int comparison=samples[a].CompositionTime.CompareTo(samples[b].CompositionTime);return comparison==0?a.CompareTo(b):comparison;});
            for(int i=0;i<order.Length;i++)rank[order[i]]=i;
            StartSeconds=samples[order[0]].CompositionTime/(double)timescale;
            EndSeconds=StartSeconds;foreach(var sample in samples)EndSeconds=Math.Max(EndSeconds,(sample.CompositionTime+(double)sample.Duration)/timescale);
            if(EndSeconds<=StartSeconds)throw new InvalidDataException("Track has no positive playback duration.");
        }
        public int FindSample(double mediaSeconds)
        {
            if(double.IsNaN(mediaSeconds)||double.IsInfinity(mediaSeconds))throw new ArgumentOutOfRangeException(nameof(mediaSeconds));
            int low=0,high=samples.Count-1;
            while(low<high)
            {
                int mid=low+(high-low+1)/2;
                if(samples[order[mid]].CompositionTime/(double)timescale<=mediaSeconds)low=mid;else high=mid-1;
            }
            return order[low];
        }
        public int NextSample(int sampleIndex){if(sampleIndex<0||sampleIndex>=rank.Length)throw new ArgumentOutOfRangeException(nameof(sampleIndex));return order[Math.Min(rank[sampleIndex]+1,order.Length-1)];}
        public bool IsLast(int sampleIndex){return sampleIndex>=0&&sampleIndex<rank.Length&&rank[sampleIndex]==order.Length-1;}
    }
}
