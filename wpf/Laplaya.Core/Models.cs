using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Laplaya.Core
{
    // artist renames: 888hgc is hgc (oz dec 17); ozmos is
    // canonical ożmøs (oz dec 18 -- api split 576+1 across
    // spellings). applied at every ingest (library parse,
    // status snapshot) so library/search/playlists/queue
    // show the canonical name even from cached or old api
    // data; mirrors go daemon renameArtist. old names still
    // work as search terms (NormalizeTerm + Fold).
    public static class ArtistNames
    {
        public static string Normalize(string? name)
        {
            var key = (name ?? "").Trim().ToLowerInvariant();
            return key == "888hgc" ? "hgc"
                : key == "ozmos" ? "ożmøs"
                : name ?? "";
        }

        public static string NormalizeTerm(string term) =>
            Normalize(term);

        // untypable display names (oz dec 18 2026 14:58
        // cst): "A N . K A L × B A D" must match typing
        // the soundcloud slug an-kal-x-bad (or ankal).
        // Fold keeps letters/digits only, diacritics
        // stripped, so spaces/punct/symbols never block
        // a match; haystacks also carry the account slug.
        public static string Fold(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var decomposed = text.Normalize(
                System.Text.NormalizationForm.FormD);
            var sb = new System.Text.StringBuilder();
            foreach (var ch in decomposed)
            {
                if (System.Globalization.CharUnicodeInfo
                        .GetUnicodeCategory(ch) ==
                    System.Globalization.UnicodeCategory
                        .NonSpacingMark)
                    continue;
                // letters with no FormD decomposition
                // (oz dec 18: ø in ożmøs must fold to o or
                // "ozmos" never matches the canonical name;
                // ż decomposes and is handled above).
                switch (char.ToLowerInvariant(ch))
                {
                    case 'ø': sb.Append('o'); continue;
                    case 'æ': sb.Append("ae"); continue;
                    case 'œ': sb.Append("oe"); continue;
                    case 'ß': sb.Append("ss"); continue;
                    case 'ð': sb.Append('d'); continue;
                    case 'þ': sb.Append("th"); continue;
                    case 'ł': sb.Append('l'); continue;
                    case 'đ': sb.Append('d'); continue;
                    case 'ħ': sb.Append('h'); continue;
                    case 'ı': sb.Append('i'); continue;
                    case 'ŋ': sb.Append('n'); continue;
                    case 'ŧ': sb.Append('t'); continue;
                    case 'ƒ': sb.Append('f'); continue;
                }
                if (char.IsLetterOrDigit(ch))
                    sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        public static bool TermMatches(string hay, string term)
        {
            if (term == "") return true;
            if (hay.IndexOf(term,
                    StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            var folded = Fold(term);
            return folded != "" && Fold(hay).Contains(folded);
        }

        public static bool AllTermsMatch(string hay,
            IEnumerable<string> terms)
        {
            foreach (var term in terms)
                if (!TermMatches(hay, term)) return false;
            return true;
        }
    }

    public sealed class Track
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        // soundcloud account slug; Artist is the display name
        // (oz dec 18, 2026). playlist ids/mine key on this.
        public string Account { get; set; } = "";
        public string AudioUrl { get; set; } = "";
        public double? DurationMs { get; set; }
        public string Source { get; set; } = "";
        public string SunoGroup { get; set; } = "";
        public string Album { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public int PlayCount { get; set; }

        public string AlbumText =>
            string.IsNullOrEmpty(Album) ? "" : "  · " + Album;

        public string Display =>
            string.IsNullOrEmpty(Artist) ? Title : Title + " — " + Artist;
    }

    public sealed class QueueItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        // per-track runtime (oz dec 21 2026): daemon sends
        // duration_ms on queue entries when the track's
        // catalog duration is known (same field/units as
        // Track.DurationMs); absent = unknown (m3u,
        // untimed station tracks, older daemons) and the
        // row shows --:--, never 0:00. present 0 is real.
        public double? DurationMs { get; set; }
    }

    // laplaya-status.json, written by the daemon ~1/s. parsing is
    // tolerant: missing/odd fields fall back, never throw.
    public sealed class StatusSnapshot
    {
        public bool Ok { get; set; }
        public bool Daemon { get; set; }
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string TrackId { get; set; } = "";
        public bool IsPlaying { get; set; }
        // daemon playback state: playing | paused | stopped |
        // empty (older daemons: ""). paused track is sticky.
        public string State { get; set; } = "";
        public double Position { get; set; }
        public double Duration { get; set; }
        public double Volume { get; set; } =
            ConfigResolver.DefaultVolume;
        public bool Muted { get; set; }
        public bool Shuffle { get; set; }
        public string Repeat { get; set; } = "off";
        public int QueuePosition { get; set; }
        public int QueueTotal { get; set; }
        public int Index { get; set; } = -1;
        public string ApiBase { get; set; } = "";
        public string ApiError { get; set; } = "";
        public string QueueName { get; set; } = "";
        // streaming (daemon dec 14 2026): playing but waiting on
        // network; position frozen daemon-side meanwhile.
        public bool Buffering { get; set; }
        public double BufferedSecs { get; set; }
        public string StreamKind { get; set; } = "";
        // bounded audio cache (dec 22 2026): current track
        // cache state ""|cached|pinned|pin-pending from
        // status audio_cache.current. bar renders it as
        // text, never color alone.
        public string AudioCacheCurrent { get; set; } = "";
        // station announcer contract (dec 17 2026): mode
        // stream|direct (older daemons: "" = direct); station
        // is the daemon's radio.json advertisement (phase/
        // label/current/next), null until first poll.
        public string Mode { get; set; } = "";
        public Player.StationSnapshot? Station { get; set; }
        // la.cast readout (docs/la-cast.md): tv name +
        // label (idle/youtube/<channel>/paused/
        // unreachable), last outcome. bar chip renders
        // the label text, never color alone. older
        // daemons: defaults (disabled-looking, hidden).
        public bool CastEnabled { get; set; }
        public bool CastKnown { get; set; }
        public string CastDevice { get; set; } = "";
        public string CastBase { get; set; } = "";
        public string CastLabel { get; set; } = "";
        public string CastLast { get; set; } = "";
        public string CastError { get; set; } = "";
        public string Message { get; set; } = "";
        // monotonic daemon counters (dec 14 flicker audit):
        // status_seq per write, queue_version per queue change.
        // 0 = older daemon, gates fall back to updated_at.
        public long StatusSeq { get; set; }
        public long QueueVersion { get; set; }
        // per-daemon-process epoch: seq/version restart from
        // small numbers when the daemon restarts, so gates must
        // not compare counters across boot ids (oz dec 14:
        // queue viewer stopped updating after daemon restarts)
        public string BootId { get; set; } = "";
        // engine + auth (dec 14 foreign-writer flicker): go
        // daemon stamps engine="go", boot_id, status_seq. the
        // retired ps1 daemon stamps none of them (and no queue
        // array); rust stamps engine="rust" only. a snapshot
        // with no boot_id and no seq is a legacy foreign writer
        // once a go snapshot has been seen -- gates ignore it.
        public string Engine { get; set; } = "";
        public long Pid { get; set; }
        // none | unknown | ok | expired (401; re-login prompt)
        public string AuthState { get; set; } = "";
        public bool IsLegacyForeign =>
            BootId == "" && StatusSeq == 0;
        public DateTimeOffset? UpdatedAt { get; set; }
        public List<QueueItem> Queue { get; set; } = new List<QueueItem>();
        // mcp dialogues (dec 14 2026, docs/mcp-dialogues.md):
        // pending approval/dialogue cards oldest-first (valid
        // schemas only -- malformed ones are refused at parse,
        // reasons in DialogueParseErrors) + last audit entries
        // for the live readout window. empty on older daemons.
        public List<PendingDialogue> PendingDialogues { get; set; } =
            new List<PendingDialogue>();
        // vault fill prompt notifications (dec 31 2026):
        // metadata only, la.vault renders; never cards.
        // empty on older daemons.
        public List<Hub.VaultPromptNotice> VaultPrompts
        { get; set; } = new List<Hub.VaultPromptNotice>();
        public List<string> VaultPromptParseErrors
        { get; set; } = new List<string>();
        // degraded-by-name readout (unpinned identity
        // closes the signed door; fan-out still works)
        public string VaultNotifyDegraded { get; set; } = "";
        public List<AuditEntry> AuditTail { get; set; } =
            new List<AuditEntry>();
        public List<string> DialogueParseErrors { get; set; } =
            new List<string>();
        // agent-presented views (dec 14 ~14:06): persistent
        // named panels, valid schemas only, reasons for
        // refused ones in ViewParseErrors
        public List<AgentView> Views { get; set; } =
            new List<AgentView>();
        public List<string> ViewParseErrors { get; set; } =
            new List<string>();
        // catalog advertisement (dec 14 ~14:16): present when
        // the daemon/renderer set grows past one; wpf speaks
        // laplaya-dialogue/v1 (AgentViews.CatalogId)
        public List<string> SupportedCatalogs { get; set; } =
            new List<string>();
        // approved hub lifecycle actions awaiting the shell
        // (dec 15 ~17:07: mcp hub_update/hub_reload, gated +
        // approved, daemon-queued). empty on older daemons.
        public List<HubAction> HubActions { get; set; } =
            new List<HubAction>();
        // holder/brain readout (docs/hot-swap.md): present
        // only when [hub] holder_enabled; process_split +
        // role "brain" is what lets hub_update trust the
        // in-place handoff. older daemons: defaults.
        public bool HolderProcessSplit { get; set; }
        public string HolderRole { get; set; } = "";
        public long HolderGeneration { get; set; }
        public List<string> HubActionParseErrors { get; set; } =
            new List<string>();

        public static StatusSnapshot? Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return null;
                var s = new StatusSnapshot
                {
                    Ok = GetBool(r, "ok"),
                    Daemon = GetBool(r, "daemon"),
                    Title = GetString(r, "title"),
                    Artist = ArtistNames.Normalize(GetString(r, "artist")),
                    TrackId = GetString(r, "track_id"),
                    IsPlaying = GetBool(r, "is_playing"),
                    State = GetString(r, "state"),
                    Position = GetDouble(r, "position"),
                    Duration = GetDouble(r, "duration"),
                    Volume = Clamp01(GetDouble(r, "volume",
                        ConfigResolver.DefaultVolume)),
                    Muted = GetBool(r, "muted"),
                    Shuffle = GetBool(r, "shuffle"),
                    Repeat = GetString(r, "repeat", "off"),
                    QueuePosition = (int)GetDouble(r, "queue_position"),
                    QueueTotal = (int)GetDouble(r, "queue_total"),
                    Index = (int)GetDouble(r, "index", -1),
                    ApiBase = GetString(r, "api_base"),
                    ApiError = GetString(r, "api_error"),
                    QueueName = GetString(r, "queue_name"),
                    Buffering = GetBool(r, "buffering"),
                    BufferedSecs = GetDouble(r, "buffered_secs"),
                    StreamKind = GetString(r, "stream_kind"),
                    AudioCacheCurrent =
                        r.TryGetProperty("audio_cache", out var ac) &&
                        ac.ValueKind == JsonValueKind.Object
                            ? GetString(ac, "current") : "",
                    Mode = GetString(r, "mode"),
                    Message = GetString(r, "message"),
                    StatusSeq = (long)GetDouble(r, "status_seq"),
                    QueueVersion = (long)GetDouble(r, "queue_version"),
                    BootId = GetString(r, "boot_id"),
                    Engine = GetString(r, "engine"),
                    Pid = (long)GetDouble(r, "pid"),
                    AuthState = GetString(r, "auth_state"),
                };
                var upd = GetString(r, "updated_at");
                if (DateTimeOffset.TryParse(upd, out var dto)) s.UpdatedAt = dto;
                if (r.TryGetProperty("queue", out var q) && q.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in q.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        var qi = new QueueItem
                        {
                            Id = GetString(item, "id"),
                            Title = GetString(item, "title"),
                            Artist = ArtistNames.Normalize(GetString(item, "artist")),
                        };
                        if (item.TryGetProperty("duration_ms",
                                out var qd) &&
                            qd.ValueKind == JsonValueKind.Number &&
                            qd.TryGetDouble(out var qms))
                            qi.DurationMs = qms;
                        s.Queue.Add(qi);
                    }
                }
                s.PendingDialogues =
                    Dialogue.ParsePending(r, s.DialogueParseErrors);
                s.VaultPrompts = Hub.VaultPrompt.Parse(
                    r, s.VaultPromptParseErrors);
                if (r.TryGetProperty("vault_notify",
                        out var vn) &&
                    vn.ValueKind == JsonValueKind.Object)
                    s.VaultNotifyDegraded =
                        GetString(vn, "degraded");
                s.AuditTail = Dialogue.ParseAuditTail(r);
                s.Views = AgentViews.Parse(r, s.ViewParseErrors);
                s.HubActions = HubAction.Parse(r, s.HubActionParseErrors);
                if (r.TryGetProperty("holder", out var holder) &&
                    holder.ValueKind == JsonValueKind.Object)
                {
                    s.HolderProcessSplit =
                        GetBool(holder, "process_split");
                    s.HolderRole = GetString(holder, "role");
                    s.HolderGeneration =
                        (long)GetDouble(holder, "generation");
                }
                if (r.TryGetProperty("supported_catalogs", out var cats) &&
                    cats.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in cats.EnumerateArray())
                        if (c.ValueKind == JsonValueKind.String)
                            s.SupportedCatalogs.Add(c.GetString() ?? "");
                }
                if (r.TryGetProperty("station", out var stn) &&
                    stn.ValueKind == JsonValueKind.Object)
                {
                    var station = new Player.StationSnapshot
                    {
                        Phase = GetString(stn, "phase"),
                        Label = GetString(stn, "label"),
                        PendingAction =
                            GetString(stn, "pending_action"),
                        Error = GetString(stn, "error"),
                    };
                    if (stn.TryGetProperty("current", out var cur) &&
                        cur.ValueKind == JsonValueKind.Object)
                    {
                        station.CurrentTitle = GetString(cur, "title");
                        station.CurrentArtist = ArtistNames.Normalize(
                            GetString(cur, "artist"));
                    }
                    if (stn.TryGetProperty("next", out var nxt) &&
                        nxt.ValueKind == JsonValueKind.Object)
                    {
                        station.NextTitle = GetString(nxt, "title");
                        station.NextArtist = ArtistNames.Normalize(
                            GetString(nxt, "artist"));
                    }
                    s.Station = station;
                }
                if (r.TryGetProperty("cast", out var cast) &&
                    cast.ValueKind == JsonValueKind.Object)
                {
                    s.CastEnabled = GetBool(cast, "enabled");
                    s.CastKnown = GetBool(cast, "known");
                    s.CastDevice = GetString(cast, "device");
                    s.CastBase = GetString(cast, "base");
                    s.CastLabel = GetString(cast, "label");
                    s.CastLast = GetString(cast, "last");
                    s.CastError = GetString(cast, "error");
                }
                if (s.Repeat != "all" && s.Repeat != "one") s.Repeat = "off";
                return s;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        internal static string GetString(JsonElement o, string name, string fallback = "")
        {
            if (o.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.String) return v.GetString() ?? fallback;
                if (v.ValueKind == JsonValueKind.Number) return v.GetRawText();
            }
            return fallback;
        }

        internal static bool GetBool(JsonElement o, string name, bool fallback = false)
        {
            if (o.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.True) return true;
                if (v.ValueKind == JsonValueKind.False) return false;
            }
            return fallback;
        }

        internal static double GetDouble(JsonElement o, string name, double fallback = 0)
        {
            if (o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
                v.TryGetDouble(out var d))
                return d;
            return fallback;
        }

        internal static int GetInt(JsonElement o, string name, int fallback = 0)
        {
            if (o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
                v.TryGetInt32(out var n))
                return n;
            return fallback;
        }

        internal static double Clamp01(double v) => Math.Min(1, Math.Max(0, v));
    }

    public static class Library
    {
        // data-cache.json / data.json: array of tracks, or an object
        // wrapping one under tracks/data/items. tolerant, never throws.
        public static List<Track> ParseTracks(string? json)
        {
            var outList = new List<Track>();
            if (string.IsNullOrWhiteSpace(json)) return outList;
            try
            {
                using var doc = JsonDocument.Parse(json);
                JsonElement arr = default;
                bool found = false;
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    arr = doc.RootElement;
                    found = true;
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var key in new[] { "tracks", "data", "items", "results" })
                    {
                        if (doc.RootElement.TryGetProperty(key, out var v) &&
                            v.ValueKind == JsonValueKind.Array)
                        {
                            arr = v;
                            found = true;
                            break;
                        }
                    }
                }
                if (!found) return outList;
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var t = new Track
                    {
                        Id = StatusSnapshot.GetString(item, "id"),
                        Title = StatusSnapshot.GetString(item, "title"),
                        Artist = ArtistNames.Normalize(
                            StatusSnapshot.GetString(item, "artist")),
                        Account = StatusSnapshot.GetString(item, "account"),
                        AudioUrl = StatusSnapshot.GetString(item, "audio_url"),
                        Source = StatusSnapshot.GetString(item, "source"),
                        SunoGroup = StatusSnapshot.GetString(item, "suno_group"),
                        Album = StatusSnapshot.GetString(item, "album"),
                        CreatedAt = StatusSnapshot.GetString(item, "created_at"),
                    };
                    if (item.TryGetProperty("play_count", out var pc) &&
                        pc.ValueKind == JsonValueKind.Number &&
                        pc.TryGetInt32(out var plays))
                        t.PlayCount = plays;
                    if (item.TryGetProperty("duration_ms", out var d) &&
                        d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var ms))
                        t.DurationMs = ms;
                    if (t.Id != "") outList.Add(t);
                }
            }
            catch (JsonException)
            {
                // partial/corrupt cache: caller falls back to network
            }
            return outList;
        }

        // every whitespace term must appear in "title artist",
        // case-insensitive. mirrors go player.FilterLibrary.
        public static List<Track> Filter(IReadOnlyList<Track> tracks, string? query, int cap = 200)
        {
            var outList = new List<Track>();
            var terms = (query ?? "").ToLowerInvariant()
                .Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(ArtistNames.NormalizeTerm).ToArray();
            foreach (var t in tracks)
            {
                if (terms.Length > 0)
                {
                    var hay = t.Title + " " + t.Artist + " " + t.Account; // slug searchable, fold-matched
                    if (!ArtistNames.AllTermsMatch(hay, terms))
                        continue;
                }
                outList.Add(t);
                if (outList.Count >= cap) break;
            }
            return outList;
        }
    }

    public static class AuthResponse
    {
        // POST {api}/auth {"passcode":...} -> {"token":...}
        public static string? ParseToken(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
                var token = StatusSnapshot.GetString(doc.RootElement, "token");
                return token == "" ? null : token;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static string BuildRequestBody(string passcode)
        {
            return JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["passcode"] = passcode ?? "",
            });
        }
    }
}
