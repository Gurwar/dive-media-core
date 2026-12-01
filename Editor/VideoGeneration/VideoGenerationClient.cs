using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Dive.MediaCore.Video
{
    /// <summary>Runway multi-model text-to-video, using API version 2024-11-06.</summary>
    public sealed class VideoGenerationClient : IDisposable
    {
        [Serializable] public sealed class PromptRequest
        {
            public string model = "gen4.5", promptText, ratio = "1280:720";
            public int duration = 5;
        }
        [Serializable] sealed class TaskResponse
        {
            public string id = "", status = "", failureCode = "";
            public float progress = -1;
            public string[] output = null;
        }
        public string State = "Ready — Runway", JobId = "", Error = "";
        public string Model = "gen4.5", NegativePrompt = "";
        public bool GenerateAudio;
        public int Duration = 5;
        public string Ratio = "1280:720";
        public bool UseSeed;
        public long Seed;
        [Serializable] sealed class JsonString { public string value; }
        static string StringJson(string value)
        {
            string wrapper = JsonUtility.ToJson(new JsonString { value = value });
            return wrapper.Substring(wrapper.IndexOf(':') + 1).TrimEnd('}');
        }
        public string BuildPayload(string prompt, bool pretty = false)
        {
            var model = RunwayVideoModel.Find(Model);
            if (Array.IndexOf(model.Durations, Duration) < 0) throw new ArgumentException("Choose a duration supported by " + model.Label + ".");
            if (Array.IndexOf(model.Ratios, Ratio) < 0) throw new ArgumentException("Choose a resolution supported by " + model.Label + ".");
            if (UseSeed && (Seed < 0 || Seed > uint.MaxValue)) throw new ArgumentException("Seed must be between 0 and 4,294,967,295.");
            string json = JsonUtility.ToJson(new PromptRequest { model = model.Id, promptText = prompt, duration = Duration, ratio = Ratio }, pretty);
            var fields = new StringBuilder(json.Substring(0, json.LastIndexOf('}')).TrimEnd());
            string gap = pretty ? "\n    " : "";
            if (model.OutputFormat) fields.Append("," + gap + "\"outputFormat\":\"mp4\"");
            if (model.Audio) fields.Append("," + gap + "\"audio\":" + (GenerateAudio ? "true" : "false"));
            if (model.NegativePrompt && !string.IsNullOrWhiteSpace(NegativePrompt))
                fields.Append("," + gap + "\"negativePrompt\":" + StringJson(NegativePrompt));
            if (UseSeed) fields.Append("," + gap + "\"seed\":" + Seed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            fields.Append(pretty ? "\n}" : "}");
            return fields.ToString();
        }
        public string Token = "";
        // public seam for a loopback protocol test; not exposed in the product UI.
        public string ApiBase = "https://api.dev.runwayml.com";
        public bool Busy { get { return request != null || phase == Phase.Waiting; } }
        public Action<string> OnReady;
        public Action<string> Log;
        public string ProgressText = "";
        enum Phase { Idle, Submit, Waiting, Status, Download }
        Phase phase;
        UnityWebRequest request;
        UnityWebRequestAsyncOperation operation;
        double nextPoll, jobStarted;
        string partialPath, finalPath, activeToken, activeBase;
        int pollErrors;
        const double JobTimeout = 3600;
        public void Submit(string prompt)
        {
            if (Busy) return;
            Error = ""; JobId = ""; ProgressText = "";
            try
            {
                if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 1000)
                    throw new ArgumentException("Enter a prompt between 1 and 1,000 characters.");
                string payload = BuildPayload(prompt);
                activeToken = string.IsNullOrWhiteSpace(Token) ? Environment.GetEnvironmentVariable("RUNWAYML_API_SECRET") : Token;
                if (string.IsNullOrWhiteSpace(activeToken))
                    throw new ArgumentException("Enter your Runway Dev API key in Backend connection, or set RUNWAYML_API_SECRET before starting Unity.");
                activeToken = activeToken.Trim();
                var endpoint = new Uri(ApiBase);
                if (ApiBase != "https://api.dev.runwayml.com" && !(endpoint.IsLoopback && endpoint.Scheme == "http"))
                    throw new ArgumentException("Runway requests must use the official API host.");
                activeBase = ApiBase.TrimEnd('/');
                jobStarted = EditorApplication.timeSinceStartup;
                pollErrors = 0;
                var r = new UnityWebRequest(activeBase + "/v1/text_to_video", "POST");
                r.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
                r.downloadHandler = new DownloadHandlerBuffer();
                r.SetRequestHeader("Content-Type", "application/json");
                Start(r, Phase.Submit, true);
                State = "Submitting";
                Note("RUNWAY SUBMIT model=" + Model + "; audio=" + (RunwayVideoModel.Find(Model).Audio ? GenerateAudio.ToString() : "not supported") + "; negativePromptLength=" + (RunwayVideoModel.Find(Model).NegativePrompt ? NegativePrompt.Length : 0) + "; duration=" + Duration + "s; ratio=" + Ratio + "; format=mp4; seed=" + (UseSeed ? Seed.ToString() : "provider random (omitted)") + "; promptLength=" + prompt.Length + ". Prompt, API key and signed URLs excluded from logs.");
            }
            catch (Exception e) { Fail(e is ArgumentException ? e.Message : "Could not start the Runway request. Check API-key configuration."); }
        }
        void Start(UnityWebRequest r, Phase next, bool authenticate)
        {
            request = r; phase = next;
            r.timeout = next == Phase.Download ? 600 : 60;
            if (authenticate)
            {
                // Do not follow API redirects with credentials to a different origin.
                r.redirectLimit = 0;
                r.SetRequestHeader("Authorization", "Bearer " + activeToken);
                r.SetRequestHeader("X-Runway-Version", "2024-11-06");
            }
            operation = r.SendWebRequest();
        }
        public void Tick()
        {
            if (!Busy) return;
            try
            {
                if (EditorApplication.timeSinceStartup-jobStarted > JobTimeout) { Fail("Timed out after one hour. Remote generation may continue; task ID=" + JobId); return; }
                if (phase == Phase.Waiting)
                {
                    if (EditorApplication.timeSinceStartup < nextPoll) return;
                    Start(UnityWebRequest.Get(activeBase + "/v1/tasks/" + Uri.EscapeDataString(JobId)), Phase.Status, true);
                    return;
                }
                if (phase == Phase.Download) ProgressText = "Downloading " + request.downloadedBytes.ToString("N0") + " bytes";
                if (!operation.isDone) return;
                Phase completedPhase = phase;
                long code = request.responseCode;
                string requestId = request.GetResponseHeader("X-Request-Id");
                if (request.result != UnityWebRequest.Result.Success)
                {
                    if (completedPhase == Phase.Status && (code == 0 || code == 429 || code >= 500) && ++pollErrors <= 5)
                    {
                        Release(); Wait("Status check delayed", Math.Min(60, 5 * Math.Pow(2, pollErrors)));
                        Note("RUNWAY POLL retry=" + pollErrors + "; HTTP=" + code + ". Existing task only; no new generation submitted.");
                        return;
                    }
                    string reason = code == 401 ? "API key rejected. Use a Runway Dev key." :
                        code == 403 ? "Access denied. Check project/model permissions." :
                        code == 402 ? "Insufficient credits. Fund your Runway Dev project." :
                        code == 429 ? "Rate/concurrency limit reached. Wait before trying again." :
                        code == 400 || code == 422 ? "Request rejected. Check prompt, moderation restrictions and model availability." :
                        code == 0 ? "Network request failed. Check connectivity, proxy and TLS." : "Runway or media server returned HTTP " + code + ".";
                    Fail(completedPhase + ": " + reason + " No automatic resubmission. Task ID=" + JobId);
                    return;
                }
                string json = completedPhase == Phase.Download ? null : request.downloadHandler.text;
                Release();
                Note("RUNWAY " + completedPhase + " HTTP=" + code + "; elapsedSeconds=" + (EditorApplication.timeSinceStartup-jobStarted).ToString("F1") +
                    (string.IsNullOrEmpty(requestId) ? "" : "; requestId=" + SafeCode(requestId)));
                if (completedPhase == Phase.Submit)
                {
                    var response = JsonUtility.FromJson<TaskResponse>(json);
                    if (response == null || string.IsNullOrWhiteSpace(response.id)) throw new InvalidDataException();
                    JobId = response.id; Note("RUNWAY task accepted ID=" + SafeCode(JobId));
                    Wait("Queued");
                }
                else if (completedPhase == Phase.Status)
                {
                    pollErrors = 0;
                    var response = JsonUtility.FromJson<TaskResponse>(json);
                    if (response == null || string.IsNullOrEmpty(response.status) || (!string.IsNullOrEmpty(response.id) && response.id != JobId))
                        throw new InvalidDataException();
                    ProgressText = response.status == "RUNNING" && response.progress >= 0
                        ? "Backend progress: " + response.progress.ToString("0.###") : "Waiting for Runway task status";
                    Note("RUNWAY STATUS " + SafeCode(response.status) + (response.progress >= 0 ? "; progress=" + response.progress : ""));
                    switch (response.status)
                    {
                        case "SUCCEEDED":
                            if (response.output == null || response.output.Length == 0) throw new InvalidDataException();
                            BeginDownload(response.output[0]); break;
                        case "FAILED": Fail("Runway generation failed; code=" + SafeCode(response.failureCode) + "; task ID=" + SafeCode(JobId) + ". Inspect this task in Runway Dev."); break;
                        case "CANCELLED": Fail("Runway task was cancelled; task ID=" + SafeCode(JobId)); break;
                        case "PENDING": Wait("Queued"); break;
                        case "THROTTLED": Wait("Queued — provider throttled"); break;
                        case "RUNNING": Wait("Generating"); break;
                        default: throw new InvalidDataException();
                    }
                }
                else if (completedPhase == Phase.Download)
                {
                    if (new FileInfo(partialPath).Length == 0) throw new InvalidDataException();
                    File.Move(partialPath, finalPath); partialPath = null;
                    State = "Preparing playback"; activeToken = null;
                    Note("RUNWAY MP4 downloaded: " + finalPath);
                    OnReady?.Invoke(finalPath);
                }
            }
            catch (Exception) { Fail("Runway workflow failed: invalid response, download or cache error. Task ID=" + SafeCode(JobId) + ". Check the session log and cache permissions."); }
        }
        void BeginDownload(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !string.IsNullOrEmpty(uri.UserInfo) ||
                !(uri.Scheme == "https" || (uri.IsLoopback && uri.Scheme == "http" && activeBase.StartsWith("http://localhost"))))
                throw new InvalidDataException();
            string cache = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../Library/VideoLab/Generated"));
            Directory.CreateDirectory(cache);
            finalPath = System.IO.Path.Combine(cache, Guid.NewGuid().ToString("N") + ".mp4");
            partialPath = finalPath + ".part";
            var download = UnityWebRequest.Get(url);
            download.downloadHandler = new DownloadHandlerFile(partialPath) { removeFileOnAbort = true };
            // Output CDN URLs are signed; backend credentials must never accompany downloads.
            Start(download, Phase.Download, false);
            State = "Downloading"; ProgressText = "Downloading generated MP4";
        }
        static string SafeCode(string value)
        {
            if (string.IsNullOrEmpty(value)) return "unavailable";
            var b = new StringBuilder();
            foreach (char c in value) if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') b.Append(c);
            return b.ToString(0, Math.Min(b.Length, 200));
        }
        void Wait(string status, double seconds = 5) { State = status; phase = Phase.Waiting; nextPoll = EditorApplication.timeSinceStartup + seconds; }
        void Note(string value) { Log?.Invoke(value); }
        void Fail(string message) { request?.Abort(); Release(); DeletePartial(); activeToken = null; State = "Failed"; Error = message; Note(message); }
        void Release() { request?.Dispose(); request=null; operation=null; phase=Phase.Idle; }
        void DeletePartial() { if (partialPath != null) { try { File.Delete(partialPath); } catch { } partialPath=null; } }
        public void Dispose()
        {
            bool active = Busy;
            request?.Abort(); Release(); DeletePartial(); activeToken=null;
            if (active) { State="Stopped locally"; ProgressText=""; Note("Runway monitoring stopped locally. Remote task may continue and incur charges; task ID=" + SafeCode(JobId)); }
        }
    }
}



