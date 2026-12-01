using Media.IsoBmff;
using Diagnostics;
using Logger = Diagnostics.Logger;
using System;
using System.IO;
using UnityEngine;

namespace VideoDecoder
{
    /// <summary>Milestone 1: inspect an MP4 container. Does not decode H.264 pixels yet.</summary>
    public sealed class MP4Decoder : MonoBehaviour
    {
        [SerializeField, Tooltip("Absolute path, or a path relative to StreamingAssets. Local files only.")]
        private string filePath = "video.mp4";
        [SerializeField] private bool inspectOnStart = true;

        public IsoBmffFile LastInspection { get; private set; }
        public string LastError { get; private set; }

        private void Start()
        {
            if (inspectOnStart) InspectFile();
        }

        [ContextMenu("Inspect MP4 File")]
        public void InspectFile() { InspectFile(filePath); }

        public bool InspectFile(string path)
        {
            var settings = GetComponent<LogSettings>();
            var logger = settings != null ? settings.CreateLogger(nameof(MP4Decoder), this) : new Logger(nameof(MP4Decoder), this);
            LastInspection = null;
            LastError = null;
            try
            {
                if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose an MP4 file path.");
                string resolved = Path.IsPathRooted(path) ? path : Path.Combine(Application.streamingAssetsPath, path);
                LastInspection = IsoBmffReader.Read(resolved);
                logger.Log("Read " + resolved + " (" + LastInspection.FileSize + " bytes). Brand: " + LastInspection.MajorBrand);
                if (settings == null || settings.IncludeDetails)
                    foreach (var box in LastInspection.Boxes) LogBox(logger, box, 0);
                foreach (var track in LastInspection.Tracks)
                {
                    logger.Log("Track " + track.Id + " [" + track.Handler + "]: " + track.Codec + ", " +
                        track.Width + "x" + track.Height + ", " + track.DurationSeconds.ToString("F3") +
                        " seconds, timescale " + track.Timescale + ", " + track.SampleCount + " samples, " +
                        track.ChunkCount + " chunks.");
                    if (track.Avc != null)
                        logger.Log("H.264 profile " + track.Avc.Profile + ", level " + track.Avc.Level +
                            ", NAL length field " + track.Avc.NalLengthSize + " bytes, SPS " +
                            track.Avc.SequenceParameterSets.Count + ", PPS " + track.Avc.PictureParameterSets.Count + ".");
                }
                foreach (string warning in LastInspection.Warnings) logger.Log(warning, "#FFD166");
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException ||
                exception is ArgumentException || exception is NotSupportedException || exception is OverflowException)
            {
                LastError = exception.Message;
                LastInspection = null;
                logger.Log(LastError, "#FF6B6B");
                return false;
            }
        }

        private static void LogBox(Logger logger, Box box, int depth)
        {
            logger.Log(new string(' ', depth * 2) + box.Type + " @ " + box.Offset + " (" + box.Size + " bytes)");
            foreach (var child in box.Children) LogBox(logger, child, depth + 1);
        }
    }
}
