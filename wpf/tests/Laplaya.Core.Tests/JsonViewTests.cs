using System.Linq;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class JsonViewTests
    {
        private const string Status =
            "daemon up on 127.0.0.1:47831\n" +
            "status file 3s old\n" +
            "{\"player\":{\"artist\":\"ozmos\",\"audit_tail\":[" +
            "{\"cmd\":\"hub-update\",\"decision\":\"yes\"}," +
            "{\"cmd\":\"play\",\"decision\":\"yes\"}]}," +
            "\"library\":[{\"title\":\"a\"},{\"title\":\"b\"}," +
            "{\"title\":\"c\"}],\"ok\":true}";

        [Fact]
        public void SectionsSplitPlainAndNamedJson()
        {
            var s = JsonView.Sections(Status);
            Assert.Equal("daemon up on 127.0.0.1:47831", s[0].Key);
            Assert.Contains(s, n => n.Key == "player");
            Assert.Contains(s, n => n.Key == "library" &&
                n.Summary == "3 items");
            var player = s.First(n => n.Key == "player");
            Assert.Contains(player.Children,
                n => n.Key == "audit_tail" && n.Summary == "2 items");
        }

        [Fact]
        public void LargeArraysStartCollapsed()
        {
            var many = "[" + string.Join(",",
                Enumerable.Range(0, 50)) + "]";
            var s = JsonView.Sections("{\"tracks\":" + many + "}");
            Assert.False(s[0].StartExpanded);
            Assert.Equal("50 items", s[0].Summary);
        }

        [Fact]
        public void FilterKeepsAncestors()
        {
            var s = JsonView.Filter(JsonView.Sections(Status),
                "hub-update");
            var player = Assert.Single(s);
            Assert.Equal("player", player.Key);
            Assert.True(player.StartExpanded);
        }

        [Fact]
        public void GraphicalRowPartsCarryKindGlyphKeyValue()
        {
            var s = JsonView.Sections(Status);
            var player = s.First(n => n.Key == "player");
            Assert.Equal("{}", player.Glyph);
            Assert.Equal("player", player.KeyText);
            Assert.Equal("2 fields", player.ValueText);
            var library = s.First(n => n.Key == "library");
            Assert.Equal("[]", library.Glyph);
            Assert.Equal("3 items", library.ValueText);
            var ok = s.First(n => n.Key == "ok");
            Assert.Equal("\u2713", ok.Glyph);
            Assert.Equal("true", ok.ValueText);
        }

        [Fact]
        public void SetExpandedRecursesEveryContainer()
        {
            var s = JsonView.SetExpanded(
                JsonView.Sections(Status), true);
            Assert.All(s.Where(n => n.Children.Count > 0),
                n => Assert.True(n.StartExpanded));
            var audit = s.First(n => n.Key == "player")
                .Children.First(n => n.Key == "audit_tail");
            Assert.True(audit.StartExpanded);
            JsonView.SetExpanded(s, false);
            Assert.False(audit.StartExpanded);
            Assert.All(s.Where(n => n.Children.Count > 0),
                n => Assert.False(n.StartExpanded));
        }

        [Fact]
        public void PrettyIndentsJsonKeepsPlain()
        {
            var p = JsonView.Pretty(Status);
            Assert.Contains("daemon up on", p);
            Assert.Contains("\n  \"player\": {", p);
        }

        [Fact]
        public void SummarizeIsOneLineWithCounts()
        {
            var line = JsonView.Summarize(
                "{\"audit_tail\":[1,2,3],\"ok\":true}");
            Assert.Equal("json · audit_tail (3 items) · ok=true", line);
            Assert.Equal("plain", JsonView.Summarize("plain"));
        }
    }
}
