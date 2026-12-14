using System.Collections.Generic;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class AgentViewTests
    {
        private const string ViewStatus =
            "{\"views\":[{" +
            "\"view_id\":\"ingest-progress\",\"title\":\"pond ingest\"," +
            "\"present\":true,\"origin\":\"mcp\",\"ttl_secs\":3600," +
            "\"updated_at\":\"2026-12-14T20:06:00Z\"," +
            "\"expires_at\":\"2026-12-14T21:06:00Z\",\"blocks\":[" +
            "{\"type\":\"text\",\"text\":\"downloading 12/40\"}," +
            "{\"type\":\"progress\",\"label\":\"tracks\",\"value\":12,\"max\":40}," +
            "{\"type\":\"table\",\"columns\":[\"track\",\"state\"]," +
            "\"rows\":[[\"a\",\"done\"],[\"b\",\"fetching\"]]}," +
            "{\"type\":\"buttons\",\"buttons\":[" +
            "{\"id\":\"pause\",\"label\":\"pause ingest\"}," +
            "{\"id\":\"cancel\",\"label\":\"cancel\",\"danger\":true}]}," +
            "{\"type\":\"field\",\"field\":{\"id\":\"note\"," +
            "\"label\":\"note\",\"type\":\"text\",\"required\":true}}" +
            "]}]}";

        private static AgentView Ingest() =>
            StatusSnapshot.Parse(ViewStatus)!.Views[0];

        [Fact]
        public void ParseViewBlocks()
        {
            var s = StatusSnapshot.Parse(ViewStatus);
            var v = Assert.Single(s!.Views);
            Assert.Equal("ingest-progress", v.ViewId);
            Assert.True(v.Present);
            Assert.Equal(3600, v.TtlSecs);
            Assert.Equal(5, v.Blocks.Count);
            Assert.Equal("downloading 12/40", v.Blocks[0].TextValue);
            Assert.Equal(0.3, v.Blocks[1].ProgressFraction, 3);
            Assert.Equal("tracks · 12/40", v.Blocks[1].ProgressText);
            Assert.Equal(new[] { "track", "state" }, v.Blocks[2].Columns);
            Assert.Equal("fetching", v.Blocks[2].Rows[1][1]);
            Assert.True(v.Blocks[3].ButtonList[1].Danger);
            var field = Assert.Single(v.Fields);
            Assert.Equal("note", field.Id);
            Assert.True(field.Required);
            Assert.Empty(s.ViewParseErrors);
        }

        [Fact]
        public void ProgressPercentAndClamp()
        {
            var pct = new ViewBlock
                { Type = "progress", Label = "x", Percent = 30 };
            Assert.Equal(0.3, pct.ProgressFraction, 3);
            Assert.Equal("x · 30%", pct.ProgressText);
            var over = new ViewBlock
                { Type = "progress", Value = 50, Max = 40 };
            Assert.Equal(1.0, over.ProgressFraction);
            var bare = new ViewBlock { Type = "progress", Value = 25 };
            Assert.Equal(0.25, bare.ProgressFraction, 3);
        }

        [Fact]
        public void MalformedViewsRefused()
        {
            var json = "{\"views\":[" +
                "{\"view_id\":\"Bad Id\",\"title\":\"t\",\"blocks\":[" +
                "{\"type\":\"text\",\"text\":\"x\"}]}," +
                "{\"view_id\":\"no-title\",\"blocks\":[" +
                "{\"type\":\"text\",\"text\":\"x\"}]}," +
                "{\"view_id\":\"no-blocks\",\"title\":\"t\",\"blocks\":[]}," +
                "{\"view_id\":\"bad-block\",\"title\":\"t\",\"blocks\":[" +
                "{\"type\":\"iframe\",\"text\":\"https://evil\"}]}," +
                "{\"view_id\":\"wide\",\"title\":\"t\",\"blocks\":[" +
                "{\"type\":\"table\",\"columns\":[\"a\"]," +
                "\"rows\":[[\"1\",\"2\"]]}]}," +
                "{\"view_id\":\"dup-btn\",\"title\":\"t\",\"blocks\":[" +
                "{\"type\":\"buttons\",\"buttons\":[" +
                "{\"id\":\"go\",\"label\":\"go\"}," +
                "{\"id\":\"go\",\"label\":\"go again\"}]}]}," +
                "{\"view_id\":\"ok\",\"title\":\"fine\",\"blocks\":[" +
                "{\"type\":\"text\",\"text\":\"hi\"}]}]}";
            var s = StatusSnapshot.Parse(json);
            var v = Assert.Single(s!.Views);
            Assert.Equal("ok", v.ViewId);
            Assert.Equal(6, s.ViewParseErrors.Count);
        }

        [Fact]
        public void TableCellsArePlainTextOnly()
        {
            // numbers/bools render literally, structured cells
            // render empty -- nothing is interpreted as a link
            var s = StatusSnapshot.Parse(
                "{\"views\":[{\"view_id\":\"t\",\"title\":\"t\"," +
                "\"blocks\":[{\"type\":\"table\",\"columns\":[\"a\",\"b\",\"c\"]," +
                "\"rows\":[[42,true,{\"href\":\"https://x\"}]]}]}]}");
            var row = s!.Views[0].Blocks[0].Rows[0];
            Assert.Equal("42", row[0]);
            Assert.Equal("true", row[1]);
            Assert.Equal("", row[2]);
        }

        [Fact]
        public void ButtonActionPayloadCarriesFieldAnswers()
        {
            var v = Ingest();
            var answers = new Dictionary<string, FieldAnswer>
            {
                ["note"] = FieldAnswer.OfValue("  keep the flacs  "),
            };
            Assert.Empty(AgentViews.ValidateAction(v, "pause", answers));
            var args = AgentViews.BuildActionArgs(v, "pause", answers);
            Assert.Equal("ingest-progress",
                args["view_id"]!.GetValue<string>());
            Assert.Equal("pause", args["button"]!.GetValue<string>());
            Assert.Equal("keep the flacs",
                args["answers"]!["note"]!.GetValue<string>());
            Assert.Equal("wpf", args["via"]!.GetValue<string>());
        }

        [Fact]
        public void FieldSubmitHasNullButton()
        {
            var v = Ingest();
            var answers = new Dictionary<string, FieldAnswer>
            {
                ["note"] = FieldAnswer.OfValue("hi"),
            };
            var args = AgentViews.BuildActionArgs(v, null, answers);
            Assert.Null(args["button"]);
        }

        [Fact]
        public void RequiredFieldGatesButtonsButNotDanger()
        {
            var v = Ingest();
            var empty = new Dictionary<string, FieldAnswer>();
            // pause + field submit wait for the required note
            Assert.NotEmpty(AgentViews.ValidateAction(v, "pause", empty));
            Assert.NotEmpty(AgentViews.ValidateAction(v, null, empty));
            // cancel (danger) always works
            Assert.Empty(AgentViews.ValidateAction(v, "cancel", empty));
            // unknown button refused
            Assert.NotEmpty(AgentViews.ValidateAction(v, "explode",
                new Dictionary<string, FieldAnswer>
                {
                    ["note"] = FieldAnswer.OfValue("x"),
                }));
        }

        [Fact]
        public void CatalogContract()
        {
            Assert.Equal("laplaya-dialogue/v1", AgentViews.CatalogId);
            Assert.Contains("YesNoOther",
                AgentViews.CatalogComponents);
            var s = StatusSnapshot.Parse(
                "{\"supported_catalogs\":[\"laplaya-dialogue/v1\"]}");
            Assert.Equal(new[] { "laplaya-dialogue/v1" },
                s!.SupportedCatalogs);
            Assert.Empty(StatusSnapshot.Parse("{}")!
                .SupportedCatalogs);
        }

        [Fact]
        public void RenderSignatureStableAcrossPolls()
        {
            // same surface re-parsed from the next status poll:
            // identical signature, panel skips re-render
            Assert.Equal(Ingest().RenderSignature(),
                Ingest().RenderSignature());
            var changed = Ingest();
            changed.Blocks[1].Value = 13; // progress tick
            Assert.NotEqual(Ingest().RenderSignature(),
                changed.RenderSignature());
        }

        [Fact]
        public void AppendDetection()
        {
            var before = Ingest();
            var appended = Ingest();
            appended.Blocks.Add(new ViewBlock
            {
                Type = "text",
                TextValue = "one more line",
            });
            Assert.True(AgentViews.IsAppend(
                before.Blocks, appended.Blocks));
            // identical is a trivial append (no new elements)
            Assert.True(AgentViews.IsAppend(
                before.Blocks, Ingest().Blocks));
            // prefix edited = replace, not append
            var edited = Ingest();
            edited.Blocks[0].TextValue = "rewritten";
            edited.Blocks.Add(new ViewBlock
                { Type = "text", TextValue = "x" });
            Assert.False(AgentViews.IsAppend(
                before.Blocks, edited.Blocks));
            // shrunk = replace
            var shrunk = Ingest();
            shrunk.Blocks.RemoveAt(0);
            Assert.False(AgentViews.IsAppend(
                before.Blocks, shrunk.Blocks));
        }

        [Fact]
        public void PinnedCsvRoundTrip()
        {
            var pinned = AgentViews.ParsePinned(
                "ingest-progress, other-view ,ingest-progress,Bad Id,");
            Assert.Equal(new[] { "ingest-progress", "other-view" }, pinned);
            Assert.Equal("ingest-progress,other-view",
                AgentViews.FormatPinned(pinned));
            Assert.Empty(AgentViews.ParsePinned(null));
            Assert.Empty(AgentViews.ParsePinned(""));
        }

        [Fact]
        public void LayoutIniRoundTrip()
        {
            var section = new Dictionary<string, string>
            {
                ["pinned"] = "ingest-progress,other",
                ["ingest-progress.x"] = "120",
                ["ingest-progress.y"] = "80.6",
                ["ingest-progress.w"] = "420",
                ["ingest-progress.h"] = "300",
                ["other.x"] = "not-a-number",
            };
            var layout = AgentViews.ParseLayout(section,
                "ingest-progress");
            Assert.True(layout.Pinned);
            Assert.True(layout.HasPosition);
            Assert.True(layout.HasSize);
            Assert.Equal(120, layout.X);
            Assert.Equal(80.6, layout.Y);

            var other = AgentViews.ParseLayout(section, "other");
            Assert.True(other.Pinned);
            Assert.False(other.HasPosition); // garbage x dropped

            var entries = AgentViews.LayoutEntries("ingest-progress",
                layout);
            Assert.Equal(4, entries.Count);
            Assert.Equal(("ingest-progress.x", (string?)"120"),
                entries[0]);
            Assert.Equal(("ingest-progress.y", (string?)"81"),
                entries[1]);

            var bare = AgentViews.ParseLayout(null, "nope");
            Assert.False(bare.Pinned);
            Assert.False(bare.HasPosition);
        }
    }
}
