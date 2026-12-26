using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core.Hub
{
    // approval history lookback (docs/approval-history.md,
    // oz dec 17 2026 01:01 cst): api append-only ledger
    // synced by the daemon into a local cache, merged with
    // local audit. pure half: entry model + verb payload
    // parse + row text. read-only -- no answer surface.
    public sealed class ApprovalHistoryEntry
    {
        public long Seq { get; set; }
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Class { get; set; } = "";
        public string Title { get; set; } = "";
        public string ScopeSummary { get; set; } = "";
        public string Origin { get; set; } = "";
        public string RequestedAt { get; set; } = "";
        public string ResolvedAt { get; set; } = "";
        public string Resolution { get; set; } = "";
        public string AnsweredVia { get; set; } = "";
        public string DedupeKey { get; set; } = "";
        public int AskCount { get; set; }
        public string Source { get; set; } = "";

        public string RowText()
        {
            var parts = new List<string>();
            var when = ResolvedAt != "" ? ResolvedAt
                : RequestedAt;
            if (DateTimeOffset.TryParse(when, out var ts))
                parts.Add(ts.ToLocalTime()
                    .ToString("MM-dd HH:mm"));
            if (Resolution != "") parts.Add(Resolution);
            if (Kind != "") parts.Add(Kind);
            parts.Add(Title != "" ? Title : Id);
            if (AnsweredVia != "")
                parts.Add("via " + AnsweredVia);
            if (AskCount > 1)
                parts.Add("asked \u00d7" + AskCount);
            if (Source != "") parts.Add(Source);
            return string.Join(" · ", parts);
        }

        public string DetailText()
        {
            var lines = new List<string>();
            if (ScopeSummary != "") lines.Add(ScopeSummary);
            if (Class != "") lines.Add("class " + Class);
            if (Origin != "") lines.Add("from " + Origin);
            if (RequestedAt != "")
                lines.Add("requested " + RequestedAt);
            if (ResolvedAt != "")
                lines.Add("resolved " + ResolvedAt +
                    (Resolution != ""
                        ? " · " + Resolution : ""));
            if (AskCount > 0)
                lines.Add("asked " + AskCount +
                    (AskCount == 1 ? " time" : " times"));
            if (DedupeKey != "")
                lines.Add("dedupe key " + DedupeKey);
            lines.Add("id " + Id + " · source " + Source);
            return string.Join("\n", lines);
        }
    }

    public sealed class ApprovalHistoryPage
    {
        public List<ApprovalHistoryEntry> Entries { get; } =
            new List<ApprovalHistoryEntry>();
        public string NextBefore { get; set; } = "";
        public string SyncStatus { get; set; } = "";
    }

    public static class ApprovalHistory
    {
        public const string Verb = "approval-history";

        public static JsonObject Args(int limit, string before,
            string kind, string resolution, bool refresh) =>
            new JsonObject
            {
                ["limit"] = limit,
                ["before"] = before,
                ["kind"] = kind,
                ["resolution"] = resolution,
                ["refresh"] = refresh,
            };

        public static ApprovalHistoryPage Parse(string raw)
        {
            var page = new ApprovalHistoryPage();
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                // protocol wraps daemon result; tolerate both
                if (root.TryGetProperty("result", out var r) &&
                    r.ValueKind == JsonValueKind.Object)
                    root = r;
                if (root.TryGetProperty("entries", out var arr) &&
                    arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                        page.Entries.Add(ParseEntry(el));
                }
                page.NextBefore = Str(root, "next_before");
                if (root.TryGetProperty("sync", out var sync))
                {
                    var cached = sync.TryGetProperty("cached",
                        out var c) ? c.GetRawText() : "?";
                    var err = Str(sync, "last_error");
                    var last = Str(sync, "last_sync");
                    page.SyncStatus = err != ""
                        ? "offline/cache · " + cached +
                          " ledger entries · " + err
                        : "synced " + last + " · " + cached +
                          " ledger entries";
                }
            }
            catch (JsonException) { }
            return page;
        }

        private static ApprovalHistoryEntry ParseEntry(
            JsonElement el) => new ApprovalHistoryEntry
        {
            Seq = el.TryGetProperty("seq", out var s) &&
                s.ValueKind == JsonValueKind.Number
                ? s.GetInt64() : 0,
            Id = Str(el, "id"),
            Kind = Str(el, "kind"),
            Class = Str(el, "class"),
            Title = Str(el, "title"),
            ScopeSummary = Str(el, "scope_summary"),
            Origin = Str(el, "origin"),
            RequestedAt = Str(el, "requested_at"),
            ResolvedAt = Str(el, "resolved_at"),
            Resolution = Str(el, "resolution"),
            AnsweredVia = Str(el, "answered_via"),
            DedupeKey = Str(el, "dedupe_key"),
            AskCount = el.TryGetProperty("ask_count",
                out var ac) &&
                ac.ValueKind == JsonValueKind.Number
                ? ac.GetInt32() : 0,
            Source = Str(el, "source"),
        };

        private static string Str(JsonElement el, string key) =>
            el.ValueKind == JsonValueKind.Object &&
            el.TryGetProperty(key, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";
    }
}
