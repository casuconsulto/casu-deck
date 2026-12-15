using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Laplaya.Core
{
    // retention-pond via player api proxy {api}/add/api/... with
    // oz token (pond credential stays server-side). shapes:
    // /api/status {version,disk{...},queue{queued,downloading,
    // done,failed},youtube_wall,delegates[]}
    // /api/queue [job{status,title,artist,source,error,...}]
    public sealed class PondStatus
    {
        public string Version { get; set; } = "";
        public long DiskFreeBytes { get; set; }
        public long DiskTotalBytes { get; set; }
        public long MusicBytes { get; set; }
        public int Queued { get; set; }
        public int Downloading { get; set; }
        public int Done { get; set; }
        public int Failed { get; set; }
        public bool YoutubeWalled { get; set; }
        public List<string> Delegates { get; set; } = new List<string>();

        public static PondStatus? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return null;
                if (StatusSnapshot.GetString(r, "error") != "") return null;
                var s = new PondStatus
                {
                    Version = StatusSnapshot.GetString(r, "version"),
                };
                if (r.TryGetProperty("disk", out var disk) &&
                    disk.ValueKind == JsonValueKind.Object)
                {
                    s.DiskFreeBytes = (long)StatusSnapshot.GetDouble(disk, "free_bytes");
                    s.DiskTotalBytes = (long)StatusSnapshot.GetDouble(disk, "total_bytes");
                    s.MusicBytes = (long)StatusSnapshot.GetDouble(disk, "music_audio_bytes");
                }
                if (r.TryGetProperty("queue", out var q) &&
                    q.ValueKind == JsonValueKind.Object)
                {
                    s.Queued = (int)StatusSnapshot.GetDouble(q, "queued");
                    s.Downloading = (int)StatusSnapshot.GetDouble(q, "downloading");
                    s.Done = (int)StatusSnapshot.GetDouble(q, "done");
                    s.Failed = (int)StatusSnapshot.GetDouble(q, "failed");
                }
                if (r.TryGetProperty("youtube_wall", out var wall) &&
                    wall.ValueKind == JsonValueKind.Object)
                    s.YoutubeWalled = StatusSnapshot.GetBool(wall, "open");
                if (r.TryGetProperty("delegates", out var dels) &&
                    dels.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in dels.EnumerateArray())
                    {
                        if (d.ValueKind != JsonValueKind.Object) continue;
                        var name = StatusSnapshot.GetString(d, "name");
                        var online = StatusSnapshot.GetBool(d, "online");
                        var active = (int)StatusSnapshot.GetDouble(d, "active_leases");
                        s.Delegates.Add(name + " · " +
                            (online ? "online" : "offline") +
                            (active > 0 ? " · " + active + " active" : ""));
                    }
                }
                return s;
            }
            catch (JsonException) { return null; }
        }

        public string Summary =>
            "pond " + Version + " · queue " + Queued + " queued, " +
            Downloading + " downloading, " + Done + " done, " +
            Failed + " failed · disk " + Gb(DiskFreeBytes) + " free / " +
            Gb(DiskTotalBytes) + " · music " + Gb(MusicBytes) +
            (YoutubeWalled ? " · youtube walled" : "");

        public static string Gb(long bytes) =>
            (bytes / 1e9).ToString("0.0") + " gb";
    }

    public sealed class PondJob
    {
        public string Status { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Source { get; set; } = "";
        public string Error { get; set; } = "";
        public string Display =>
            "[" + Status + "] " + Title +
            (Artist == "" ? "" : " — " + Artist) +
            (Error == "" ? "" : " · " + Error);
    }

    public static class PondJobs
    {
        public static List<PondJob> Parse(string? json)
        {
            var outList = new List<PondJob>();
            if (string.IsNullOrWhiteSpace(json)) return outList;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                    return outList;
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    outList.Add(new PondJob
                    {
                        Status = StatusSnapshot.GetString(item, "status"),
                        Title = StatusSnapshot.GetString(item, "title"),
                        Artist = StatusSnapshot.GetString(item, "artist"),
                        Source = StatusSnapshot.GetString(item, "source"),
                        Error = StatusSnapshot.GetString(item, "error"),
                    });
                }
            }
            catch (JsonException) { }
            return outList;
        }
    }

    public static class PondStats
    {
        // library counts per source + top artists, from the same
        // track listing the daemon/browser use.
        public static List<string> Lines(IReadOnlyList<Track> tracks,
            int topArtists = 12)
        {
            var lines = new List<string>
            {
                tracks.Count + " tracks total",
            };
            foreach (var g in tracks
                .GroupBy(t => t.Source == "" ? "(unknown)" : t.Source)
                .OrderByDescending(g => g.Count()))
                lines.Add(g.Key + ": " + g.Count());
            lines.Add("top artists:");
            foreach (var g in tracks
                .Where(t => t.Artist != "")
                .GroupBy(t => t.Artist)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Take(topArtists))
                lines.Add("  " + g.Key + ": " + g.Count());
            return lines;
        }

        public static string InferSource(string url)
        {
            var u = (url ?? "").ToLowerInvariant();
            if (u.Contains("suno.com")) return "suno";
            if (u.Contains("soundcloud.com")) return "soundcloud";
            return "youtube";
        }
    }
}
