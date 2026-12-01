using System;

namespace Dive.MediaCore.Generation
{
    public enum MediaKind
    {
        Audio,
        Video,
        Image
    }

    public enum GenerationState
    {
        Queued,
        Running,
        Succeeded,
        Failed,
        Cancelled
    }

    [Serializable]
    public sealed class MediaGenerationRequest
    {
        public MediaKind Kind;
        public string Prompt;
        public string Provider;
        public string Model;
        public int DurationSeconds;
        public string AspectRatio;
        public long? Seed;
    }

    [Serializable]
    public sealed class MediaGenerationResult
    {
        public string JobId;
        public GenerationState State;
        public float Progress;
        public string OutputUri;
        public string Error;
    }

    public interface IMediaGenerationProvider
    {
        string Id { get; }
        bool Supports(MediaGenerationRequest request);
    }
}
