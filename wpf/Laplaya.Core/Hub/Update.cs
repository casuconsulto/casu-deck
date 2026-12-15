using System;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // self-update (oz dec 14 2026: redownload/extract/kill/copy/
    // relaunch every build is pain). ci publishes a rolling
    // `edge` github release: laplaya-wpf.zip + version.json +
    // sha256. version identity is the ci run number ("build"),
    // embedded in the wpf assembly informational version as
    // 0.1.0+build.<n>.<sha>. pure logic here, io in
    // Services/UpdateService.cs.
    public sealed class UpdateInfo
    {
        public int Build { get; set; }
        public string Version { get; set; } = "";
        public string Sha { get; set; } = "";
        public string ZipUrl { get; set; } = "";
        public string ZipSha256 { get; set; } = "";
        public string PublishedAt { get; set; } = "";

        public static UpdateInfo? Parse(string json)
        {
            try
            {
                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null) return null;
                string S(string key) =>
                    node[key]?.GetValue<string>() ?? "";
                int build = 0;
                var b = node["build"];
                if (b != null)
                {
                    try { build = b.GetValue<int>(); }
                    catch { int.TryParse(b.ToString(), out build); }
                }
                var info = new UpdateInfo
                {
                    Build = build,
                    Version = S("version"),
                    Sha = S("sha"),
                    ZipUrl = S("zip_url"),
                    ZipSha256 = S("zip_sha256").Trim().ToLowerInvariant(),
                    PublishedAt = S("published_at"),
                };
                if (info.Build <= 0 || info.ZipUrl == "") return null;
                return info;
            }
            catch { return null; }
        }

        public string Describe() =>
            "build " + Build +
            (Sha == "" ? "" : " (" + Sha + ")") +
            (PublishedAt == "" ? "" : ", " + PublishedAt);
    }

    public static class UpdateMath
    {
        // "0.1.0+build.123.abc1234" -> 123. anything else
        // (dev builds, pre-updater installs) -> 0, so any
        // published build counts as newer exactly once.
        public static int ParseBuild(string? informationalVersion)
        {
            if (string.IsNullOrEmpty(informationalVersion)) return 0;
            var plus = informationalVersion.IndexOf('+');
            if (plus < 0) return 0;
            foreach (var part in informationalVersion
                         .Substring(plus + 1).Split('.'))
            {
                // parts: build, <n>, <sha>
                if (int.TryParse(part, out var n) && n > 0) return n;
            }
            return 0;
        }

        public static bool IsNewer(int currentBuild, UpdateInfo? info) =>
            info != null && info.Build > currentBuild;

        public static bool Sha256Matches(string expectedHex, string actualHex) =>
            expectedHex != "" &&
            string.Equals(expectedHex.Trim(), actualHex.Trim(),
                StringComparison.OrdinalIgnoreCase);

        // files the updater may overwrite in the install dir.
        // the live ini (token/config), logs and backups are
        // never touched -- config survives every update.
        public static bool ShouldCopy(string relativePath)
        {
            var name = relativePath.Replace('\\', '/');
            var leaf = name.Substring(name.LastIndexOf('/') + 1)
                .ToLowerInvariant();
            if (leaf == "laplaya-remote.ini") return false;
            if (leaf.EndsWith(".log")) return false;
            if (leaf.EndsWith(".bak")) return false;
            if (leaf == "version.json") return false;
            return true;
        }
    }
}
