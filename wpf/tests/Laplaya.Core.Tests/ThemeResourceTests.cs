using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Laplaya.Core.Tests
{
    // theme resource audit (oz dec 17 2026: '"fg" resource
    // not found' opening options all-settings -- the
    // expander asked FindResource("Fg"), the theme's
    // foreground token is "Ink", and wpf throws at runtime
    // for a missing key). every resource key referenced in
    // xaml ({Dynamic/StaticResource X}) or code
    // (FindResource/TryFindResource/Style/ResourceBrush/
    // Resources["X"]) must be defined by an x:Key somewhere
    // in the wpf tree. a typo'd key fails here, not on
    // oz's screen.
    public class ThemeResourceTests
    {
        private static string WpfRoot()
        {
            var dir = new DirectoryInfo(
                AppContext.BaseDirectory);
            for (var i = 0; i < 10 && dir != null; i++)
            {
                var candidate = Path.Combine(dir.FullName,
                    "wpf", "Themes", "Theme.xaml");
                if (File.Exists(candidate))
                    return Path.Combine(dir.FullName, "wpf");
                dir = dir.Parent;
            }
            throw new FileNotFoundException(
                "wpf/Themes/Theme.xaml not found walking " +
                "up from " + AppContext.BaseDirectory);
        }

        private static IEnumerable<string> SourceFiles(
            string root, string pattern) =>
            Directory.EnumerateFiles(root, pattern,
                    SearchOption.AllDirectories)
                .Where(f => !f.Contains(
                    Path.DirectorySeparatorChar + "obj" +
                    Path.DirectorySeparatorChar) &&
                    !f.Contains(
                    Path.DirectorySeparatorChar + "bin" +
                    Path.DirectorySeparatorChar) &&
                    !f.Contains(
                    Path.DirectorySeparatorChar + "tests" +
                    Path.DirectorySeparatorChar));

        [Fact]
        public void EveryReferencedResourceKeyIsDefined()
        {
            var root = WpfRoot();
            var defined = new HashSet<string>();
            foreach (var f in SourceFiles(root, "*.xaml"))
                foreach (Match m in Regex.Matches(
                    File.ReadAllText(f),
                    "x:Key=\"([^\"]+)\""))
                    defined.Add(m.Groups[1].Value);
            Assert.Contains("Ink", defined);

            var missing = new SortedSet<string>();
            void Ref(string key, string file)
            {
                if (!defined.Contains(key))
                    missing.Add(key + " (" +
                        Path.GetRelativePath(root, file) +
                        ")");
            }
            foreach (var f in SourceFiles(root, "*.xaml"))
                foreach (Match m in Regex.Matches(
                    File.ReadAllText(f),
                    "\\{(?:Dynamic|Static)Resource\\s+" +
                    "([A-Za-z0-9_.]+)\\}"))
                    Ref(m.Groups[1].Value, f);
            foreach (var f in SourceFiles(root, "*.cs"))
            {
                var s = File.ReadAllText(f);
                foreach (Match m in Regex.Matches(s,
                    "(?:FindResource|TryFindResource|Style|" +
                    "ResourceBrush)\\(\\s*\"([^\"]+)\""))
                    Ref(m.Groups[1].Value, f);
                foreach (Match m in Regex.Matches(s,
                    "Resources\\[\"([^\"]+)\"\\]"))
                    Ref(m.Groups[1].Value, f);
            }
            Assert.True(missing.Count == 0,
                "referenced resource keys with no x:Key " +
                "definition: " +
                string.Join(", ", missing));
        }

        [Fact]
        public void DarkThemeTextContrastAndExpander()
        {
            // oz dec 17 14:00 cst black-on-black settings:
            // ink/muted must contrast the grounds they sit
            // on, and all-settings must use the dark
            // expander (stock header is black).
            var root = WpfRoot();
            var theme = File.ReadAllText(Path.Combine(
                root, "Themes", "Theme.xaml"));
            (int, int, int) ColorOf(string key)
            {
                var m = Regex.Match(theme,
                    "x:Key=\"" + key +
                    "\" Color=\"#([0-9A-Fa-f]{6})\"");
                Assert.True(m.Success, key);
                var h = m.Groups[1].Value;
                return (Convert.ToInt32(h[..2], 16),
                        Convert.ToInt32(h[2..4], 16),
                        Convert.ToInt32(h[4..], 16));
            }
            double Contrast(
                (int R, int G, int B) a,
                (int R, int G, int B) b)
            {
                double Lum((int R, int G, int B) c)
                {
                    double F(int v)
                    {
                        var x = v / 255.0;
                        return x <= 0.03928 ? x / 12.92
                            : Math.Pow((x + 0.055) / 1.055, 2.4);
                    }
                    return 0.2126 * F(c.R) +
                           0.7152 * F(c.G) +
                           0.0722 * F(c.B);
                }
                var hi = Math.Max(Lum(a), Lum(b));
                var lo = Math.Min(Lum(a), Lum(b));
                return (hi + 0.05) / (lo + 0.05);
            }
            Assert.True(Contrast(ColorOf("Ink"),
                ColorOf("Bg")) > 7);
            Assert.True(Contrast(ColorOf("Ink"),
                ColorOf("Panel")) > 7);
            Assert.True(Contrast(ColorOf("Muted"),
                ColorOf("Bg")) > 4.5);
            Assert.True(Contrast(ColorOf("AccentInk"),
                ColorOf("Accent")) > 4.5);
            // oz dec 18 13:41 cst: palette selected row
            // white on light-yellow runtime accent.
            // selection ground is fixed teal-blue and
            // both selected text tones contrast it.
            Assert.True(Contrast(ColorOf("SelectionInk"),
                ColorOf("Selection")) > 4.5);
            Assert.True(Contrast(ColorOf("SelectionMuted"),
                ColorOf("Selection")) > 4.5);
            Assert.Contains(
                "hub:SelectionText.Enabled", theme);
            Assert.DoesNotContain(
                "IsSelected\" Value=\"True\">\n" +
                "                            <Setter TargetName=\"Bd\" Property=\"Background\"\n" +
                "                                    Value=\"{DynamicResource Accent}\"",
                theme);
            Assert.Contains("x:Key=\"DarkExpander\"", theme);
            var all = File.ReadAllText(Path.Combine(root,
                "..", "modules", "la.options",
                "OptionsWindow.AllSettings.cs"));
            Assert.Contains("\"DarkExpander\"", all);
            var bar = File.ReadAllText(Path.Combine(root,
                "..", "modules", "la.options",
                "OptionsWindow.BarButtons.cs"));
            Assert.Contains("\"MutedText\"", bar);
        }
    }
}
