using System;
using System.IO;
using Xunit;

namespace Laplaya.Core.Tests
{
    // options rework (oz dec 18 13:19 cst): bar buttons
    // enabled/disabled sections (disabled collapsed),
    // all-settings + keybinds expandable collapsed, each
    // expanded pane scrolls independently with capped
    // height so options doesn't scroll forever.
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
        [InlineData("all settings")]
        [InlineData("keybinds")]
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
        public void PanesScrollIndependentlyCapped()
        {
            var xaml = OptionsXaml();
            foreach (var panel in new[]
            {
                "BarButtonsPanel",
                "DisabledBarButtonsPanel",
                "AllSettingsPanel",
            })
            {
                var at = xaml.IndexOf(panel,
                    StringComparison.Ordinal);
                Assert.True(at > 0, panel);
                var before = xaml.Substring(
                    Math.Max(0, at - 200), Math.Min(200, at));
                // attribute order free: named scroll
                // viewers (AllSettingsScroll, pet focus)
                // carry x:Name before MaxHeight
                Assert.Matches(
                    "ScrollViewer[^>]*MaxHeight=", before);
            }
        }
    }
}
