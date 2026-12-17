using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // la.irc notifications (oz dec 16 2026 15:32 cst:
    // "configurable irc notifications per channel, with
    // options for all, notify only, pattern matching, etc").
    // pure matcher + settings + coalescer; the window owns
    // toasts. modes per conversation:
    //   off       never toast
    //   mentions  nick mention in a channel; any dm message
    //   all       every chat line
    //   patterns  pattern list (global + per-conversation);
    //             mentions included too unless the
    //             patterns_mentions toggle is off
    // defaults: channel mentions, dm all. a global default
    // (channel / dm separately) sits between the built-in
    // default and a per-conversation override.
    // persistence: one ini key, [bouncer] notify.json --
    // conversation ids contain ':'/'#' and pattern text is
    // arbitrary, so per-key ini would need escaping games;
    // one json value is atomic and honest. hand-editable.
    public enum IrcNotifyMode { Off, Mentions, All, Patterns }

    public sealed class IrcNotifySettings
    {
        public IrcNotifyMode? DefaultChannel { get; set; }
        public IrcNotifyMode? DefaultDm { get; set; }
        public bool PatternsIncludeMentions { get; set; } = true;
        public Dictionary<string, IrcNotifyMode> Modes { get; } =
            new Dictionary<string, IrcNotifyMode>();
        public List<string> GlobalPatterns { get; } =
            new List<string>();
        public Dictionary<string, List<string>> Patterns { get; } =
            new Dictionary<string, List<string>>();

        public IrcNotifyMode ResolveMode(string conversation,
            bool dm)
        {
            if (Modes.TryGetValue(conversation, out var mode))
                return mode;
            if (dm)
                return DefaultDm ?? IrcNotifyMode.All;
            return DefaultChannel ?? IrcNotifyMode.Mentions;
        }

        public bool HasOverride(string conversation) =>
            Modes.ContainsKey(conversation);

        public List<string> PatternsFor(string conversation)
        {
            var all = new List<string>(GlobalPatterns);
            if (Patterns.TryGetValue(conversation, out var own))
                all.AddRange(own);
            return all;
        }

        public static string ModeName(IrcNotifyMode mode) =>
            mode.ToString().ToLowerInvariant();

        public static bool TryParseMode(string? text,
            out IrcNotifyMode mode)
        {
            mode = IrcNotifyMode.Mentions;
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "off": case "none":
                    mode = IrcNotifyMode.Off; return true;
                case "mentions": case "mention":
                case "notify": case "notify-only":
                    mode = IrcNotifyMode.Mentions; return true;
                case "all":
                    mode = IrcNotifyMode.All; return true;
                case "patterns": case "pattern":
                    mode = IrcNotifyMode.Patterns; return true;
                default: return false;
            }
        }

        public static IrcNotifyMode Cycle(IrcNotifyMode mode) =>
            mode switch
            {
                IrcNotifyMode.Mentions => IrcNotifyMode.All,
                IrcNotifyMode.All => IrcNotifyMode.Patterns,
                IrcNotifyMode.Patterns => IrcNotifyMode.Off,
                _ => IrcNotifyMode.Mentions,
            };

        // ---- json persistence (tolerant parse: junk ->
        // defaults, never a crash on hand-edited ini) ----

        public string ToJson()
        {
            var doc = new Dictionary<string, object?>
            {
                ["default_channel"] = DefaultChannel == null
                    ? null : ModeName(DefaultChannel.Value),
                ["default_dm"] = DefaultDm == null
                    ? null : ModeName(DefaultDm.Value),
                ["patterns_mentions"] = PatternsIncludeMentions,
                ["modes"] = Modes.ToDictionary(
                    kv => kv.Key, kv => ModeName(kv.Value)),
                ["global_patterns"] = GlobalPatterns,
                ["patterns"] = Patterns,
            };
            return JsonSerializer.Serialize(doc);
        }

        public static IrcNotifySettings Parse(string? json)
        {
            var s = new IrcNotifySettings();
            if (string.IsNullOrWhiteSpace(json)) return s;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object)
                    return s;
                if (r.TryGetProperty("default_channel",
                        out var dc) &&
                    dc.ValueKind == JsonValueKind.String &&
                    TryParseMode(dc.GetString(), out var dcm))
                    s.DefaultChannel = dcm;
                if (r.TryGetProperty("default_dm", out var dd) &&
                    dd.ValueKind == JsonValueKind.String &&
                    TryParseMode(dd.GetString(), out var ddm))
                    s.DefaultDm = ddm;
                if (r.TryGetProperty("patterns_mentions",
                        out var pm) &&
                    (pm.ValueKind == JsonValueKind.True ||
                     pm.ValueKind == JsonValueKind.False))
                    s.PatternsIncludeMentions =
                        pm.GetBoolean();
                if (r.TryGetProperty("modes", out var modes) &&
                    modes.ValueKind == JsonValueKind.Object)
                    foreach (var p in modes.EnumerateObject())
                        if (p.Value.ValueKind ==
                                JsonValueKind.String &&
                            TryParseMode(p.Value.GetString(),
                                out var m))
                            s.Modes[p.Name] = m;
                if (r.TryGetProperty("global_patterns",
                        out var gp))
                    s.GlobalPatterns.AddRange(StringList(gp));
                if (r.TryGetProperty("patterns", out var pats) &&
                    pats.ValueKind == JsonValueKind.Object)
                    foreach (var p in pats.EnumerateObject())
                    {
                        var list = StringList(p.Value);
                        if (list.Count > 0)
                            s.Patterns[p.Name] = list;
                    }
            }
            catch (JsonException) { return new IrcNotifySettings(); }
            return s;
        }

        // stored lists migrate on load (oz dec 16 23:57
        // cst): a multiline entry (old one-per-line editor
        // / hand-edited json) splits into one pattern per
        // line, legacy "re:x" becomes "/x/", duplicates
        // collapse keeping first-seen order. invalid
        // entries survive migration (matcher ignores them,
        // editor shows them removable) -- migration never
        // silently drops a user's pattern.
        private static List<string> StringList(JsonElement el)
        {
            var list = new List<string>();
            if (el.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in el.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String)
                    foreach (var line in (item.GetString() ?? "")
                        .Split('\n'))
                    {
                        var v = IrcNotifyPattern
                            .Canonicalize(line);
                        if (v != "" && !list.Contains(v))
                            list.Add(v);
                    }
            return list;
        }
    }

    // one user pattern (oz dec 16 23:57 cst): plain text
    // = substring, case-insensitive; wrapped in slashes
    // "/.../" = regex, no mode flag/prefix to remember.
    // legacy "re:..." still parses (migration canonicalizes
    // it to "/.../"). regex is timeout-guarded; an invalid
    // pattern is reported, never thrown at the matcher.
    public sealed class IrcNotifyPattern
    {
        public string Raw { get; private set; } = "";
        public bool IsRegex { get; private set; }
        public bool Valid { get; private set; } = true;
        public string Error { get; private set; } = "";
        private Regex? _regex;

        // canonical stored form: trim; legacy re:x -> /x/;
        // /x/i -> /x/ (matching is always case-insensitive)
        public static string Canonicalize(string? raw)
        {
            var v = (raw ?? "").Trim();
            if (v.StartsWith("re:",
                    StringComparison.OrdinalIgnoreCase))
                return "/" + v.Substring(3).Trim() + "/";
            if (v.Length > 2 && v[0] == '/' &&
                (v.EndsWith("/i",
                    StringComparison.OrdinalIgnoreCase)))
                return v.Substring(0, v.Length - 1);
            return v;
        }

        public static IrcNotifyPattern Parse(string raw)
        {
            var p = new IrcNotifyPattern
                { Raw = Canonicalize(raw) };
            var body = p.Raw;
            if (body == "")
            {
                p.Valid = false;
                p.Error = "empty pattern";
                return p;
            }
            if (body[0] == '/')
            {
                p.IsRegex = true;
                if (body.Length < 2 ||
                    body[body.Length - 1] != '/')
                {
                    p.Valid = false;
                    p.Error =
                        "regex needs a closing / — /like this/";
                    return p;
                }
                body = body.Substring(1, body.Length - 2);
                if (body == "")
                {
                    p.Valid = false;
                    p.Error = "empty regex";
                    return p;
                }
                try
                {
                    p._regex = new Regex(body,
                        RegexOptions.IgnoreCase |
                        RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(100));
                }
                catch (ArgumentException ex)
                {
                    p.Valid = false;
                    p.Error = ex.Message;
                }
            }
            return p;
        }

        public bool Matches(string haystack)
        {
            if (!Valid || haystack == "") return false;
            if (!IsRegex)
                return haystack.IndexOf(Raw,
                    StringComparison.OrdinalIgnoreCase) >= 0;
            try { return _regex!.IsMatch(haystack); }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    // chip-list editing (oz dec 16 23:57 cst: one pattern
    // at a time, type + enter adds, remove per pattern).
    // pure so the window only renders; validation and
    // dedupe live here, not in click handlers.
    public static class IrcNotifyPatternList
    {
        // returns error text, "" when added (or already
        // present -- re-adding is a no-op, not an error)
        public static string TryAdd(List<string> list,
            string raw)
        {
            var pattern = IrcNotifyPattern.Parse(raw);
            if (!pattern.Valid) return pattern.Error;
            if (!list.Contains(pattern.Raw))
                list.Add(pattern.Raw);
            return "";
        }

        public static bool Remove(List<string> list,
            string raw) =>
            list.Remove(IrcNotifyPattern.Canonicalize(raw));
    }

    public sealed class IrcNotifyDecision
    {
        public bool Notify { get; set; }
        public bool IsMention { get; set; }
        // mention | dm | all | pattern | "" (no notify)
        public string Reason { get; set; } = "";
        public string MatchedPattern { get; set; } = "";
    }

    // user scoping for notifications (oz dec 16 21:54
    // cst: toasts for [0] though oz gets no messages from
    // [0] -- tacitus-instance conversations were leaking
    // into oz notify through the f31 mirror envelopes,
    // which the window fed to the matcher unscoped).
    // rule: no notifications for tacitus conversations
    // unless [bouncer] notify.tacitus=true (default
    // false); the tacitus view is not switchable, so a
    // foreign conversation is never oz's to toast about
    // by default. unknown own user proves nothing: a
    // conversation owned by anyone else does not notify.
    public static class IrcNotifyScope
    {
        public const string TacitusUser = "tacitus";

        // owner account of a conversation id
        // (irc:<user>:<server>:<target>); "" = legacy id
        // (the default account) or unparseable
        public static string OwnerOf(string conversationId)
        {
            return IrcLayoutDoc.TrySplitEntryId(
                conversationId, out var user, out _, out _)
                ? user : "";
        }

        public static bool IsForeign(string conversationId,
            string? envelopeUser, string ownUser)
        {
            var owner = OwnerOf(conversationId);
            if (owner == "") owner = envelopeUser ?? "";
            if (owner == "") return false;
            // own user unknown: any named owner is
            // unproven, treat as foreign for notify/unread
            return ownUser == "" || owner != ownUser;
        }

        public static bool ShouldNotify(
            string conversationId, string envelopeUser,
            string ownUser, bool notifyTacitus)
        {
            var owner = OwnerOf(conversationId);
            if (owner == "") owner = envelopeUser ?? "";
            if (owner == TacitusUser &&
                ownUser != TacitusUser)
                return notifyTacitus;
            return !IsForeign(conversationId, envelopeUser,
                ownUser);
        }
    }

    public static class IrcNotifyMatcher
    {
        // live = arrived on the ws after the hello watermark
        // AND timestamped around/after connect. resume replay
        // of messages missed while disconnected carries old
        // timestamps, so it never toasts; history/backfill
        // never reaches the matcher at all (window only feeds
        // live event envelopes).
        public static bool IsLive(long seq, long watermarkSeq,
            double messageTs, double connectUnix)
        {
            if (seq <= watermarkSeq) return false;
            // 15s slack for clock skew between daemon + deck
            return messageTs >= connectUnix - 15;
        }

        // nick variants: the nick itself plus the bouncer
        // user, and trailing-decoration trims (oz_ -> oz)
        public static List<string> NickVariants(
            params string[] names)
        {
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            foreach (var name in names)
            {
                var n = (name ?? "").Trim();
                if (n == "") continue;
                if (seen.Add(n)) list.Add(n);
                var trimmed = n.TrimEnd('_', '-', '|', '^', '`');
                if (trimmed != "" && seen.Add(trimmed))
                    list.Add(trimmed);
            }
            return list;
        }

        // word-boundary mention: "oz:" "hey oz" "(oz)" match,
        // "ozmos" / "frozen" do not. nick chars that are
        // regex-special are escaped.
        public static bool MentionsNick(string plainText,
            IEnumerable<string> nickVariants)
        {
            if (plainText == "") return false;
            foreach (var nick in nickVariants)
            {
                if (nick == "") continue;
                var re = new Regex(
                    @"(?<![A-Za-z0-9_\-])" +
                    Regex.Escape(nick) +
                    @"(?![A-Za-z0-9_\-])",
                    RegexOptions.IgnoreCase |
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100));
                try
                {
                    if (re.IsMatch(plainText)) return true;
                }
                catch (RegexMatchTimeoutException) { }
            }
            return false;
        }

        // the decision. focused = this conversation is
        // selected in the visible panel (already being read;
        // unread logic is the state's business, untouched).
        // art summaries ride the same rules on their summary
        // text: one envelope, at most one toast.
        public static IrcNotifyDecision Decide(
            IrcNotifySettings settings, string conversation,
            bool dm, IrcMessage message,
            IEnumerable<string> nickVariants, bool focused,
            bool live)
        {
            var d = new IrcNotifyDecision();
            if (!live || focused) return d;
            if (!message.IsChat && !message.IsArt) return d;
            if (message.Echo) return d;
            var plain = IrcFormat.PlainText(message.Text);
            // own messages never toast, echo flag or not
            foreach (var nick in nickVariants)
                if (string.Equals(message.Nick, nick,
                        StringComparison.OrdinalIgnoreCase))
                    return d;
            d.IsMention = dm ||
                MentionsNick(plain, nickVariants);
            var mode = settings.ResolveMode(conversation, dm);
            switch (mode)
            {
                case IrcNotifyMode.Off:
                    return d;
                case IrcNotifyMode.All:
                    d.Notify = true;
                    d.Reason = dm ? "dm" : "all";
                    return d;
                case IrcNotifyMode.Mentions:
                    if (d.IsMention)
                    {
                        d.Notify = true;
                        d.Reason = dm ? "dm" : "mention";
                    }
                    return d;
                case IrcNotifyMode.Patterns:
                    if (d.IsMention &&
                        settings.PatternsIncludeMentions)
                    {
                        d.Notify = true;
                        d.Reason = dm ? "dm" : "mention";
                        return d;
                    }
                    var haystack = message.Nick + " " + plain;
                    foreach (var raw in
                        settings.PatternsFor(conversation))
                    {
                        var pattern =
                            IrcNotifyPattern.Parse(raw);
                        if (pattern.Matches(haystack))
                        {
                            d.Notify = true;
                            d.Reason = "pattern";
                            d.MatchedPattern = raw;
                            return d;
                        }
                    }
                    return d;
                default:
                    return d;
            }
        }
    }

    // burst coalescing: at most one toast per conversation
    // per window; offers inside the window accumulate and
    // flush as one "n more" toast when due. clock injected
    // (unix seconds) so tests drive it deterministically.
    public sealed class IrcNotifyCoalescer
    {
        public const double DefaultWindowSecs = 10;
        // [bouncer] notify_coalesce_secs
        public double WindowSecs { get; set; } =
            DefaultWindowSecs;
        private readonly Dictionary<string, double> _lastToast =
            new Dictionary<string, double>();
        private readonly Dictionary<string, int> _pending =
            new Dictionary<string, int>();

        // returns (showNow, countThisToastRepresents)
        public (bool, int) Offer(string conversation,
            double nowUnix)
        {
            if (_lastToast.TryGetValue(conversation,
                    out var last) &&
                nowUnix - last < WindowSecs)
            {
                _pending[conversation] =
                    PendingFor(conversation) + 1;
                return (false, 0);
            }
            int count = PendingFor(conversation) + 1;
            _pending.Remove(conversation);
            _lastToast[conversation] = nowUnix;
            return (true, count);
        }

        public int PendingFor(string conversation) =>
            _pending.TryGetValue(conversation, out var n)
                ? n : 0;

        // conversations whose coalesced summary is due
        public List<(string, int)> FlushDue(double nowUnix)
        {
            var due = new List<(string, int)>();
            foreach (var conv in _pending.Keys.ToList())
            {
                if (_lastToast.TryGetValue(conv, out var last) &&
                    nowUnix - last < WindowSecs)
                    continue;
                due.Add((conv, _pending[conv]));
                _pending.Remove(conv);
                _lastToast[conv] = nowUnix;
            }
            return due;
        }
    }
}
