using System;

namespace Laplaya.Core
{
    // per-artifact versioning (docs/module-feed.md, oz dec
    // 19 2026: "la.pet is totally not on build 272. each
    // artifact should have its own build history").
    // every shippable component -- daemon, shell,
    // module:<id> -- owns a semver <base>.<build> where
    // build counts only commits touching that component's
    // inputs (deploy/component_versions.py in ci). the
    // informational stamp is
    //   <semver>+build.<build>.<input-sha7>
    // and the shell's stamp alone appends .snapshot.<n>:
    // the global ci run number, kept only as the feed
    // snapshot id the updater gates freshness on. the
    // snapshot is never a component version and never
    // displayed as one. pre-scheme stamps
    // (0.1.0+build.<snapshot>.<sha>) parse with build =
    // snapshot, so old installs still compare correctly.
    public sealed class ComponentVersion
    {
        public string Semver { get; set; } = "";
        // the component's own build counter (0 = unknown /
        // dev build with no stamp).
        public int Build { get; set; }
        // feed snapshot the artifact shipped in; shell
        // stamps only, 0 elsewhere.
        public int Snapshot { get; set; }
        public string InputSha { get; set; } = "";
        public string Raw { get; set; } = "";

        public bool IsStamped => Build > 0;

        // "0.3.8 (build 8)" -- what ui/diagnostics show.
        // the snapshot and input sha stay out of the
        // display; they are provenance, not identity.
        public string Display => IsStamped
            ? Semver + " (build " + Build + ")"
            : Raw == "" ? "?" : Raw;

        public static ComponentVersion Parse(string? raw)
        {
            var v = new ComponentVersion
            {
                Raw = (raw ?? "").Trim(),
            };
            if (v.Raw == "") return v;
            var plus = v.Raw.IndexOf('+');
            v.Semver = plus < 0
                ? v.Raw : v.Raw.Substring(0, plus);
            if (plus < 0) return v;
            var parts = v.Raw.Substring(plus + 1).Split('.');
            for (var i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "build" &&
                    i + 1 < parts.Length &&
                    int.TryParse(parts[i + 1], out var build))
                {
                    v.Build = build;
                    if (i + 2 < parts.Length &&
                        parts[i + 2] != "snapshot")
                        v.InputSha = parts[i + 2];
                }
                else if (parts[i] == "snapshot" &&
                    i + 1 < parts.Length &&
                    int.TryParse(parts[i + 1], out var snap))
                {
                    v.Snapshot = snap;
                }
            }
            return v;
        }

        public static string DisplayOf(string? raw) =>
            Parse(raw).Display;

        // the .net sdk appends .<full-source-sha> to
        // InformationalVersion by default
        // (IncludeSourceRevisionInInformationalVersion),
        // so an assembly stamp reads
        // 0.3.11+build.11.204d340.<40-hex> while
        // module.json carries 0.3.11+build.11.204d340.
        // same artifact, two spellings (oz dec 19 2026:
        // pet active on fallback 1.0.0, last_error version
        // mismatch). normalize strips the sdk suffix;
        // csproj also pins it off so stamps are born equal.
        public static string NormalizeStamp(string? raw)
        {
            var v = (raw ?? "").Trim();
            var dot = v.LastIndexOf('.');
            if (dot > 0)
            {
                var tail = v.Substring(dot + 1);
                if (tail.Length == 40 && IsHex(tail))
                    return v.Substring(0, dot);
            }
            return v;
        }

        private static bool IsHex(string s)
        {
            foreach (var c in s)
                if (!((c >= '0' && c <= '9') ||
                      (c >= 'a' && c <= 'f') ||
                      (c >= 'A' && c <= 'F')))
                    return false;
            return s.Length > 0;
        }

        // stamp equality across spellings: normalized
        // exact, or same semver+build with input shas in
        // prefix relation (sha7 vs full). different build
        // or semver never matches -- drift still refused.
        public static bool StampsMatch(string? a, string? b)
        {
            var na = NormalizeStamp(a);
            var nb = NormalizeStamp(b);
            if (string.Equals(na, nb,
                    StringComparison.OrdinalIgnoreCase))
                return na != "";
            var pa = Parse(na);
            var pb = Parse(nb);
            if (!pa.IsStamped || !pb.IsStamped) return false;
            if (pa.Semver != pb.Semver ||
                pa.Build != pb.Build) return false;
            if (pa.InputSha == "" || pb.InputSha == "")
                return true;
            return pa.InputSha.StartsWith(pb.InputSha,
                       StringComparison.OrdinalIgnoreCase) ||
                   pb.InputSha.StartsWith(pa.InputSha,
                       StringComparison.OrdinalIgnoreCase);
        }

        // updater freshness identity: the snapshot when the
        // stamp carries one, else the legacy build number
        // (which WAS the snapshot pre-scheme). never the
        // component build -- shell build 206 in snapshot
        // 273 is current, not 67 builds behind.
        public int Freshness =>
            Snapshot > 0 ? Snapshot : Build;
    }
}
