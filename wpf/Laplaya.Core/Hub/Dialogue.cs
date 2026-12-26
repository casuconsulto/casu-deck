using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // mcp dialogues + approval cards (oz dec 14 2026,
    // docs/mcp-dialogues.md). the daemon gates mcp-origin
    // commands into pending dialogues; wpf renders them from
    // the status poll and answers over the local protocol
    // verb dialogue-answer. this file is the pure half:
    // models, tolerant parse, strict validation (a malformed
    // dialogue is refused, never rendered half-broken -- the
    // api and daemon validate too, this is the third door),
    // answer payload building, snooze bookkeeping.
    //
    // wire shapes (status):
    //   pending_dialogues: [{id,kind,origin,title,body,summary,
    //     cmd,args,fields:[{id,label,type,options,required,
    //     placeholder,multiline}],created_at,expires_at}]
    //   audit_tail: [{at,event,id,origin,cmd,title,decision,
    //     other_kind,text,executed}]
    // vocabulary (dec 14 ~14:16): an approval card is a
    // sign-off (structural gate, exact call held; other =
    // reply-with-text / edit-then-approve), a dialogue is a
    // surface with a question on it, catalog
    // laplaya-dialogue/v1 (AgentViews.CatalogId).
    // answer verb args:
    //   dialogue-answer {id,decision,other_kind,text,answers,via}
    //   audit-list {limit}

    public sealed class DialogueField
    {
        public const string Text = "text";
        public const string Choice = "choice";
        public const string YesNoOther = "yes-no-other";

        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public string Type { get; set; } = Text;
        public List<string> Options { get; set; } = new List<string>();
        public bool Required { get; set; }
        public string Placeholder { get; set; } = "";
        public bool Multiline { get; set; }
    }

    public sealed class PendingDialogue
    {
        public const string KindApproval = "approval";
        public const string KindDialogue = "dialogue";
        public const string KindProposal = "proposal";

        public string Id { get; set; } = "";
        public string Kind { get; set; } = KindDialogue;
        public string Origin { get; set; } = "";
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Summary { get; set; } = "";
        public string Cmd { get; set; } = "";
        // raw json of the held command's args ("" when absent);
        // shown verbatim on approval cards so oz sees exactly
        // what would execute
        public string ArgsJson { get; set; } = "";
        public List<DialogueField> Fields { get; set; } =
            new List<DialogueField>();
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        // approval policy (oz dec 16 2026): daemon-assigned
        // class + resolved policy wire form ("ask:180" |
        // "veto:120"); paused = timer held while oz interacts,
        // RemainingSecs the frozen remainder. older daemons
        // send none of this: policy "" renders as plain ask.
        public string ApprovalClass { get; set; } = "";
        public string Policy { get; set; } = "";
        public bool Paused { get; set; }
        public int RemainingSecs { get; set; }
        // presentation tier queue|toast|card (oz dec 16
        // 22:37 cst), daemon-resolved; "" from older
        // daemons (ApprovalPresentation.TierOf defaults)
        public string Presentation { get; set; } = "";
        public string ApproveUrl { get; set; } = "";
        public string ProposalKind { get; set; } = "";
        // daemon surface generation: bumped when a repeat
        // publish escalates (local_proposal id repeat past
        // the 60s dedupe window); shell re-toasts on a bump
        // even though the id was already seen. 0 = older
        // daemon / first surface.
        public int SurfaceSeq { get; set; }
        // card identity (daemon identity.go): dedupe key,
        // ask-count, last-asked, consequence line. repeat
        // asks coalesce onto one card; ask-count > 1
        // renders "asked again" so the queue never shows
        // the same question three times. older daemons
        // send none of this.
        public string DedupeKey { get; set; } = "";
        public int AskCount { get; set; }
        public string LastAskedAt { get; set; } = "";
        public string Consequence { get; set; } = "";

        public bool IsApproval => Kind == KindApproval;
        public bool IsProposal => Kind == KindProposal;
        public bool IsVeto => Policy.StartsWith("veto",
            StringComparison.OrdinalIgnoreCase);

        public string DisplayTitle =>
            Title != "" ? Title
            : IsApproval && Cmd != "" ? "mcp request: " + Cmd
            : "mcp dialogue";

        // body first; summary / cmd+args are the fallbacks so a
        // card never renders as a bare heading
        public string DisplayBody
        {
            get
            {
                if (Body != "") return Body;
                if (Summary != "") return Summary;
                if (Cmd != "")
                    return ArgsJson != "" && ArgsJson != "{}"
                        ? Cmd + " " + ArgsJson
                        : Cmd;
                return "";
            }
        }

        // the field that carries the approve/veto decision:
        // first yes-no-other field, if any
        public DialogueField? DecisionField
        {
            get
            {
                foreach (var f in Fields)
                    if (f.Type == DialogueField.YesNoOther) return f;
                return null;
            }
        }
    }

    public sealed class AuditEntry
    {
        public DateTimeOffset? At { get; set; }
        public string AtRaw { get; set; } = "";
        public string Event { get; set; } = "";
        public string Id { get; set; } = "";
        public string Origin { get; set; } = "";
        public string Cmd { get; set; } = "";
        public string Title { get; set; } = "";
        public string Decision { get; set; } = "";
        public string OtherKind { get; set; } = "";
        public string Text { get; set; } = "";
        public bool? Executed { get; set; }
        // daemon audit lines also carry kind/via, and view
        // events carry view_id/button (docs/mcp-dialogues.md)
        public string Kind { get; set; } = "";
        public string Via { get; set; } = "";
        public string ViewId { get; set; } = "";
        public string Button { get; set; } = "";

        // identity for append-only tail merging: the same entry
        // reappears in every status poll's audit_tail
        public string Key => string.Join("\u001f",
            AtRaw, Event, Id, Origin, Cmd, Title, Decision,
            OtherKind, Text, Kind, Via, ViewId, Button,
            Executed.HasValue ? (Executed.Value ? "1" : "0") : "");

        public string Display
        {
            get
            {
                var parts = new List<string>();
                parts.Add(At.HasValue
                    ? At.Value.ToLocalTime().ToString("HH:mm:ss")
                    : "--:--:--");
                if (Event != "") parts.Add(Event);
                if (Origin != "") parts.Add("[" + Origin + "]");
                var what = Title != "" ? Title : Cmd;
                if (what != "") parts.Add(what);
                if (Decision != "")
                {
                    var d = Decision;
                    if (OtherKind != "") d += "/" + OtherKind;
                    parts.Add("-> " + d);
                }
                if (ViewId != "") parts.Add("(" + ViewId +
                    (Button != "" ? ":" + Button : "") + ")");
                if (Text != "") parts.Add("\"" + Text + "\"");
                if (Executed.HasValue)
                    parts.Add(Executed.Value ? "(executed)" : "(not executed)");
                return string.Join(" ", parts);
            }
        }
    }

    // one field's answer as collected by the card. text/choice
    // use Value; yes-no-other uses Decision/OtherKind/Text.
    public sealed class FieldAnswer
    {
        public string? Value { get; set; }
        public string? Decision { get; set; }   // yes | no | other
        public string? OtherKind { get; set; }  // yes-and | no-instead
        public string? Text { get; set; }

        public static FieldAnswer OfValue(string? value) =>
            new FieldAnswer { Value = value };

        public static FieldAnswer YesNoOther(string decision,
            string? otherKind = null, string? text = null) =>
            new FieldAnswer
            {
                Decision = decision,
                OtherKind = otherKind,
                Text = text,
            };
    }

    public static class Dialogue
    {
        // caps from docs/mcp-dialogues.md
        public const int MaxTitleChars = 200;
        public const int MaxBodyChars = 4000;
        public const int MaxFields = 12;
        public const int MaxOptions = 24;
        public const int MaxIdChars = 128;

        public const string DecisionYes = "yes";
        public const string DecisionNo = "no";
        public const string DecisionOther = "other";
        public const string OtherYesAnd = "yes-and";
        public const string OtherNoInstead = "no-instead";

        public const string AnswerVerb = "dialogue-answer";
        public const string PauseVerb = "dialogue-pause";
        public const string ListVerb = "dialogue-list";
        public const string AuditVerb = "audit-list";

        // ---- parse (tolerant; validation is separate) ----

        // status root -> pending dialogues. only valid ones are
        // returned (refused, never rendered half-broken); the
        // rejection reasons land in errors for the log.
        public static List<PendingDialogue> ParsePending(
            JsonElement root, List<string>? errors = null)
        {
            var outList = new List<PendingDialogue>();
            if (root.ValueKind != JsonValueKind.Object) return outList;
            if (!root.TryGetProperty("pending_dialogues", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return outList;
            foreach (var item in arr.EnumerateArray())
            {
                var d = ParseOne(item);
                if (d == null)
                {
                    errors?.Add("pending dialogue entry is not an object");
                    continue;
                }
                var problems = Validate(d);
                if (problems.Count > 0)
                {
                    errors?.Add("refused malformed dialogue " +
                        (d.Id == "" ? "(no id)" : d.Id) + ": " +
                        string.Join("; ", problems));
                    continue;
                }
                outList.Add(d);
            }
            return outList;
        }

        public static PendingDialogue? ParseOne(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var d = new PendingDialogue
            {
                Id = StatusSnapshot.GetString(item, "id"),
                Kind = StatusSnapshot.GetString(item, "kind",
                    PendingDialogue.KindDialogue),
                Origin = StatusSnapshot.GetString(item, "origin"),
                Title = StatusSnapshot.GetString(item, "title"),
                Body = StatusSnapshot.GetString(item, "body"),
                Summary = StatusSnapshot.GetString(item, "summary"),
                Cmd = StatusSnapshot.GetString(item, "cmd"),
                // daemon stamps requested_at; created_at accepted too
                CreatedAt = ParseTime(
                    StatusSnapshot.GetString(item, "created_at") is var ca
                    && ca != "" ? ca
                    : StatusSnapshot.GetString(item, "requested_at")),
                ExpiresAt = ParseTime(
                    StatusSnapshot.GetString(item, "expires_at")),
                ApprovalClass = StatusSnapshot.GetString(
                    item, "approval_class"),
                Policy = StatusSnapshot.GetString(item, "policy"),
                Presentation = StatusSnapshot.GetString(
                    item, "presentation"),
                ApproveUrl = StatusSnapshot.GetString(
                    item, "approve_url"),
                ProposalKind = StatusSnapshot.GetString(
                    item, "proposal_kind"),
                SurfaceSeq = StatusSnapshot.GetInt(
                    item, "surface_seq"),
                DedupeKey = StatusSnapshot.GetString(
                    item, "dedupe_key"),
                AskCount = StatusSnapshot.GetInt(
                    item, "ask_count"),
                LastAskedAt = StatusSnapshot.GetString(
                    item, "last_asked_at"),
                Consequence = StatusSnapshot.GetString(
                    item, "consequence"),
                Paused = StatusSnapshot.GetBool(item, "paused"),
                RemainingSecs = StatusSnapshot.GetInt(
                    item, "remaining_secs"),
            };
            if (item.TryGetProperty("args", out var args) &&
                args.ValueKind != JsonValueKind.Null &&
                args.ValueKind != JsonValueKind.Undefined)
                d.ArgsJson = args.GetRawText();
            if (item.TryGetProperty("fields", out var fields) &&
                fields.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fields.EnumerateArray())
                {
                    if (f.ValueKind != JsonValueKind.Object) continue;
                    var field = new DialogueField
                    {
                        Id = StatusSnapshot.GetString(f, "id"),
                        Label = StatusSnapshot.GetString(f, "label"),
                        Type = StatusSnapshot.GetString(f, "type",
                            DialogueField.Text),
                        Required = StatusSnapshot.GetBool(f, "required"),
                        Placeholder =
                            StatusSnapshot.GetString(f, "placeholder"),
                        Multiline = StatusSnapshot.GetBool(f, "multiline"),
                    };
                    if (f.TryGetProperty("options", out var opts) &&
                        opts.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var o in opts.EnumerateArray())
                        {
                            if (o.ValueKind == JsonValueKind.String)
                                field.Options.Add(o.GetString() ?? "");
                            else if (o.ValueKind == JsonValueKind.Number)
                                field.Options.Add(o.GetRawText());
                        }
                    }
                    d.Fields.Add(field);
                }
            }
            return d;
        }

        public static List<AuditEntry> ParseAuditTail(JsonElement root)
        {
            var outList = new List<AuditEntry>();
            if (root.ValueKind != JsonValueKind.Object) return outList;
            if (!root.TryGetProperty("audit_tail", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return outList;
            foreach (var item in arr.EnumerateArray())
            {
                var e = ParseAuditOne(item);
                if (e != null) outList.Add(e);
            }
            return outList;
        }

        // audit-list verb response: shape is the daemon's, so
        // accept a root array or any of the plausible wrappers
        public static List<AuditEntry> ParseAuditListJson(string? json)
        {
            var outList = new List<AuditEntry>();
            if (string.IsNullOrWhiteSpace(json)) return outList;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                JsonElement arr = default;
                bool found = false;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    arr = root;
                    found = true;
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    foreach (var key in new[]
                             { "audit_tail", "audit", "entries", "items" })
                    {
                        if (root.TryGetProperty(key, out var v) &&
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
                    var e = ParseAuditOne(item);
                    if (e != null) outList.Add(e);
                }
            }
            catch (JsonException)
            {
                // daemon without the verb / odd reply: caller
                // falls back to the status audit_tail
            }
            return outList;
        }

        private static AuditEntry? ParseAuditOne(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var e = new AuditEntry
            {
                // daemon stamps ts; at accepted too
                AtRaw = StatusSnapshot.GetString(item, "at") is var at
                    && at != "" ? at
                    : StatusSnapshot.GetString(item, "ts"),
                Event = StatusSnapshot.GetString(item, "event"),
                Id = StatusSnapshot.GetString(item, "id"),
                Origin = StatusSnapshot.GetString(item, "origin"),
                Cmd = StatusSnapshot.GetString(item, "cmd"),
                Title = StatusSnapshot.GetString(item, "title"),
                Decision = StatusSnapshot.GetString(item, "decision"),
                OtherKind = StatusSnapshot.GetString(item, "other_kind"),
                Text = StatusSnapshot.GetString(item, "text"),
                Kind = StatusSnapshot.GetString(item, "kind"),
                Via = StatusSnapshot.GetString(item, "via"),
                ViewId = StatusSnapshot.GetString(item, "view_id"),
                Button = StatusSnapshot.GetString(item, "button"),
            };
            e.At = ParseTime(e.AtRaw);
            if (item.TryGetProperty("executed", out var ex))
            {
                if (ex.ValueKind == JsonValueKind.True) e.Executed = true;
                else if (ex.ValueKind == JsonValueKind.False)
                    e.Executed = false;
            }
            return e;
        }

        private static DateTimeOffset? ParseTime(string raw) =>
            DateTimeOffset.TryParse(raw, out var dto) ? dto : null;

        // ---- validation ----

        // schema caps + shape, docs/mcp-dialogues.md. empty
        // list = renderable. approval cards may carry zero
        // fields (the big yes/no/other buttons are the field)
        // or the daemon-synthesized yes-no-other field.
        public static List<string> Validate(PendingDialogue? d)
        {
            var errors = new List<string>();
            if (d == null)
            {
                errors.Add("dialogue is null");
                return errors;
            }
            if (d.Id == "") errors.Add("missing id");
            if (d.Id.Length > MaxIdChars) errors.Add("id too long");
            if (d.Kind != PendingDialogue.KindApproval &&
                d.Kind != PendingDialogue.KindDialogue &&
                d.Kind != PendingDialogue.KindProposal)
                errors.Add("unknown kind \"" + d.Kind + "\"");
            if (d.Title.Length > MaxTitleChars)
                errors.Add("title over " + MaxTitleChars + " chars");
            if (d.Body.Length > MaxBodyChars)
                errors.Add("body over " + MaxBodyChars + " chars");
            if (d.Fields.Count > MaxFields)
                errors.Add("over " + MaxFields + " fields");
            var seen = new HashSet<string>();
            foreach (var f in d.Fields)
            {
                if (!IsValidFieldId(f.Id))
                    errors.Add("bad field id \"" + f.Id + "\"");
                else if (!seen.Add(f.Id))
                    errors.Add("duplicate field id \"" + f.Id + "\"");
                if (f.Type != DialogueField.Text &&
                    f.Type != DialogueField.Choice &&
                    f.Type != DialogueField.YesNoOther)
                    errors.Add("field " + f.Id + ": unknown type \"" +
                        f.Type + "\"");
                if (f.Type == DialogueField.Choice)
                {
                    if (f.Options.Count == 0)
                        errors.Add("field " + f.Id +
                            ": choice with no options");
                    if (f.Options.Count > MaxOptions)
                        errors.Add("field " + f.Id + ": over " +
                            MaxOptions + " options");
                }
            }
            return errors;
        }

        // ids [a-z0-9_-]{1,64}
        public static bool IsValidFieldId(string? id)
        {
            if (string.IsNullOrEmpty(id) || id!.Length > 64) return false;
            foreach (var c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') ||
                          (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        // can this set of answers be submitted? required fields
        // gate submit; other always needs its text + kind; a
        // choice answer must be one of the options.
        public static List<string> ValidateAnswers(PendingDialogue d,
            IReadOnlyDictionary<string, FieldAnswer>? answers)
        {
            if (d == null)
                return new List<string> { "dialogue is null" };
            return ValidateFieldAnswers(d.Fields, answers,
                d.IsApproval, d.DecisionField == null);
        }

        // shared with view field blocks (AgentView.cs):
        // approvalDecision = a yes-no-other answer is mandatory
        // even when the field is not marked required;
        // reservedApprovalKey = approval with no synthesized
        // field, decision rides under ApprovalAnswerKey
        internal static List<string> ValidateFieldAnswers(
            IReadOnlyList<DialogueField> fields,
            IReadOnlyDictionary<string, FieldAnswer>? answers,
            bool approvalDecision, bool reservedApprovalKey)
        {
            var errors = new List<string>();
            foreach (var f in fields)
            {
                FieldAnswer? a = null;
                answers?.TryGetValue(f.Id, out a);
                switch (f.Type)
                {
                    case DialogueField.Text:
                    case DialogueField.Choice:
                    {
                        var value = (a?.Value ?? "").Trim();
                        if (value == "")
                        {
                            if (f.Required)
                                errors.Add("\"" + LabelOf(f) +
                                    "\" is required");
                        }
                        else if (f.Type == DialogueField.Choice &&
                                 !f.Options.Contains(a!.Value!))
                        {
                            errors.Add("\"" + LabelOf(f) +
                                "\": not one of the options");
                        }
                        break;
                    }
                    case DialogueField.YesNoOther:
                    {
                        var decision = a?.Decision ?? "";
                        if (decision == "")
                        {
                            if (f.Required || approvalDecision)
                                errors.Add("\"" + LabelOf(f) +
                                    "\": pick yes, no, or other");
                            break;
                        }
                        errors.AddRange(ValidateDecision(decision,
                            a?.OtherKind, a?.Text, LabelOf(f)));
                        break;
                    }
                }
            }
            // approval with no synthesized field: the decision
            // rides in answers under the reserved key the card
            // uses, or BuildApprovalAnswerArgs covers it
            if (reservedApprovalKey)
            {
                FieldAnswer? a = null;
                answers?.TryGetValue(ApprovalAnswerKey, out a);
                var decision = a?.Decision ?? "";
                if (decision == "")
                    errors.Add("pick yes, no, or other");
                else
                    errors.AddRange(ValidateDecision(decision,
                        a?.OtherKind, a?.Text, "approval"));
            }
            return errors;
        }

        public const string ApprovalAnswerKey = "__approval";

        private static List<string> ValidateDecision(string decision,
            string? otherKind, string? text, string label)
        {
            var errors = new List<string>();
            if (decision != DecisionYes && decision != DecisionNo &&
                decision != DecisionOther)
            {
                errors.Add("\"" + label + "\": unknown decision \"" +
                    decision + "\"");
                return errors;
            }
            if (decision == DecisionOther)
            {
                if (otherKind != OtherYesAnd &&
                    otherKind != OtherNoInstead)
                    errors.Add("\"" + label +
                        "\": other needs yes-and or no-instead");
                if (string.IsNullOrWhiteSpace(text))
                    errors.Add("\"" + label +
                        "\": other needs its text");
            }
            return errors;
        }

        private static string LabelOf(DialogueField f) =>
            f.Label != "" ? f.Label : f.Id;

        // ---- answer payload ----

        // dialogue-answer args. top-level decision/other_kind/
        // text mirror the governing yes-no-other field (the
        // approval field, else the first such field); a pure
        // extraction dialogue with no yes-no-other field sends
        // decision "yes" = submitted, answers are the product
        // and nothing executes daemon-side for kind=dialogue.
        // other_kind/text are null unless decision is other.
        // unanswered optional fields are omitted from answers.
        public static JsonObject BuildAnswerArgs(PendingDialogue d,
            IReadOnlyDictionary<string, FieldAnswer>? answers,
            string via = "wpf")
        {
            var answersNode = AnswersNode(d.Fields, answers,
                out var governing);
            if (governing == null && d.IsApproval &&
                answers != null &&
                answers.TryGetValue(ApprovalAnswerKey, out var reserved) &&
                (reserved.Decision ?? "") != "")
            {
                governing = reserved;
            }

            string decision = governing?.Decision ?? DecisionYes;
            bool other = decision == DecisionOther;
            return new JsonObject
            {
                ["id"] = d.Id,
                ["decision"] = decision,
                ["other_kind"] = other
                    ? JsonValue.Create(governing!.OtherKind)
                    : null,
                ["text"] = other
                    ? JsonValue.Create((governing!.Text ?? "").Trim())
                    : null,
                ["answers"] = answersNode,
                ["via"] = NormalizeVia(via),
            };
        }

        // keybind approve/veto/other on the top card: decision
        // straight through, answers carry the decision field
        // too when the daemon synthesized one
        public static JsonObject BuildApprovalAnswerArgs(
            PendingDialogue d, string decision,
            string? otherKind = null, string? text = null,
            string via = "wpf")
        {
            var answers = new Dictionary<string, FieldAnswer>();
            var answer = FieldAnswer.YesNoOther(decision, otherKind, text);
            var field = d.DecisionField;
            if (field != null) answers[field.Id] = answer;
            else answers[ApprovalAnswerKey] = answer;
            return BuildAnswerArgs(d, answers, via);
        }

        // answers object shared by dialogue-answer and
        // view-action: text/choice -> string, yes-no-other ->
        // {decision,other_kind,text}; unanswered omitted.
        // governing = first answered yes-no-other, if any.
        internal static JsonObject AnswersNode(
            IEnumerable<DialogueField> fields,
            IReadOnlyDictionary<string, FieldAnswer>? answers,
            out FieldAnswer? governing)
        {
            var node = new JsonObject();
            governing = null;
            foreach (var f in fields)
            {
                FieldAnswer? a = null;
                answers?.TryGetValue(f.Id, out a);
                if (a == null) continue;
                if (f.Type == DialogueField.YesNoOther)
                {
                    if ((a.Decision ?? "") == "") continue;
                    node[f.Id] = DecisionNode(a);
                    governing ??= a;
                }
                else
                {
                    var value = (a.Value ?? "").Trim();
                    if (value == "") continue;
                    node[f.Id] = value;
                }
            }
            return node;
        }

        private static JsonObject DecisionNode(FieldAnswer a)
        {
            bool other = a.Decision == DecisionOther;
            return new JsonObject
            {
                ["decision"] = a.Decision,
                ["other_kind"] = other
                    ? JsonValue.Create(a.OtherKind)
                    : null,
                ["text"] = other
                    ? JsonValue.Create((a.Text ?? "").Trim())
                    : null,
            };
        }

        public static string NormalizeVia(string? via) =>
            via == "keybind" ? "keybind" : "wpf";

        public static JsonObject AuditListArgs(int limit = 200) =>
            new JsonObject
            {
                ["limit"] = Math.Min(500, Math.Max(1, limit)),
            };

        // dialogue-pause args: hold/release the approval
        // timer while oz interacts (other-text focus). hiding
        // the queue never sends this.
        public static JsonObject BuildPauseArgs(string id,
            bool paused) => new JsonObject
            {
                ["id"] = id,
                ["paused"] = paused,
            };

        public static string FormatSpan(int secs)
        {
            if (secs < 60) return secs + "s";
            return secs / 60 + "m " + (secs % 60).ToString("00") + "s";
        }

        // "expires in 42s" / "expires in 4m 05s" / "expired" /
        // "" when the daemon sent no expiry
        public static string FormatCountdown(DateTimeOffset? expiresAt,
            DateTimeOffset now)
        {
            if (expiresAt == null) return "";
            var left = expiresAt.Value - now;
            if (left <= TimeSpan.Zero) return "expired";
            int secs = (int)Math.Ceiling(left.TotalSeconds);
            return "expires in " + FormatSpan(secs);
        }

        // the countdown as oz must read it wherever an
        // approval is presented (queue row, detail, card):
        // veto says what silence does, ask says expiry denies,
        // paused says the timer is held and at what remainder.
        public static string FormatApprovalCountdown(
            PendingDialogue d, DateTimeOffset now)
        {
            if (d.Paused)
                return "paused · " + FormatSpan(
                    Math.Max(0, d.RemainingSecs)) + " left" +
                    (d.IsVeto ? " before auto-approve" : "");
            if (d.ExpiresAt == null) return "";
            var left = d.ExpiresAt.Value - now;
            if (left <= TimeSpan.Zero)
                return d.IsVeto ? "auto-approving…" : "expired";
            int secs = (int)Math.Ceiling(left.TotalSeconds);
            if (d.IsProposal)
                return "expires in " + FormatSpan(secs) +
                    " · sign with passkey";
            return d.IsVeto
                ? "auto-approves in " + FormatSpan(secs) +
                  " unless vetoed"
                : "expires in " + FormatSpan(secs) +
                  " · timeout denies";
        }
    }

    // close/esc/cancel on a card = snooze, not an answer: the
    // card hides and returns after the snooze while the
    // dialogue is still pending (only an answer or the
    // daemon-side timeout resolves it).
    public sealed class DialogueSnooze
    {
        public static readonly TimeSpan DefaultSnooze =
            TimeSpan.FromSeconds(30);

        private readonly Dictionary<string, DateTimeOffset> _until =
            new Dictionary<string, DateTimeOffset>();

        public void Snooze(string id, DateTimeOffset now,
            TimeSpan? span = null)
        {
            if (id == "") return;
            _until[id] = now + (span ?? DefaultSnooze);
        }

        public bool IsSnoozed(string id, DateTimeOffset now) =>
            _until.TryGetValue(id, out var until) && now < until;

        public void Clear(string id) => _until.Remove(id);

        // forget ids the daemon no longer lists as pending, so
        // a recycled id is never born snoozed
        public void Prune(IEnumerable<string> pendingIds)
        {
            var keep = new HashSet<string>(pendingIds);
            var dead = new List<string>();
            foreach (var id in _until.Keys)
                if (!keep.Contains(id)) dead.Add(id);
            foreach (var id in dead) _until.Remove(id);
        }

        // oldest pending that is not snoozed (status order is
        // oldest first); null when all snoozed / none pending
        public PendingDialogue? NextToShow(
            IReadOnlyList<PendingDialogue> pending, DateTimeOffset now)
        {
            foreach (var d in pending)
                if (!IsSnoozed(d.Id, now)) return d;
            return null;
        }
    }
}
