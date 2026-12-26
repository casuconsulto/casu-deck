using System;
using System.IO;
using Xunit;

namespace Laplaya.Core.Tests
{
    // options layout: left page rail with search on
    // top, one page in the main pane, no all-options
    // section (oz dec 26 2026). bar buttons
    // enabled/disabled sections (disabled collapsed)
    // scroll independently with capped height.
    public class OptionsLayoutTests
    {
        private static string OptionsXaml()
        {
            var dir = new DirectoryInfo(
                AppContext.BaseDirectory);
            for (var i = 0; i < 10 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName,
                    "modules", "la.options",
                    "OptionsWindow.xaml");
                if (File.Exists(candidate))
                    return File.ReadAllText(candidate);
                dir = dir.Parent;
            }
            throw new FileNotFoundException(
                "OptionsWindow.xaml not found");
        }

        [Theory]
        [InlineData("disabled")]
        [InlineData("keys")]
        [InlineData("daemon status")]
        public void SectionIsCollapsedExpander(string header)
        {
            var xaml = OptionsXaml();
            Assert.Contains(
                "Header=\"" + header + "\" IsExpanded=\"False\"",
                xaml);
        }

        [Fact]
        public void DaemonStatusHasTreeRawToggleAndScrollTarget()
        {
            var xaml = OptionsXaml();
            Assert.Contains("x:Name=\"OptionsScroll\"", xaml);
            Assert.Contains(
                "x:Name=\"DaemonStatusExpander\"", xaml);
            Assert.Contains("x:Name=\"DaemonStatusTree\"", xaml);
            Assert.Contains(
                "x:Name=\"DaemonRawToggle\"", xaml);
            Assert.Contains(
                "x:Name=\"DaemonStatusRawBox\"", xaml);
            Assert.Contains("{Binding Glyph}", xaml);
            Assert.Contains("{Binding KeyText}", xaml);
            Assert.Contains("{Binding ValueText}", xaml);
        }

        [Fact]
        public void RailSearchPagesNoAllOptions()
        {
            var xaml = OptionsXaml();
            Assert.Contains(
                "x:Name=\"SettingsSearchBox\"", xaml);
            Assert.Contains(
                "x:Name=\"PageRail\"", xaml);
            Assert.Contains(
                "x:Name=\"MainPage\"", xaml);
            Assert.Contains(
                "x:Name=\"SettingsPage\"", xaml);
            Assert.DoesNotContain("AllSettings", xaml);
            Assert.DoesNotContain("all settings", xaml);
            // search sits above the rail, rail left of
            // the main pane
            Assert.True(xaml.IndexOf(
                "SettingsSearchBox",
                StringComparison.Ordinal) <
                xaml.IndexOf("PageRail",
                    StringComparison.Ordinal));
            Assert.True(xaml.IndexOf("PageRail",
                StringComparison.Ordinal) <
                xaml.IndexOf("OptionsScroll",
                    StringComparison.Ordinal));
        }

        [Fact]
        public void PanesScrollIndependentlyCapped()
        {
            var xaml = OptionsXaml();
            foreach (var panel in new[]
            {
                "BarButtonsPanel",
                "DisabledBarButtonsPanel",
            })
            {
                var at = xaml.IndexOf(panel,
                    StringComparison.Ordinal);
                Assert.True(at > 0, panel);
                var before = xaml.Substring(
                    Math.Max(0, at - 200), Math.Min(200, at));
                // attribute order free
                Assert.Matches(
                    "ScrollViewer[^>]*MaxHeight=", before);
            }
        }
    }
}
