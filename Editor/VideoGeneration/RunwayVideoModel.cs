using System;
namespace Dive.MediaCore.Video
{
    public sealed class RunwayVideoModel
    {
        public readonly string Id, Label;
        public readonly int[] Durations;
        public readonly string[] Ratios;
        public readonly bool Audio, NegativePrompt, OutputFormat;
        public RunwayVideoModel(string id, string label, int[] durations, string[] ratios, bool audio)
        { Id=id; Label=label; Durations=durations; Ratios=ratios; Audio=audio; NegativePrompt=audio; OutputFormat=!audio; }
        public static readonly RunwayVideoModel[] All = {
            new RunwayVideoModel("gen4.5", "Runway Gen-4.5", new[]{2,3,4,5,6,7,8,9,10}, new[]{"1280:720","720:1280"}, false),
            new RunwayVideoModel("veo3.1", "Google Veo 3.1", new[]{4,6,8}, new[]{"1280:720","720:1280","1920:1080","1080:1920"}, true),
            new RunwayVideoModel("veo3.1_fast", "Google Veo 3.1 Fast", new[]{4,6,8}, new[]{"1280:720","720:1280","1920:1080","1080:1920"}, true)
        };
        public static RunwayVideoModel Find(string id)
        {
            foreach(var model in All) if(model.Id==id) return model;
            throw new ArgumentException("Select a supported Runway text-to-video model.");
        }
    }
}
