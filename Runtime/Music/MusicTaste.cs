using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;

namespace Dive.MediaCore.Music
{
    [Serializable]
    public sealed partial class MusicTaste
    {
        [Serializable]
        public sealed class Play
        {
            public string track;
            public string artist;
            public long time;
            public int milliseconds;
            public bool skipped;
            public bool youtube;
            public bool apple;
        }

        [Serializable]
        public sealed class Song
        {
            public string path;
            public string style;
            public string title;
            public string artist;
            public string influence;
            public bool hasGenerationFormat;
            public bool isDraft;
            public int rating;
            public long ratedAt;
        }

        [Serializable]
        private sealed class SpotifyRows
        {
            public SpotifyRow[] rows;
        }

        [Serializable]
        private sealed class SpotifyRow
        {
            public string ts;
            public int ms_played;
            public string master_metadata_track_name;
            public string master_metadata_album_artist_name;
            public bool skipped;
            public string endTime;
            public string trackName;
            public string artistName;
            public int msPlayed;
        }

        [Serializable]
        private sealed class YouTubeRows
        {
            public YouTubeRow[] rows;
        }

        [Serializable]
        private sealed class YouTubeRow
        {
            public string header;
            public string title;
            public string titleUrl;
            public string time;
            public YouTubeChannel[] subtitles;
        }

        [Serializable]
        private sealed class YouTubeChannel
        {
            public string name;
        }

        public const string HistoryPrefix = "\nListening references, strongest first: ";
        private const string ProfilePath = "Library/SynthWave/MusicTaste.json";
        public List<Play> plays = new List<Play>();
        public List<Song> songs = new List<Song>();
        public List<string> artists = new List<string>();

        private static readonly string[] StarterArtists =
        {
            "Paul Engemann", "3YE", "Manal", "Jay Wheeler", "Omar Courtz", "HEART OF WOMAN"
        };

        public string[] ArtistCatalog(IEnumerable<string> rankedArtists, bool includeHistory = true)
        {
            return rankedArtists.Concat(artists ?? new List<string>()).Concat(StarterArtists)
                .Concat(includeHistory ? plays.Select(play => play.artist) : Enumerable.Empty<string>())
                .Where(artist => !string.IsNullOrWhiteSpace(artist))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public string DescribeInfluence(string artist)
        {
            int starter = Array.FindIndex(StarterArtists, name =>
                string.Equals(name, artist, StringComparison.OrdinalIgnoreCase));
            string traits = starter switch
            {
                0 => "Early-1980s synth rock, driving bass ostinato, urgent hooks and bright keyboards.",
                1 => "Dance-focused pop rap, sharp vocal handoffs and punchy syncopation.",
                2 => "Moroccan rap and urban pop, a half-time pulse and assertive rhythmic delivery.",
                3 => "Melodic Latin urban pop, romantic mood and a relaxed dembow groove.",
                4 => "Puerto Rican urbano, elastic syncopation and a dark melodic bass groove.",
                5 => "Modern pop and R&B, airy harmonies and restrained production.",
                _ => "Listening-history candidate. Use the requested sound to guide the arrangement."
            };
            var past = songs.Where(song => string.Equals(song.influence, artist, StringComparison.OrdinalIgnoreCase)).ToArray();
            return $"{traits} Prior tracks: {past.Length}. Liked: {past.Count(song => song.rating == 1)}. " +
                $"Disliked: {past.Count(song => song.rating == -1)}.";
        }

        public static MusicTaste Load()
        {
            return File.Exists(ProfilePath)
                ? JsonUtility.FromJson<MusicTaste>(File.ReadAllText(ProfilePath)) ?? new MusicTaste()
                : new MusicTaste();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            string pending = ProfilePath + ".tmp";
            File.WriteAllText(pending, JsonUtility.ToJson(this));
            if (File.Exists(ProfilePath))
                File.Replace(pending, ProfilePath, null);
            else
                File.Move(pending, ProfilePath);
        }

        public int Import(string path)
        {
            var imported = new List<Play>();
            var appleFiles = new List<(string name, string contents)>();
            if (string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var stream = File.OpenRead(path))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                    ReadHistoryArchive(archive, imported, appleFiles);
            }
            else if (Directory.Exists(path))
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    if (IsHistoryFile(Path.GetFileName(file)))
                        ReadHistoryFile(Path.GetFileName(file), File.ReadAllText(file), imported, appleFiles);
                }
            }
            else
            {
                ReadHistoryFile(Path.GetFileName(path), File.ReadAllText(path), imported, appleFiles);
            }
            ReadAppleHistory(appleFiles, imported);

            // Re-importing the same export should not increase the weight of its plays.
            var unique = new HashSet<(string, string, long, int, bool, bool)>(plays.Select(PlayKey));
            int before = plays.Count;
            plays.AddRange(imported.Where(play => unique.Add(PlayKey(play))));
            return plays.Count - before;
        }

        private static void ReadHistoryArchive(ZipArchive archive, List<Play> output,
            List<(string name, string contents)> apples, bool openAppleZip = true)
        {
            foreach (var entry in archive.Entries)
            {
                if (IsHistoryFile(entry.Name))
                {
                    using var reader = new StreamReader(entry.Open());
                    ReadHistoryFile(entry.Name, reader.ReadToEnd(), output, apples);
                }
                else if (openAppleZip && string.Equals(entry.Name, "Apple_Media_Services.zip", StringComparison.OrdinalIgnoreCase))
                {
                    using var nested = new ZipArchive(entry.Open(), ZipArchiveMode.Read);
                    ReadHistoryArchive(nested, output, apples, false);
                }
            }
        }

        private static void ReadHistoryFile(string name, string contents, List<Play> output,
            List<(string name, string contents)> apples)
        {
            if (Path.GetExtension(name).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                apples.Add((name, contents));
            else
                ReadPlays(name, contents, output);
        }

        public IEnumerable<(string artist, string track)> RankedReferences(DateTimeOffset now)
        {
            var eligible = plays.Where(play => play.youtube || play.milliseconds >= 10000)
                .Select(play => new
                {
                    Play = play,
                    Lifetime = play.youtube ? 0.5 : Math.Min(1, play.milliseconds / 120000.0) * (play.skipped ? 0.15 : 1),
                    Recent = Decay(play.time, now)
                }).ToArray();
            double lifetimeTotal = Math.Max(1, eligible.Sum(play => play.Lifetime));
            double recentTotal = Math.Max(1, eligible.Sum(play => play.Lifetime * play.Recent));
            var weighted = eligible.Select(play => new
            {
                play.Play,
                Weight = play.Lifetime * (0.2 / lifetimeTotal + 0.8 * play.Recent / recentTotal)
            });
            return weighted.GroupBy(play => play.Play.artist, StringComparer.OrdinalIgnoreCase)
                .Select(artist => new
                {
                    Artist = artist.Key,
                    Score = artist.Sum(play => play.Weight),
                    Track = artist.GroupBy(play => play.Play.track, StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(track => track.Sum(play => play.Weight)).First().Key
                })
                .OrderByDescending(artist => artist.Score)
                .Select(artist => (artist.Artist, artist.Track));
        }

        public string[] RankedStyles(int rating, DateTimeOffset now, bool useHistory)
        {
            return songs.Where(song => song.rating == rating && !string.IsNullOrWhiteSpace(song.style))
                .Select(song => new
                {
                    Style = (useHistory ? song.style : song.style.Split(new[] { HistoryPrefix }, 2, StringSplitOptions.None)[0]).Trim(),
                    song.ratedAt
                })
                .Where(song => song.Style.Length > 0)
                .GroupBy(song => song.Style, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Sum(song => 0.1 + 0.9 * Decay(song.ratedAt, now)))
                .Select(group => group.Key).Take(3).ToArray();
        }

        private static bool IsHistoryFile(string file)
        {
            return IsAppleHistoryFile(file) || (file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                && (file.StartsWith("Streaming_History_Audio", StringComparison.OrdinalIgnoreCase)
                    || file.StartsWith("StreamingHistory", StringComparison.OrdinalIgnoreCase)
                    || file.StartsWith("endsong", StringComparison.OrdinalIgnoreCase)
                    || IsYouTubeHistory(file)));
        }

        private static bool IsYouTubeHistory(string file)
        {
            return string.Equals(file, "watch-history.json", StringComparison.OrdinalIgnoreCase);
        }

        private static void ReadPlays(string file, string json, List<Play> output)
        {
            json = json.TrimStart('\uFEFF').Trim();
            if (!json.StartsWith("[", StringComparison.Ordinal))
                return;
            string wrapped = "{\"rows\":" + json + "}";
            if (IsYouTubeHistory(file))
            {
                ReadYouTubePlays(wrapped, output);
                return;
            }
            var rows = JsonUtility.FromJson<SpotifyRows>(wrapped)?.rows;
            if (rows == null)
                return;
            foreach (var row in rows)
            {
                if (row == null)
                    continue;
                bool extended = !string.IsNullOrEmpty(row.ts);
                string artist = extended ? row.master_metadata_album_artist_name : row.artistName;
                string track = extended ? row.master_metadata_track_name : row.trackName;
                int duration = extended ? row.ms_played : row.msPlayed;
                if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(track) || duration <= 0
                    || !DateTimeOffset.TryParse(extended ? row.ts : row.endTime, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out DateTimeOffset time))
                    continue;
                output.Add(new Play
                {
                    artist = artist.Trim(),
                    track = track.Trim(),
                    time = time.ToUnixTimeSeconds(),
                    milliseconds = duration,
                    skipped = row.skipped
                });
            }
        }

        private static void ReadYouTubePlays(string wrapped, List<Play> output)
        {
            var rows = JsonUtility.FromJson<YouTubeRows>(wrapped)?.rows;
            if (rows == null)
                return;
            const string topic = " - Topic";
            const string watched = "Watched ";
            foreach (var row in rows)
            {
                string channel = row?.subtitles?.FirstOrDefault()?.name?.Trim();
                if (string.IsNullOrEmpty(channel) || string.IsNullOrWhiteSpace(row.title)
                    || !Uri.TryCreate(row.titleUrl, UriKind.Absolute, out Uri video)
                    || !DateTimeOffset.TryParse(row.time, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out DateTimeOffset time))
                    continue;
                bool topicChannel = channel.EndsWith(topic, StringComparison.OrdinalIgnoreCase);
                bool musicWatch = string.Equals(row.header, "YouTube Music", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(video.Host, "music.youtube.com", StringComparison.OrdinalIgnoreCase)
                    || topicChannel
                    || row.title.IndexOf("(Official Music Video)", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!musicWatch)
                    continue;
                string track = (row.title.StartsWith(watched, StringComparison.OrdinalIgnoreCase)
                    ? row.title.Substring(watched.Length) : row.title).Trim();
                if (track.Length == 0)
                    continue;
                output.Add(new Play
                {
                    artist = topicChannel ? channel.Substring(0, channel.Length - topic.Length) : channel,
                    track = track,
                    time = time.ToUnixTimeSeconds(),
                    youtube = true
                });
            }
        }

        private static (string, string, long, int, bool, bool) PlayKey(Play play)
        {
            return (play.artist.ToUpperInvariant(), play.track.ToUpperInvariant(), play.time, play.milliseconds, play.youtube, play.apple);
        }

        private static double Decay(long timestamp, DateTimeOffset now)
        {
            double age = Math.Max(0, (now.ToUnixTimeSeconds() - timestamp) / 86400.0);
            return Math.Pow(0.5, age / 21);
        }
    }
}
