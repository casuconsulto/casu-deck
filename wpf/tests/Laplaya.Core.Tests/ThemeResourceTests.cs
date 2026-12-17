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
    }
}
