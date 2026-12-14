using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class IniTests
    {
        private const string Sample =
            "; comment\n" +
            "[config]\n" +
            "api_base_url=https://api.example/player\n" +
            "control_port=47831\n" +
            "\n" +
            "[auth]\n" +
            "token=old\n" +
            "[ui]\n" +
            "anchor=bottom-right\n";

        [Fact]
        public void ParseAndGet()
        {
            var doc = IniDocument.Parse(Sample);
            Assert.Equal("47831", doc.Get("config", "control_port"));
            Assert.Equal("old", doc.Get("auth", "token"));
            Assert.Equal("fallback", doc.Get("ui", "missing", "fallback"));
            Assert.Equal("", doc.Get("nope", "missing"));
        }

        [Fact]
        public void SetPreservesCommentsAndOtherKeys()
        {
            var doc = IniDocument.Parse(Sample);
            doc.Set("auth", "token", "new-token");
            var text = doc.ToString();
            Assert.Contains("; comment", text);
            Assert.Contains("api_base_url=https://api.example/player", text);
            Assert.Contains("token=new-token", text);
            Assert.DoesNotContain("token=old", text);
            Assert.Equal("new-token", IniDocument.Parse(text).Get("auth", "token"));
        }

        [Fact]
        public void SetAddsMissingKeyAndSection()
        {
            var doc = IniDocument.Parse(Sample);
            doc.Set("ui", "accent", "#7cfc9a");      // new key, existing section
            doc.Set("audio", "crossfade_on", "1");   // new section
            var reparsed = IniDocument.Parse(doc.ToString());
            Assert.Equal("#7cfc9a", reparsed.Get("ui", "accent"));
            Assert.Equal("bottom-right", reparsed.Get("ui", "anchor"));
            Assert.Equal("1", reparsed.Get("audio", "crossfade_on"));
        }

        [Fact]
        public void SetDropsDuplicates()
        {
            var doc = IniDocument.Parse("[auth]\ntoken=a\ntoken=b\n");
            doc.Set("auth", "token", "c");
            var text = doc.ToString();
            Assert.Contains("token=c", text);
            Assert.DoesNotContain("token=a", text);
            Assert.DoesNotContain("token=b", text);
        }

        [Fact]
        public void EqJsonValueWithEqualsAndBracesSurvives()
        {
            var doc = IniDocument.Parse("[audio]\neq_json={\"v\":2,\"on\":true}\n");
            Assert.Equal("{\"v\":2,\"on\":true}", doc.Get("audio", "eq_json"));
            doc.Set("audio", "eq_json", "{\"v\":2,\"on\":false}");
            Assert.Equal("{\"v\":2,\"on\":false}",
                IniDocument.Parse(doc.ToString()).Get("audio", "eq_json"));
        }

        [Fact]
        public void RemoveAndSectionValues()
        {
            var doc = IniDocument.Parse(
                "[keybinds]\nnext=ctrl+win+kp6\nSearch=ctrl+alt+win+f\n[ui]\nanchor=top-left\n");
            var values = doc.SectionValues("keybinds");
            Assert.Equal("ctrl+win+kp6", values["next"]);
            Assert.Equal("ctrl+alt+win+f", values["search"]);
            doc.Remove("keybinds", "next");
            Assert.False(doc.Has("keybinds", "next"));
            Assert.True(doc.Has("keybinds", "search"));
        }

        [Fact]
        public void EmptyAndNull()
        {
            Assert.Equal("", IniDocument.Parse(null).ToString());
            Assert.Equal("", IniDocument.Parse("").Get("a", "b"));
            var doc = IniDocument.Parse(null);
            doc.Set("auth", "token", "t");
            Assert.Equal("[auth]\ntoken=t\n", doc.ToString());
        }

        [Fact]
        public void ValueParsing()
        {
            Assert.True(IniValues.TryInt("205 ; ghostlier", out var i));
            Assert.Equal(205, i);
            Assert.True(IniValues.TryDouble("0.8", out var d));
            Assert.Equal(0.8, d);
            Assert.False(IniValues.TryInt("nope", out _));
            Assert.True(IniValues.Bool("1", false));
            Assert.False(IniValues.Bool("0", true));
            Assert.True(IniValues.Bool("", true));
            Assert.False(IniValues.Bool("garbage", false));
        }
    }
}
