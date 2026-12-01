using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Media.Avc;
using Media.IsoBmff;

namespace Media.Video
{
    /// <summary>Bounded decode-ahead worker with timestamp-ordered output. No Unity objects are accessed on this worker.</summary>
    public sealed class PlaybackSession : IDisposable
    {
        private readonly BlockingCollection<PlaybackFrame> frames;
        private readonly CancellationTokenSource cancellation=new CancellationTokenSource();
        private readonly Task producer;
        private volatile string error;
        private volatile int decodedSample=-1;
        private int disposed;
        public string Error {get{return error;}}
        public int DecodedSampleIndex {get{return decodedSample;}}
        public bool IsComplete {get{return producer.IsCompleted&&frames.Count==0;}}
        public int BufferedFrames {get{return frames.Count;}}
        public Task Completion {get{return producer;}}
        public PlaybackSession(string path,Track track,int firstSample,long expectedLength,long expectedWriteTicks,int capacity=3)
        {
            if(capacity<1||capacity>8)throw new ArgumentOutOfRangeException(nameof(capacity));
            if(track==null||track.Samples==null||firstSample<0||firstSample>=track.Samples.Count)throw new ArgumentException("A valid indexed track and target sample are required.");
            frames=new BlockingCollection<PlaybackFrame>(capacity);var token=cancellation.Token;
            producer=Task.Run(()=>
            {
                try
                {
                    var timeline=new SampleTimeline(track);
                    using(var stream=File.OpenRead(path))
                    {
                        if(stream.Length!=expectedLength||File.GetLastWriteTimeUtc(path).Ticks!=expectedWriteTicks)throw new IOException("Source changed; inspect the MP4 again.");
                        int start=FindIdr(stream,track,firstSample,token);var decoder=new AvcDecoder(track,start,token);
                        int position=Array.IndexOf(timeline.PresentationOrder,firstSample);
                        var reorder=new Dictionary<int,PlaybackFrame>();long bytes=0;
                        for(int i=start;i<track.Samples.Count;i++)
                        {
                            token.ThrowIfCancellationRequested();var watch=System.Diagnostics.Stopwatch.StartNew();
                            var decoded=decoder.DecodeSample(stream,i,token);decodedSample=i;
                            if(track.Samples[i].CompositionTime<track.Samples[firstSample].CompositionTime)continue;
                            watch.Stop();reorder.Add(i,new PlaybackFrame {Frame=decoded,DecodeSeconds=watch.Elapsed.TotalSeconds});
                            bytes+=decoded.Picture.StorageBytes;
                            if(reorder.Count>32||bytes>256L*1024*1024)throw new NotSupportedException("Picture reordering exceeds the 32-picture / 256 MiB playback limit.");
                            while(position<timeline.PresentationOrder.Length&&reorder.TryGetValue(timeline.PresentationOrder[position],out var next))
                            {
                                reorder.Remove(next.Frame.SampleIndex);bytes-=next.Frame.Picture.StorageBytes;
                                next.Rgba=Yuv420Converter.ToRgba(next.Frame.Picture,true,token);frames.Add(next,token);position++;
                            }
                        }
                        if(reorder.Count!=0)throw new InvalidDataException("Presentation order requires a picture preceding the selected IDR.");
                    }
                }
                catch(OperationCanceledException)when(token.IsCancellationRequested){}
                catch(Exception exception){error=exception.Message;}
                finally{frames.CompleteAdding();}
            });
        }
        public bool TryTake(out PlaybackFrame frame){return frames.TryTake(out frame);}
        public static int FindIdr(Stream stream,Track track,int target,CancellationToken cancellation=default(CancellationToken))
        {
            if(track==null||track.Samples==null||target<0||target>=track.Samples.Count)throw new ArgumentOutOfRangeException(nameof(target));
            for(int i=target;i>=0;i--)
            {
                cancellation.ThrowIfCancellationRequested();
                foreach(var unit in NalUnitReader.Read(stream,track.Samples[i],track.Avc.NalLengthSize,cancellation))if(unit.NalUnitType==5)return i;
            }
            throw new NotSupportedException("No preceding IDR picture is available for this seek target.");
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)!=0)return;
            cancellation.Cancel();
            producer.ContinueWith(_=>{frames.Dispose();cancellation.Dispose();},TaskScheduler.Default);
        }
    }
}
