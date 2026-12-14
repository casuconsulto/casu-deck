using System;
using System.Collections.Generic;
using System.Text.Json;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class DialogueTests
    {
        private const string ApprovalStatus =
            "{\"ok\":true,\"boot_id\":\"b1\",\"status_seq\":7," +
            "\"pending_dialogues\":[{" +
            "\"id\":\"cmd-1\",\"kind\":\"approval\",\"origin\":\"mcp\"," +
            "\"title\":\"mcp request: volume\",\"body\":\"set volume to 40%\"," +
            "\"summary\":\"volume 0.4\",\"cmd\":\"volume\"," +
            "\"args\":{\"level\":0.4}," +
            "\"fields\":[{\"id\":\"approve\",\"label\":\"proceed?\"," +
            "\"type\":\"yes-no-other\",\"required\":true}]," +
            "\"created_at\":\"2026-12-14T20:00:00Z\"," +
            "\"expires_at\":\"2026-12-14T20:00:45Z\"}]," +
            "\"audit_tail\":[{" +
            "\"at\":\"2026-12-14T20:00:00Z\",\"event\":\"requested\"," +
            "\"id\":\"cmd-1\",\"origin\":\"mcp\",\"cmd\":\"volume\"," +
            "\"title\":\"mcp request: volume\"}]}";

        private const string DialogueStatus =
            "{\"pending_dialogues\":[{" +
            "\"id\":\"dlg-9\",\"kind\":\"dialogue\",\"origin\":\"mcp\"," +
            "\"title\":\"name it\",\"body\":\"pick a name\"," +
            "\"fields\":[" +
            "{\"id\":\"name\",\"label\":\"what should i call it?\"," +
            "\"type\":\"text\",\"required\":true,\"placeholder\":\"...\"}," +
            "{\"id\":\"pick\",\"label\":\"which one?\",\"type\":\"choice\"," +
            "\"options\":[\"a\",\"b\",\"c\"],\"required\":true}," +
            "{\"id\":\"go\",\"label\":\"proceed?\",\"type\":\"yes-no-other\"}," +
            "{\"id\":\"note\",\"label\":\"note\",\"type\":\"text\"," +
            "\"multiline\":true}]}]}";

        [Fact]
        public void ParseApprovalFromStatus()
        {
            var s = StatusSnapshot.Parse(ApprovalStatus);
            Assert.NotNull(s);
            var d = Assert.Single(s!.PendingDialogues);
            Assert.True(d.IsApproval);
            Assert.Equal("cmd-1", d.Id);
            Assert.Equal("mcp", d.Origin);
            Assert.Equal("volume", d.Cmd);
            Assert.Contains("0.4", d.ArgsJson);
            Assert.Equal("set volume to 40%", d.DisplayBody);
            Assert.NotNull(d.ExpiresAt);
            var f = Assert.Single(d.Fields);
            Assert.Equal(DialogueField.YesNoOther, f.Type);
            Assert.True(f.Required);
            Assert.Empty(s.DialogueParseErrors);
            var audit = Assert.Single(s.AuditTail);
            Assert.Equal("requested", audit.Event);
            Assert.Null(audit.Executed);
            Assert.Contains("requested", audit.Display);
            Assert.Contains("[mcp]", audit.Display);
        }

        [Fact]
        public void ParseDialogueFields()
        {
            var s = StatusSnapshot.Parse(DialogueStatus);
            var d = Assert.Single(s!.PendingDialogues);
            Assert.False(d.IsApproval);
            Assert.Equal(4, d.Fields.Count);
            Assert.Equal("...", d.Fields[0].Placeholder);
            Assert.Equal(new[] { "a", "b", "c" }, d.Fields[1].Options);
            Assert.True(d.Fields[3].Multiline);
            Assert.Equal("go", d.DecisionField!.Id);
        }

        [Fact]
        public void OlderDaemonStatusHasEmptyDialogueLists()
        {
            var s = StatusSnapshot.Parse("{\"title\":\"only\"}");
            Assert.NotNull(s);
            Assert.Empty(s!.PendingDialogues);
            Assert.Empty(s.AuditTail);
            Assert.Empty(s.DialogueParseErrors);
        }

        [Fact]
        public void MalformedDialoguesRefusedNotRendered()
        {
            // bad kind, duplicate field ids, choice w/o options,
            // unknown field type, oversized title, missing id:
            // all refused at parse, reasons collected
            var json = "{\"pending_dialogues\":[" +
                "{\"id\":\"a\",\"kind\":\"weird\",\"title\":\"t\"}," +
                "{\"id\":\"b\",\"kind\":\"dialogue\",\"fields\":[" +
                "{\"id\":\"x\",\"type\":\"text\"}," +
                "{\"id\":\"x\",\"type\":\"text\"}]}," +
                "{\"id\":\"c\",\"kind\":\"dialogue\",\"fields\":[" +
                "{\"id\":\"x\",\"type\":\"choice\",\"options\":[]}]}," +
                "{\"id\":\"d\",\"kind\":\"dialogue\",\"fields\":[" +
                "{\"id\":\"Bad Id\",\"type\":\"text\"}]}," +
                "{\"id\":\"e\",\"kind\":\"dialogue\",\"fields\":[" +
                "{\"id\":\"x\",\"type\":\"slider\"}]}," +
                "{\"kind\":\"dialogue\",\"title\":\"no id\"}," +
                "{\"id\":\"ok\",\"kind\":\"dialogue\",\"title\":\"fine\"}]}";
            var s = StatusSnapshot.Parse(json);
            var d = Assert.Single(s!.PendingDialogues);
            Assert.Equal("ok", d.Id);
            Assert.Equal(6, s.DialogueParseErrors.Count);
        }

        [Fact]
        public void ValidateCaps()
        {
            var d = new PendingDialogue
            {
                Id = "x",
                Kind = "dialogue",
                Title = new string('t', Dialogue.MaxTitleChars + 1),
                Body = new string('b', Dialogue.MaxBodyChars + 1),
            };
            for (int i = 0; i < Dialogue.MaxFields + 1; i++)
                d.Fields.Add(new DialogueField
                    { Id = "f" + i, Type = "text" });
            var errors = Dialogue.Validate(d);
            Assert.Contains(errors, e => e.Contains("title"));
            Assert.Contains(errors, e => e.Contains("body"));
            Assert.Contains(errors, e => e.Contains("fields"));

            var choice = new PendingDialogue { Id = "y", Kind = "dialogue" };
            var f = new DialogueField { Id = "pick", Type = "choice" };
            for (int i = 0; i < Dialogue.MaxOptions + 1; i++)
                f.Options.Add("o" + i);
            choice.Fields.Add(f);
            Assert.Contains(Dialogue.Validate(choice),
                e => e.Contains("options"));
        }

        [Fact]
        public void FieldIdRules()
        {
            Assert.True(Dialogue.IsValidFieldId("a-1_b"));
            Assert.False(Dialogue.IsValidFieldId(""));
            Assert.False(Dialogue.IsValidFieldId("Upper"));
            Assert.False(Dialogue.IsValidFieldId("has space"));
            Assert.False(Dialogue.IsValidFieldId(new string('a', 65)));
            Assert.False(Dialogue.IsValidFieldId(null));
        }

        private static PendingDialogue Approval() =>
            StatusSnapshot.Parse(ApprovalStatus)!.PendingDialogues[0];

        private static PendingDialogue Extraction() =>
            StatusSnapshot.Parse(DialogueStatus)!.PendingDialogues[0];

        [Fact]
        public void ApprovalYesPayload()
        {
            var args = Dialogue.BuildApprovalAnswerArgs(
                Approval(), "yes", via: "keybind");
            Assert.Equal("cmd-1", args["id"]!.GetValue<string>());
            Assert.Equal("yes", args["decision"]!.GetValue<string>());
            Assert.Null(args["other_kind"]);
            Assert.Null(args["text"]);
            Assert.Equal("keybind", args["via"]!.GetValue<string>());
            var answers = args["answers"]!.AsObject();
            Assert.Equal("yes",
                answers["approve"]!["decision"]!.GetValue<string>());
            Assert.Null(answers["approve"]!["other_kind"]);
        }

        [Fact]
        public void ApprovalOtherYesAndPayload()
        {
            var args = Dialogue.BuildApprovalAnswerArgs(Approval(),
                "other", "yes-and", "  then queue the next one  ");
            Assert.Equal("other", args["decision"]!.GetValue<string>());
            Assert.Equal("yes-and",
                args["other_kind"]!.GetValue<string>());
            Assert.Equal("then queue the next one",
                args["text"]!.GetValue<string>());
            Assert.Equal("wpf", args["via"]!.GetValue<string>());
        }

        [Fact]
        public void ApprovalOtherNoInsteadValidates()
        {
            var d = Approval();
            var answers = new Dictionary<string, FieldAnswer>
            {
                ["approve"] = FieldAnswer.YesNoOther(
                    "other", "no-instead", "play the other one"),
            };
            Assert.Empty(Dialogue.ValidateAnswers(d, answers));
            var args = Dialogue.BuildAnswerArgs(d, answers);
            Assert.Equal("no-instead",
                args["other_kind"]!.GetValue<string>());
        }

        [Fact]
        public void OtherNeedsKindAndText()
        {
            var d = Approval();
            var noText = new Dictionary<string, FieldAnswer>
            {
                ["approve"] = FieldAnswer.YesNoOther(
                    "other", "yes-and", "  "),
            };
            Assert.NotEmpty(Dialogue.ValidateAnswers(d, noText));
            var noKind = new Dictionary<string, FieldAnswer>
            {
                ["approve"] = FieldAnswer.YesNoOther(
                    "other", null, "something"),
            };
            Assert.NotEmpty(Dialogue.ValidateAnswers(d, noKind));
            var nothing = new Dictionary<string, FieldAnswer>();
            Assert.NotEmpty(Dialogue.ValidateAnswers(d, nothing));
        }

        [Fact]
        public void DialogueAnswersPayloadAndRequiredGating()
        {
            var d = Extraction();
            var partial = new Dictionary<string, FieldAnswer>
            {
                ["name"] = FieldAnswer.OfValue("  pond  "),
            };
            // pick is required and unanswered
            Assert.Contains(Dialogue.ValidateAnswers(d, partial),
                e => e.Contains("which one?"));

            var full = new Dictionary<string, FieldAnswer>
            {
                ["name"] = FieldAnswer.OfValue("  pond  "),
                ["pick"] = FieldAnswer.OfValue("b"),
                ["go"] = FieldAnswer.YesNoOther("no"),
                // note left blank: optional, omitted
            };
            Assert.Empty(Dialogue.ValidateAnswers(d, full));
            var args = Dialogue.BuildAnswerArgs(d, full);
            Assert.Equal("dlg-9", args["id"]!.GetValue<string>());
            // governing yes-no-other field mirrors to top level
            Assert.Equal("no", args["decision"]!.GetValue<string>());
            var answers = args["answers"]!.AsObject();
            Assert.Equal("pond", answers["name"]!.GetValue<string>());
            Assert.Equal("b", answers["pick"]!.GetValue<string>());
            Assert.Equal("no",
                answers["go"]!["decision"]!.GetValue<string>());
            Assert.False(answers.ContainsKey("note"));
        }

        [Fact]
        public void ChoiceMustBeAnOption()
        {
            var d = Extraction();
            var answers = new Dictionary<string, FieldAnswer>
            {
                ["name"] = FieldAnswer.OfValue("x"),
                ["pick"] = FieldAnswer.OfValue("not-offered"),
            };
            Assert.Contains(Dialogue.ValidateAnswers(d, answers),
                e => e.Contains("not one of the options"));
        }

        [Fact]
        public void TextOnlyDialogueSubmitsAsYes()
        {
            var s = StatusSnapshot.Parse(
                "{\"pending_dialogues\":[{\"id\":\"t1\"," +
                "\"kind\":\"dialogue\",\"fields\":[" +
                "{\"id\":\"q\",\"type\":\"text\",\"required\":true}]}]}");
            var d = s!.PendingDialogues[0];
            var args = Dialogue.BuildAnswerArgs(d,
                new Dictionary<string, FieldAnswer>
                {
                    ["q"] = FieldAnswer.OfValue("answer"),
                });
            Assert.Equal("yes", args["decision"]!.GetValue<string>());
            Assert.Null(args["other_kind"]);
            Assert.Equal("answer",
                args["answers"]!["q"]!.GetValue<string>());
        }

        [Fact]
        public void ApprovalWithoutFieldUsesReservedKey()
        {
            var d = new PendingDialogue
            {
                Id = "bare",
                Kind = "approval",
                Cmd = "pause",
            };
            Assert.Empty(Dialogue.Validate(d));
            Assert.NotEmpty(Dialogue.ValidateAnswers(d,
                new Dictionary<string, FieldAnswer>()));
            var args = Dialogue.BuildApprovalAnswerArgs(d, "no");
            Assert.Equal("no", args["decision"]!.GetValue<string>());
            Assert.Empty(args["answers"]!.AsObject());
            Assert.Equal("mcp request: pause", d.DisplayTitle);
            Assert.Equal("pause", d.DisplayBody);
        }

        [Fact]
        public void AuditListParsingAndArgs()
        {
            var entries = Dialogue.ParseAuditListJson(
                "{\"ok\":true,\"audit\":[{\"at\":\"2026-12-14T20:01:00Z\"," +
                "\"event\":\"approved\",\"id\":\"cmd-1\",\"origin\":\"mcp\"," +
                "\"cmd\":\"volume\",\"decision\":\"yes\",\"executed\":true}]}");
            var e = Assert.Single(entries);
            Assert.True(e.Executed);
            Assert.Contains("(executed)", e.Display);
            Assert.Empty(Dialogue.ParseAuditListJson("{\"ok\":true}"));
            Assert.Empty(Dialogue.ParseAuditListJson("garbage"));
            Assert.Equal(200,
                Dialogue.AuditListArgs()["limit"]!.GetValue<int>());
            Assert.Equal(500,
                Dialogue.AuditListArgs(9999)["limit"]!.GetValue<int>());
            Assert.Equal(1,
                Dialogue.AuditListArgs(0)["limit"]!.GetValue<int>());
        }

        [Fact]
        public void AuditKeysDedupeAcrossPolls()
        {
            var a = StatusSnapshot.Parse(ApprovalStatus)!.AuditTail[0];
            var b = StatusSnapshot.Parse(ApprovalStatus)!.AuditTail[0];
            Assert.Equal(a.Key, b.Key);
        }

        [Fact]
        public void SnoozeHidesThenReturns()
        {
            var snooze = new DialogueSnooze();
            var now = DateTimeOffset.Parse("2026-12-14T20:00:00Z");
            var first = new PendingDialogue { Id = "1" };
            var second = new PendingDialogue { Id = "2" };
            var pending = new List<PendingDialogue> { first, second };

            Assert.Same(first, snooze.NextToShow(pending, now));
            snooze.Snooze("1", now);
            Assert.True(snooze.IsSnoozed("1", now.AddSeconds(29)));
            Assert.False(snooze.IsSnoozed("1", now.AddSeconds(31)));
            // oldest snoozed: next card shows instead
            Assert.Same(second,
                snooze.NextToShow(pending, now.AddSeconds(5)));
            // snooze lapses: oldest is back on top
            Assert.Same(first,
                snooze.NextToShow(pending, now.AddSeconds(31)));
            // resolved ids are pruned, never born snoozed again
            snooze.Prune(new[] { "2" });
            Assert.False(snooze.IsSnoozed("1", now));
        }

        [Fact]
        public void CountdownFormatting()
        {
            var now = DateTimeOffset.Parse("2026-12-14T20:00:00Z");
            Assert.Equal("", Dialogue.FormatCountdown(null, now));
            Assert.Equal("expires in 45s",
                Dialogue.FormatCountdown(now.AddSeconds(45), now));
            Assert.Equal("expires in 4m 05s",
                Dialogue.FormatCountdown(now.AddSeconds(245), now));
            Assert.Equal("expired",
                Dialogue.FormatCountdown(now.AddSeconds(-1), now));
        }

        [Fact]
        public void AnswerPayloadIsValidJsonLine()
        {
            // the whole verb request round-trips as one json line
            var line = Protocol.BuildRequest(Dialogue.AnswerVerb,
                Dialogue.BuildApprovalAnswerArgs(Approval(),
                    "other", "no-instead", "skip it"));
            using var doc = JsonDocument.Parse(line);
            Assert.Equal("dialogue-answer",
                doc.RootElement.GetProperty("cmd").GetString());
            var args = doc.RootElement.GetProperty("args");
            Assert.Equal("other", args.GetProperty("decision").GetString());
            Assert.Equal("skip it", args.GetProperty("text").GetString());
        }
    }
}
