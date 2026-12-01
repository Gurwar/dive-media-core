using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Dive.MediaCore.Music
{
    public sealed partial class MusicTaste
    {
        private enum AppleHistoryKind { Activity, Daily, Summary }

        private static bool IsAppleHistoryFile(string file)
        {
            return file.StartsWith("Apple Music", StringComparison.OrdinalIgnoreCase)
                && file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                && (file.IndexOf("Play Activity", StringComparison.OrdinalIgnoreCase) >= 0
                    || file.IndexOf("Play History", StringComparison.OrdinalIgnoreCase) >= 0
                    || file.IndexOf("Recently Played Tracks", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void ReadAppleHistory(List<(string name, string contents)> files, List<Play> output)
        {
            var playsByKind = new Dictionary<AppleHistoryKind, List<Play>>
            {
                [AppleHistoryKind.Activity] = new List<Play>(),
                [AppleHistoryKind.Daily] = new List<Play>(),
                [AppleHistoryKind.Summary] = new List<Play>()
            };
            foreach (var file in files)
            {
                var kind = file.name.IndexOf("Play Activity", StringComparison.OrdinalIgnoreCase) >= 0
                    ? AppleHistoryKind.Activity : file.name.IndexOf("Daily", StringComparison.OrdinalIgnoreCase) >= 0
                        ? AppleHistoryKind.Daily : AppleHistoryKind.Summary;
                ReadAppleCsv(file.contents, kind, playsByKind[kind]);
            }

            var artistsByTitle = playsByKind.Values.SelectMany(list => list)
                .Where(play => !string.IsNullOrEmpty(play.artist))
                .GroupBy(play => play.track, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Select(play => play.artist)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray(), StringComparer.OrdinalIgnoreCase);
            foreach (var kind in new[] { AppleHistoryKind.Activity, AppleHistoryKind.Daily, AppleHistoryKind.Summary })
            {
                var usable = new List<Play>();
                foreach (var play in playsByKind[kind])
                {
                    if (string.IsNullOrEmpty(play.artist) && artistsByTitle.TryGetValue(play.track, out var names) && names.Length == 1)
                        play.artist = names[0];
                    if (!string.IsNullOrEmpty(play.artist) && play.time != 0)
                        usable.Add(play);
                }
                if (usable.Count == 0)
                    continue;
                output.AddRange(usable);
                return;
            }
        }

        private static void ReadAppleCsv(string csv, AppleHistoryKind kind, List<Play> output)
        {
            using var reader = AppleCsvRows(csv.TrimStart('\uFEFF')).GetEnumerator();
            if (!reader.MoveNext())
                return;
            var headers = reader.Current;
            int Column(params string[] names)
            {
                foreach (string name in names)
                {
                    int index = Array.FindIndex(headers, header => string.Equals(header.Trim(), name, StringComparison.OrdinalIgnoreCase));
                    if (index >= 0)
                        return index;
                }
                return -1;
            }

            int titleColumn = Column("Song Name", "Content Name", "Track Name", "Track Description");
            int artistColumn = Column("Artist Name", "Artist", "Track Artist");
            int timeColumn = Column("Event Start Timestamp", "Event End Timestamp", "Last Played Date", "Date Played",
                "Play Date", "Date", "Day");
            int durationColumn = Column("Play Duration Milliseconds", "Play Duration In Milliseconds");
            int reasonColumn = Column("End Reason Type", "End Reason");
            int mediaColumn = Column("Media Type", "Content Type");
            if (titleColumn < 0)
                return;
            bool combinedTitle = kind != AppleHistoryKind.Activity
                || string.Equals(headers[titleColumn].Trim(), "Track Description", StringComparison.OrdinalIgnoreCase);
            while (reader.MoveNext())
            {
                var row = reader.Current;
                string Value(int index) => index >= 0 && index < row.Length ? row[index].Trim() : "";
                string track = Value(titleColumn);
                string artist = Value(artistColumn);
                string mediaType = Value(mediaColumn);
                if (track.Length == 0 || mediaType.IndexOf("podcast", StringComparison.OrdinalIgnoreCase) >= 0
                    || mediaType.IndexOf("audiobook", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                if (artist.Length == 0 && combinedTitle)
                {
                    int separator = track.IndexOf(" - ", StringComparison.Ordinal);
                    if (separator > 0)
                    {
                        artist = track.Substring(0, separator).Trim();
                        track = track.Substring(separator + 3).Trim();
                        if (track.Length == 0)
                            continue;
                    }
                }

                long timestamp = 0;
                if (DateTimeOffset.TryParse(Value(timeColumn), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out DateTimeOffset time))
                    timestamp = time.ToUnixTimeSeconds();
                if (kind == AppleHistoryKind.Activity && timestamp == 0)
                    continue;
                int duration = 0;
                bool hasDuration = int.TryParse(Value(durationColumn), NumberStyles.Integer, CultureInfo.InvariantCulture, out duration);
                if (kind == AppleHistoryKind.Activity && hasDuration && duration <= 0)
                    continue;
                output.Add(new Play
                {
                    track = track,
                    artist = artist,
                    time = timestamp,
                    milliseconds = hasDuration ? Math.Max(0, duration) : 60000,
                    skipped = Value(reasonColumn).IndexOf("skip", StringComparison.OrdinalIgnoreCase) >= 0,
                    apple = true
                });
            }
        }

        private static IEnumerable<string[]> AppleCsvRows(string text)
        {
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            for (int index = 0; index < text.Length; index++)
            {
                char c = text[index];
                if (c == '"' && (quoted || field.Length == 0))
                {
                    if (quoted && index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                        quoted = !quoted;
                }
                else if (!quoted && (c == ',' || c == '\r' || c == '\n'))
                {
                    row.Add(field.ToString());
                    field.Clear();
                    if (c == ',')
                        continue;
                    if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                        index++;
                    yield return row.ToArray();
                    row.Clear();
                }
                else
                    field.Append(c);
            }
            if (row.Count > 0 || field.Length > 0)
            {
                row.Add(field.ToString());
                yield return row.ToArray();
            }
        }
    }
}
