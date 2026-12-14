using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core
{
    // agent-presented views (oz dec 14 2026 ~14:06,
    // docs/mcp-dialogues.md): dialogues extract answers, views
    // present state. a view is a persistent named panel the
    // agent creates/updates by re-posting the same view_id;
    // oz pins/moves/resizes/closes it. buttons and fields
    // report back via the local view-action verb -- a view
    // cannot execute anything by itself. safe declarative
    // only: no code, no urls rendered as links, no images.
    //
    // status shape: views: [{view_id,title,blocks:[...],
    //   present,origin,updated_at,expires_at,ttl_secs}]
    // block types: text | progress | table | buttons | field
    //
    // vocabulary (dec 14 ~14:16): a view is a surface, a
    // block is a component from catalog laplaya-dialogue/v1
    // (Text/Progress/Table/Button/TextField/ChoicePicker/
    // YesNoOther), a button/field submit is an action.
    // immediate-mode (dec 14 ~14:17): __view mode append
    // composites new blocks onto the open surface daemon-
    // side; status then simply carries more blocks, and the
    // panel appends in place (pin/pos/size/scroll/focus
    // survive). replace is a redraw of the same surface.

    public sealed class ViewButton
    {
        public string Id { get; set; } = "";
        public string Label { get; set; } = "";
        public bool Danger { get; set; }
    }

    public sealed class ViewBlock
    {
        public const string Text = "text";
        public const string Progress = "progress";
        public const string Table = "table";
        public const string Buttons = "buttons";
        public const string Field = "field";

        public string Type { get; set; } = Text;
        public string TextValue { get; set; } = "";
        public string Label { get; set; } = "";
        public double? Value { get; set; }
        public double? Max { get; set; }
        public double? Percent { get; set; }
        public List<string> Columns { get; set; } = new List<string>();
        public List<List<string>> Rows { get; set; } =
            new List<List<string>>();
        public List<ViewButton> ButtonList { get; set; } =
            new List<ViewButton>();
        public DialogueField? FieldDef { get; set; }

        // 0..1 for the bar: percent wins, else value/max
        // (max defaults 100), clamped
        public double ProgressFraction
        {
            get
            {
                double f;
                if (Percent.HasValue) f = Percent.Value / 100.0;
                else if (Value.HasValue)
                    f = Value.Value / (Max.HasValue && Max.Value > 0
                        ? Max.Value : 100.0);
                else f = 0;
                return Math.Min(1, Math.Max(0, f));
            }
        }

        // "tracks · 12/40" / "tracks · 30%" / "30%"
        public string ProgressText
        {
            get
            {
                string amount;
                if (Value.HasValue && Max.HasValue)
                    amount = TrimNum(Value.Value) + "/" +
                        TrimNum(Max.Value);
                else if (Percent.HasValue)
                    amount = TrimNum(Percent.Value) + "%";
                else if (Value.HasValue)
                    amount = TrimNum(Value.Value);
                else amount = "";
                if (Label != "" && amount != "")
                    return Label + " · " + amount;
                return Label != "" ? Label : amount;
            }
        }

        private static string TrimNum(double v) =>
            v == Math.Floor(v)
                ? ((long)v).ToString(CultureInfo.InvariantCulture)
                : v.ToString("0.##", CultureInfo.InvariantCulture);

        // deterministic content signature: the panel compares
        // these to skip no-op re-renders (status polls repeat
        // the whole view ~1/s) and to detect appends (old
        // blocks as a prefix of new) for in-place compositing
        public string Signature()
        {
            var parts = new List<string>
            {
                Type, TextValue, Label,
                Num(Value), Num(Max), Num(Percent),
                string.Join("\u001e", Columns),
            };
            foreach (var row in Rows)
                parts.Add(string.Join("\u001e", row));
            foreach (var b in ButtonList)
                parts.Add(b.Id + "\u001e" + b.Label + "\u001e" +
                    (b.Danger ? "1" : "0"));
            if (FieldDef != null)
            {
                parts.Add(string.Join("\u001e",
                    FieldDef.Id, FieldDef.Label, FieldDef.Type,
                    FieldDef.Required ? "1" : "0",
                    FieldDef.Placeholder,
                    FieldDef.Multiline ? "1" : "0",
                    string.Join("\u001d", FieldDef.Options)));
            }
            return string.Join("\u001f", parts);
        }

        private static string Num(double? v) =>
            v.HasValue
                ? v.Value.ToString("R", CultureInfo.InvariantCulture)
                : "";
    }

    public sealed class AgentView
    {
        public string ViewId { get; set; } = "";
        public string Title { get; set; } = "";
        public List<ViewBlock> Blocks { get; set; } =
            new List<ViewBlock>();
        // agent asks for attention explicitly: pop the panel
        public bool Present { get; set; }
        public string Origin { get; set; } = "";
        public DateTimeOffset? UpdatedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        public int TtlSecs { get; set; }

        public string DisplayTitle =>
            Title != "" ? Title : ViewId;

        public List<DialogueField> Fields
        {
            get
            {
                var fields = new List<DialogueField>();
                foreach (var b in Blocks)
                    if (b.Type == ViewBlock.Field && b.FieldDef != null)
                        fields.Add(b.FieldDef);
                return fields;
            }
        }

        // what the panel would draw: title + block contents.
        // equal signatures = skip the re-render entirely
        public string RenderSignature()
        {
            var parts = new List<string> { Title };
            foreach (var b in Blocks) parts.Add(b.Signature());
            return string.Join("\u001c", parts);
        }

        public ViewButton? FindButton(string? id)
        {
            foreach (var b in Blocks)
                foreach (var btn in b.ButtonList)
                    if (btn.Id == id) return btn;
            return null;
        }
    }

    // oz's layout guidance per view, persisted in ini [views]:
    //   pinned=ingest-progress,other-view
    //   ingest-progress.x=120  .y=80  .w=420  .h=300
    // the agent cannot move/resize oz's windows; re-posts
    // replace content in place and layout survives.
    public sealed class ViewLayout
    {
        public bool Pinned { get; set; }
        public double? X { get; set; }
        public double? Y { get; set; }
        public double? W { get; set; }
        public double? H { get; set; }

        public bool HasPosition => X.HasValue && Y.HasValue;
        public bool HasSize => W.HasValue && H.HasValue &&
            W.Value >= 200 && H.Value >= 120;
    }

    public static class AgentViews
    {
        // caps from docs/mcp-dialogues.md
        public const int MaxBlocks = 24;
        public const int MaxRows = 100;
        public const int MaxColumns = 8;
        public const int MaxCellChars = 200;
        public const int MaxButtons = 12;
        public const int MaxTextChars = 4000;

        public const string ActionVerb = "view-action";

        // catalog contract (dec 14 ~14:16): the agent composes
        // only from these components, wpf validates/renders
        // only these. wire names stay ours.
        public const string CatalogId = "laplaya-dialogue/v1";
        public static readonly IReadOnlyList<string> CatalogComponents =
            new[]
            {
                "Text", "Progress", "Table", "Button",
                "TextField", "ChoicePicker", "YesNoOther",
            };

        // immediate-mode append: new blocks extend the old
        // list without touching the prefix, so the panel can
        // composite just the new elements in place
        public static bool IsAppend(
            IReadOnlyList<ViewBlock> previous,
            IReadOnlyList<ViewBlock> next)
        {
            if (next.Count < previous.Count) return false;
            for (int i = 0; i < previous.Count; i++)
                if (previous[i].Signature() != next[i].Signature())
                    return false;
            return true;
        }
        public const string IniSection = "views";

        // ---- parse (tolerant; validation separate) ----

        // status root -> views. only valid ones returned;
        // rejection reasons land in errors for the log
        public static List<AgentView> Parse(JsonElement root,
            List<string>? errors = null)
        {
            var outList = new List<AgentView>();
            if (root.ValueKind != JsonValueKind.Object) return outList;
            if (!root.TryGetProperty("views", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
                return outList;
            foreach (var item in arr.EnumerateArray())
            {
                var v = ParseOne(item);
                if (v == null)
                {
                    errors?.Add("view entry is not an object");
                    continue;
                }
                var problems = Validate(v);
                if (problems.Count > 0)
                {
                    errors?.Add("refused malformed view " +
                        (v.ViewId == "" ? "(no view_id)" : v.ViewId) +
                        ": " + string.Join("; ", problems));
                    continue;
                }
                outList.Add(v);
            }
            return outList;
        }

        public static AgentView? ParseOne(JsonElement item)
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var v = new AgentView
            {
                ViewId = StatusSnapshot.GetString(item, "view_id"),
                Title = StatusSnapshot.GetString(item, "title"),
                Present = StatusSnapshot.GetBool(item, "present"),
                Origin = StatusSnapshot.GetString(item, "origin"),
                TtlSecs = (int)StatusSnapshot.GetDouble(item, "ttl_secs"),
            };
            if (DateTimeOffset.TryParse(
                    StatusSnapshot.GetString(item, "updated_at"),
                    out var upd))
                v.UpdatedAt = upd;
            if (DateTimeOffset.TryParse(
                    StatusSnapshot.GetString(item, "expires_at"),
                    out var exp))
                v.ExpiresAt = exp;
            if (item.TryGetProperty("blocks", out var blocks) &&
                blocks.ValueKind == JsonValueKind.Array)
            {
                foreach (var b in blocks.EnumerateArray())
                {
                    if (b.ValueKind != JsonValueKind.Object) continue;
                    v.Blocks.Add(ParseBlock(b));
                }
            }
            return v;
        }

        private static ViewBlock ParseBlock(JsonElement b)
        {
            var block = new ViewBlock
            {
                Type = StatusSnapshot.GetString(b, "type", ViewBlock.Text),
                TextValue = StatusSnapshot.GetString(b, "text"),
                Label = StatusSnapshot.GetString(b, "label"),
                Value = GetNullableDouble(b, "value"),
                Max = GetNullableDouble(b, "max"),
                Percent = GetNullableDouble(b, "percent"),
            };
            if (b.TryGetProperty("columns", out var cols) &&
                cols.ValueKind == JsonValueKind.Array)
                foreach (var c in cols.EnumerateArray())
                    block.Columns.Add(CellText(c));
            if (b.TryGetProperty("rows", out var rows) &&
                rows.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rows.EnumerateArray())
                {
                    var row = new List<string>();
                    if (r.ValueKind == JsonValueKind.Array)
                        foreach (var c in r.EnumerateArray())
                            row.Add(CellText(c));
                    block.Rows.Add(row);
                }
            }
            if (b.TryGetProperty("buttons", out var btns) &&
                btns.ValueKind == JsonValueKind.Array)
            {
                foreach (var btn in btns.EnumerateArray())
                {
                    if (btn.ValueKind != JsonValueKind.Object) continue;
                    block.ButtonList.Add(new ViewButton
                    {
                        Id = StatusSnapshot.GetString(btn, "id"),
                        Label = StatusSnapshot.GetString(btn, "label"),
                        Danger = StatusSnapshot.GetBool(btn, "danger"),
                    });
                }
            }
            if (b.TryGetProperty("field", out var field) &&
                field.ValueKind == JsonValueKind.Object)
            {
                // reuse the dialogue field shape verbatim
                using var doc = JsonDocument.Parse(
                    "{\"id\":\"v\",\"kind\":\"dialogue\",\"fields\":[" +
                    field.GetRawText() + "]}");
                var parsed = Dialogue.ParseOne(doc.RootElement);
                if (parsed != null && parsed.Fields.Count > 0)
                    block.FieldDef = parsed.Fields[0];
            }
            return block;
        }

        // cells are strings; numbers/bools render as their
        // literal text, anything structured renders empty --
        // declarative only, never interpreted
        private static string CellText(JsonElement c)
        {
            switch (c.ValueKind)
            {
                case JsonValueKind.String: return c.GetString() ?? "";
                case JsonValueKind.Number: return c.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                default: return "";
            }
        }

        private static double? GetNullableDouble(JsonElement o,
            string name)
        {
            if (o.TryGetProperty(name, out var v) &&
                v.ValueKind == JsonValueKind.Number &&
                v.TryGetDouble(out var d))
                return d;
            return null;
        }

        // ---- validation (mirrors daemon caps) ----

        public static List<string> Validate(AgentView? v)
        {
            var errors = new List<string>();
            if (v == null)
            {
                errors.Add("view is null");
                return errors;
            }
            if (!Dialogue.IsValidFieldId(v.ViewId))
                errors.Add("bad view_id \"" + v.ViewId + "\"");
            if (v.Title.Trim() == "") errors.Add("title is required");
            if (v.Title.Length > Dialogue.MaxTitleChars)
                errors.Add("title over " + Dialogue.MaxTitleChars +
                    " chars");
            if (v.Blocks.Count == 0)
                errors.Add("view needs at least one block");
            if (v.Blocks.Count > MaxBlocks)
                errors.Add("over " + MaxBlocks + " blocks");
            var buttonIds = new HashSet<string>();
            var fieldIds = new HashSet<string>();
            foreach (var b in v.Blocks)
            {
                switch (b.Type)
                {
                    case ViewBlock.Text:
                        if (b.TextValue.Length > MaxTextChars)
                            errors.Add("text block over " +
                                MaxTextChars + " chars");
                        break;
                    case ViewBlock.Progress:
                        if (b.Percent.HasValue &&
                            (b.Percent.Value < 0 || b.Percent.Value > 100))
                            errors.Add("progress percent out of 0-100");
                        if (b.Max.HasValue && b.Max.Value <= 0)
                            errors.Add("progress max must be positive");
                        if (b.Value.HasValue && b.Value.Value < 0)
                            errors.Add("progress value must not be " +
                                "negative");
                        if (!b.Percent.HasValue && !b.Value.HasValue)
                            errors.Add("progress needs value/max or " +
                                "percent");
                        break;
                    case ViewBlock.Table:
                        if (b.Columns.Count > MaxColumns)
                            errors.Add("table over " + MaxColumns +
                                " columns");
                        if (b.Rows.Count > MaxRows)
                            errors.Add("table over " + MaxRows + " rows");
                        foreach (var col in b.Columns)
                            if (col.Length > MaxCellChars)
                                errors.Add("table cell over " +
                                    MaxCellChars + " chars");
                        foreach (var row in b.Rows)
                        {
                            if (row.Count > b.Columns.Count)
                                errors.Add("table row wider than " +
                                    "columns");
                            foreach (var cell in row)
                                if (cell.Length > MaxCellChars)
                                    errors.Add("table cell over " +
                                        MaxCellChars + " chars");
                        }
                        break;
                    case ViewBlock.Buttons:
                        if (b.ButtonList.Count == 0)
                            errors.Add("buttons block needs at least " +
                                "one button");
                        if (b.ButtonList.Count > MaxButtons)
                            errors.Add("buttons block over " +
                                MaxButtons + " buttons");
                        foreach (var btn in b.ButtonList)
                        {
                            if (!Dialogue.IsValidFieldId(btn.Id))
                                errors.Add("bad button id \"" +
                                    btn.Id + "\"");
                            else if (!buttonIds.Add(btn.Id))
                                errors.Add("duplicate button id \"" +
                                    btn.Id + "\"");
                            if (btn.Label.Trim() == "")
                                errors.Add("button " + btn.Id +
                                    " needs a label");
                        }
                        break;
                    case ViewBlock.Field:
                        if (b.FieldDef == null)
                        {
                            errors.Add("field block needs a field");
                            break;
                        }
                        if (!fieldIds.Add(b.FieldDef.Id))
                            errors.Add("duplicate field id \"" +
                                b.FieldDef.Id + "\"");
                        var probe = new PendingDialogue
                        {
                            Id = "view",
                            Kind = PendingDialogue.KindDialogue,
                            Fields = new List<DialogueField>
                                { b.FieldDef },
                        };
                        errors.AddRange(Dialogue.Validate(probe));
                        break;
                    default:
                        errors.Add("unknown block type \"" + b.Type +
                            "\"");
                        break;
                }
            }
            return errors;
        }

        // ---- action payload ----

        // can this action go out? required fields gate button
        // clicks and field submits -- except danger buttons
        // (cancel must always work, note field or not)
        public static List<string> ValidateAction(AgentView v,
            string? buttonId,
            IReadOnlyDictionary<string, FieldAnswer>? answers)
        {
            var errors = new List<string>();
            ViewButton? button = null;
            if (!string.IsNullOrEmpty(buttonId))
            {
                button = v.FindButton(buttonId);
                if (button == null)
                    errors.Add("view " + v.ViewId + " has no button " +
                        buttonId);
            }
            if (button != null && button.Danger) return errors;
            errors.AddRange(Dialogue.ValidateFieldAnswers(
                v.Fields, answers,
                approvalDecision: false, reservedApprovalKey: false));
            return errors;
        }

        // view-action {view_id, button, answers, via}; button
        // null = field submit. answers use the dialogue shape.
        public static JsonObject BuildActionArgs(AgentView v,
            string? buttonId,
            IReadOnlyDictionary<string, FieldAnswer>? answers,
            string via = "wpf")
        {
            return new JsonObject
            {
                ["view_id"] = v.ViewId,
                ["button"] = string.IsNullOrEmpty(buttonId)
                    ? null
                    : JsonValue.Create(buttonId),
                ["answers"] = Dialogue.AnswersNode(v.Fields, answers,
                    out _),
                ["via"] = Dialogue.NormalizeVia(via),
            };
        }

        // ---- ini layout persistence ----

        public static List<string> ParsePinned(string? csv)
        {
            var pinned = new List<string>();
            if (string.IsNullOrWhiteSpace(csv)) return pinned;
            foreach (var part in csv!.Split(','))
            {
                var id = part.Trim();
                if (Dialogue.IsValidFieldId(id) &&
                    !pinned.Contains(id))
                    pinned.Add(id);
            }
            return pinned;
        }

        public static string FormatPinned(IEnumerable<string> pinned) =>
            string.Join(",", pinned);

        // section = ini [views] values (keys lower-cased by
        // IniDocument.SectionValues)
        public static ViewLayout ParseLayout(
            IReadOnlyDictionary<string, string>? section, string viewId)
        {
            var layout = new ViewLayout();
            if (section == null) return layout;
            if (section.TryGetValue("pinned", out var csv))
                layout.Pinned = ParsePinned(csv).Contains(viewId);
            layout.X = ParseNum(section, viewId + ".x");
            layout.Y = ParseNum(section, viewId + ".y");
            layout.W = ParseNum(section, viewId + ".w");
            layout.H = ParseNum(section, viewId + ".h");
            return layout;
        }

        private static double? ParseNum(
            IReadOnlyDictionary<string, string> section, string key)
        {
            if (section.TryGetValue(key, out var raw) &&
                double.TryParse(raw, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var v) &&
                !double.IsNaN(v) && !double.IsInfinity(v))
                return v;
            return null;
        }

        // (key, value) pairs for IniStore.SetManyAsync under
        // [views]; null value removes the key
        public static List<(string Key, string? Value)> LayoutEntries(
            string viewId, ViewLayout layout)
        {
            string? Fmt(double? v) => v.HasValue
                ? Math.Round(v.Value).ToString(
                    CultureInfo.InvariantCulture)
                : null;
            return new List<(string, string?)>
            {
                (viewId + ".x", Fmt(layout.X)),
                (viewId + ".y", Fmt(layout.Y)),
                (viewId + ".w", Fmt(layout.W)),
                (viewId + ".h", Fmt(layout.H)),
            };
        }
    }
}
