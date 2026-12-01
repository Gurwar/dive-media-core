using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dive.MediaCore.Video
{
    public sealed class VideoExportJob : IDisposable
    {
        public sealed class Options
        {
            public bool Encode, Hevc, IncludeAudio = true;
            public int Quality = 20, MaxSize, FrameRate, AudioKbps = 192;
            public string Preset = "medium", EncoderPath;
        }
        sealed class Result { public string Message; public bool Success; }
        Task<Result> work;
        CancellationTokenSource cancellation;
        long microseconds, copiedBytes, totalBytes;
        public bool Busy { get { return work != null; } }
        public string Status = "", SavedPath = "", Error = "";
        public Action<string> Log;
        public float Progress(double duration)
        {
            if (!Busy) return 0;
            long total = Interlocked.Read(ref totalBytes);
            return total > 0 ? (float)Math.Min(1, (double)Interlocked.Read(ref copiedBytes)/total) :
                duration > 0 ? (float)Math.Min(.99, Interlocked.Read(ref microseconds)/1000000.0/duration) : 0;
        }
        public static string Summary(Options o)
        {
            return !o.Encode ? "Original file copy; no re-encoding." :
                "MP4; codec=" + (o.Hevc ? "H.265/libx265" : "H.264/libx264") + "; CRF=" + o.Quality +
                "; preset=" + o.Preset + "; maxDimension=" + o.MaxSize + "; fps=" + (o.FrameRate==0 ? "source" : o.FrameRate.ToString()) +
                "; audio=" + (o.IncludeAudio ? "AAC " + o.AudioKbps + " kbps (when present)" : "removed");
        }
        public void Start(string source, string destination, Options options)
        {
            if (Busy) return;
            Error = ""; SavedPath = "";
            try
            {
                source = Path.GetFullPath(source); destination = Path.GetFullPath(destination);
                if (!File.Exists(source)) throw new IOException("Load an existing video before saving.");
                if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose a different filename or folder from the source video.");
                if (!string.Equals(Path.GetExtension(destination), ".mp4", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Choose an .mp4 output filename.");
                if (options.Encode)
                {
                    if (!File.Exists(options.EncoderPath)) throw new IOException("Select an FFmpeg executable to encode video.");
                    if (options.Quality < 0 || options.Quality > 51 ||
                        Array.IndexOf(new[]{"fast","medium","slow"}, options.Preset)<0 ||
                        Array.IndexOf(new[]{0,640,854,1280,1920,3840}, options.MaxSize)<0 ||
                        Array.IndexOf(new[]{0,24,25,30,60}, options.FrameRate)<0 ||
                        Array.IndexOf(new[]{128,192,256,320}, options.AudioKbps)<0)
                        throw new IOException("Invalid encoding settings.");
                }
                cancellation = new CancellationTokenSource();
                var token = cancellation.Token;
                microseconds = copiedBytes = totalBytes = 0;
                Status = options.Encode ? "Encoding MP4…" : "Copying original…";
                Log?.Invoke("SAVE START source=" + source + "; destination=" + destination + "; " + Summary(options));
                string input = source, output = destination;
                work = Task.Run(() => Run(input, output, options, token));
            }
            catch (Exception e) { Error = e.Message; Status = "Save failed"; Log?.Invoke("SAVE ERROR " + Error); }
        }
        Result Run(string source, string destination, Options options, CancellationToken token)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(destination), ".videolab-" + Guid.NewGuid().ToString("N") + ".mp4");
            try
            {
                if (options.Encode)
                {
                    var stderr = new StringBuilder();
                    using (var process = new Process())
                    {
                        process.StartInfo = new ProcessStartInfo
                        {
                            FileName = options.EncoderPath, Arguments = Arguments(source, temporary, options),
                            UseShellExecute = false, CreateNoWindow = true,
                            RedirectStandardOutput = true, RedirectStandardError = true
                        };
                        process.OutputDataReceived += (s,e) => {
                            if (e.Data == null || !e.Data.StartsWith("out_time_us=")) return;
                            long value;
                            if (long.TryParse(e.Data.Substring(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                                Interlocked.Exchange(ref microseconds, value);
                        };
                        process.ErrorDataReceived += (s,e) => {
                            if (e.Data == null) return;
                            lock(stderr) { stderr.AppendLine(e.Data); if(stderr.Length>12000) stderr.Remove(0,stderr.Length-12000); }
                        };
                        token.ThrowIfCancellationRequested();
                        process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine();
                        using (token.Register(() => { try { if(!process.HasExited) process.Kill(); } catch { } }))
                            process.WaitForExit();
                        token.ThrowIfCancellationRequested();
                        if (process.ExitCode != 0) { lock(stderr) throw new IOException("FFmpeg exit " + process.ExitCode + ":\n" + stderr); }
                    }
                }
                else
                {
                    using(var input = File.OpenRead(source))
                    using(var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        Interlocked.Exchange(ref totalBytes,input.Length);
                        var buffer = new byte[1024*1024]; int count;
                        while((count=input.Read(buffer,0,buffer.Length))>0)
                        {
                            token.ThrowIfCancellationRequested(); output.Write(buffer,0,count);
                            Interlocked.Add(ref copiedBytes,count);
                        }
                    }
                }
                token.ThrowIfCancellationRequested();
                if (new FileInfo(temporary).Length == 0) throw new IOException("Export produced an empty file.");
                // Only replace an existing destination after a complete successful export.
                if (File.Exists(destination)) File.Replace(temporary,destination,null);
                else File.Move(temporary,destination);
                return new Result {Success=true,Message=destination};
            }
            catch(OperationCanceledException) {return new Result {Message="Save cancelled. Destination left unchanged."};}
            catch(Exception e) {return new Result {Message=e.Message};}
            finally {try {if(File.Exists(temporary))File.Delete(temporary);}catch{}}
        }
        public static string Arguments(string source, string output, Options o)
        {
            var args = new List<string> {"-hide_banner","-loglevel","warning","-nostdin","-y","-i",source,"-map","0:v:0"};
            if(o.IncludeAudio) args.AddRange(new[]{"-map","0:a?"});
            args.AddRange(new[]{"-c:v",o.Hevc?"libx265":"libx264","-crf",o.Quality.ToString(CultureInfo.InvariantCulture),"-preset",o.Preset,"-pix_fmt","yuv420p"});
            if(o.Hevc)args.AddRange(new[]{"-tag:v","hvc1"});
            string filter = o.MaxSize==0 ? "scale=trunc(iw/2)*2:trunc(ih/2)*2" :
                "scale=w='min(iw,"+o.MaxSize+")':h='min(ih,"+o.MaxSize+")':force_original_aspect_ratio=decrease:force_divisible_by=2";
            args.AddRange(new[]{"-vf",filter});
            if(o.FrameRate>0)args.AddRange(new[]{"-r",o.FrameRate.ToString(CultureInfo.InvariantCulture)});
            if(o.IncludeAudio)args.AddRange(new[]{"-c:a","aac","-b:a",o.AudioKbps+"k"});
            else args.Add("-an");
            args.AddRange(new[]{"-movflags","+faststart","-progress","pipe:1","-nostats",output});
            return string.Join(" ",args.ConvertAll(Quote));
        }
        // Windows command-line quoting; never invokes a shell.
        static string Quote(string value)
        {
            var b=new StringBuilder("\""); int slashes=0;
            foreach(char c in value)
            {
                if(c=='\\') {slashes++;continue;}
                if(c=='"') {b.Append('\\',slashes*2+1); b.Append('"');}
                else {b.Append('\\',slashes);b.Append(c);}
                slashes=0;
            }
            b.Append('\\',slashes*2);b.Append('"');return b.ToString();
        }
        public void Tick()
        {
            if(work==null || !work.IsCompleted)return;
            var result=work.GetAwaiter().GetResult(); work=null;
            cancellation.Dispose(); cancellation=null;
            if(result.Success) {SavedPath=result.Message; Status="Saved: "+SavedPath; Log?.Invoke("SAVE COMPLETE "+SavedPath);}
            else {Error=result.Message;Status="Save stopped";Log?.Invoke("SAVE STOPPED "+Error);}
        }
        public void Cancel() {if(cancellation!=null)cancellation.Cancel();}
        public void Dispose()
        {
            Cancel();
            if(work!=null)
            {
                var source=cancellation;
                work.ContinueWith(t=>source.Dispose());
                work=null;cancellation=null;
            }
        }
    }
}
