using System;
using System.IO;
using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // declared config-section registry (oz jan 1
    // 2027 core-extraction step 8, contract v24):
    // a module claims its ini section whole --
    // rows + excluded keys declared in-module,
    // host registers + persists the set, core
    // keeps mechanism only. real module
    // declarations are pinned in
    // Laplaya.Wpf.Tests; here the mechanism with
    // synthetic sets. each test clears the static
    // table it touched; the table is
    // process-static, so these run in the
    // declared-commands collection.
    [Collection("declared-commands")]
    public class DeclaredSettingsTests
    {
        private static ModuleConfigSectionDescriptor
            Section(string section,
                params (string Key, string Reason)[]
                    excluded) =>
            new ModuleConfigSectionDescriptor
            {
                Section = section,
                ExcludedKeys = excluded.Select(x =>
                    new ModuleConfigExcludedKeyDescriptor
                    {
                        Key = x.Key,
                        Reason = x.Reason,
                    }).ToArray(),
            };

        private static ModuleSettingsRowDescriptor Row(
            string section, string key,
            string kind = "text", string def = "",
            string apply = "") =>
            new ModuleSettingsRowDescriptor
            {
                Section = section,
                Key = key,
                Label = key + " label",
                Group = section,
                Kind = kind,
                Default = def,
                Help = key + " help",
                Apply = apply,
            };

        [Fact]
        public void RegisterResolvesRowsAndExcluded()
        {
            try
            {
                DeclaredSettings.Register("la.alpha",
                    new[]
                    {
                        Section("alpha",
                            ("paused",
                                "written toggle"),
                            ("state.*",
                                "written state")),
                    },
                    new[]
                    {
                        Row("alpha", "enabled", "bool",
                            "true", "daemon-reload"),
                        Row("alpha", "token", "secret",
                            "", "restart"),
                    });
                Assert.Equal("la.alpha",
                    DeclaredSettings.OwnerOf("ALPHA"));
                var def = ModuleSettings.Find("alpha",
                    "enabled", null);
                Assert.NotNull(def);
                Assert.Equal(OptionKind.Bool, def!.Kind);
                Assert.Equal(OptionApply.DaemonReload,
                    def.Apply);
                Assert.Equal(OptionKind.Secret,
                    ModuleSettings.Find("alpha",
                        "token", null)!.Kind);
                Assert.Equal(OptionApply.Restart,
                    ModuleSettings.Find("alpha",
                        "token", null)!.Apply);
                // parity: rows + excluded (exact and
                // pattern) cover, undeclared does not
                Assert.True(OptionsRegistry.IsCovered(
                    "alpha", "enabled"));
                Assert.True(OptionsRegistry.IsCovered(
                    "alpha", "paused"));
                Assert.True(OptionsRegistry.IsCovered(
                    "alpha", "state.open"));
                Assert.False(OptionsRegistry.IsCovered(
                    "alpha", "undeclared"));
                // declared rows merge into extra defs
                // module-down (no live rows)
                Assert.Contains(
                    ModuleSettings.ExtraDefs(null),
                    d => d.Section == "alpha" &&
                         d.Key == "enabled");
                // replace own set atomically
                DeclaredSettings.Register("la.alpha",
                    new[] { Section("alpha") },
                    new[] { Row("alpha", "renamed") });
                Assert.Null(ModuleSettings.Find(
                    "alpha", "enabled", null));
                Assert.NotNull(ModuleSettings.Find(
                    "alpha", "renamed", null));
            }
            finally
            {
                DeclaredSettings.Clear();
            }
        }

        [Fact]
        public void LiveRowWinsOverPersistedCopy()
        {
            try
            {
                DeclaredSettings.Register("la.alpha",
                    new[] { Section("alpha") },
                    new[]
                    {
                        Row("alpha", "mode", "text",
                            "old"),
                    });
                var live = Row("alpha", "mode", "text",
                    "new");
                var def = ModuleSettings.Find("alpha",
                    "mode", new[] { live });
                Assert.Equal("new", def!.Default);
            }
            finally
            {
                DeclaredSettings.Clear();
            }
        }

        [Fact]
        public void ClaimRefusalsNameTheOwner()
        {
            try
            {
                DeclaredSettings.Register("la.alpha",
                    new[] { Section("alpha") },
                    new[] { Row("alpha", "enabled") });
                // second claimant for the section
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredSettings.Register("la.beta",
                        new[] { Section("alpha") },
                        Array.Empty<
                            ModuleSettingsRowDescriptor>()));
                Assert.Contains("la.alpha", ex.Message);
                Assert.Contains("la.beta", ex.Message);
                // row outside declared sections
                ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredSettings.Register("la.beta",
                        new[] { Section("beta") },
                        new[] { Row("alpha", "x") }));
                Assert.Contains("outside", ex.Message);
                // pattern row refused
                ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredSettings.Register("la.beta",
                        new[] { Section("beta") },
                        new[] { Row("beta", "policy.*") }));
                Assert.Contains("pattern", ex.Message);
                // unknown kind / apply / bad default
                Assert.Throws<InvalidOperationException>(
                    () => DeclaredSettings.Register(
                        "la.beta",
                        new[] { Section("beta") },
                        new[]
                        {
                            Row("beta", "x", "wat"),
                        }));
                ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredSettings.Register("la.beta",
                        new[] { Section("beta") },
                        new[]
                        {
                            Row("beta", "x", "text", "",
                                "whenever"),
                        }));
                Assert.Contains("whenever", ex.Message);
                Assert.Throws<InvalidOperationException>(
                    () => DeclaredSettings.Register(
                        "la.beta",
                        new[] { Section("beta") },
                        new[]
                        {
                            Row("beta", "x", "bool",
                                "maybe"),
                        }));
                // row also excluded refused
                Assert.Throws<InvalidOperationException>(
                    () => DeclaredSettings.Register(
                        "la.beta",
                        new[]
                        {
                            Section("beta",
                                ("x", "written")),
                        },
                        new[] { Row("beta", "x") }));
                // failed registrations keep the
                // previous table serving
                Assert.Equal("la.alpha",
                    DeclaredSettings.OwnerOf("alpha"));
                Assert.Null(
                    DeclaredSettings.OwnerOf("beta"));
            }
            finally
            {
                DeclaredSettings.Clear();
            }
        }

        [Fact]
        public void StaticLeftoverRefusesClaim()
        {
            // [hub] still carries static registry
            // rows: claiming it is an unfinished
            // extraction, refused naming the row
            var ex = Assert.Throws<
                InvalidOperationException>(() =>
                DeclaredSettings.Register("la.beta",
                    new[] { Section("hub") },
                    Array.Empty<
                        ModuleSettingsRowDescriptor>()));
            Assert.Contains("static registry",
                ex.Message);
            Assert.Contains("hub", ex.Message);
        }

        [Fact]
        public void PersistSeedRoundTrip()
        {
            var dir = Directory.CreateDirectory(
                Path.Combine(Path.GetTempPath(),
                    "declared-settings-" +
                    Guid.NewGuid().ToString("N")));
            try
            {
                var row = Row("alpha", "limit", "int",
                    "50", "daemon-reload");
                row.Min = 1;
                row.Max = 10000;
                row.SliderMax = 500;
                DeclaredSettings.Register("la.alpha",
                    new[]
                    {
                        Section("alpha",
                            ("paused",
                                "written toggle")),
                    },
                    new[] { row });
                var path = DeclaredSettings.PathFor(
                    dir.FullName);
                DeclaredSettings.SaveToFile(path);
                DeclaredSettings.Clear();
                Assert.Equal(1,
                    DeclaredSettings.SeedFromFile(path));
                var def = ModuleSettings.Find("alpha",
                    "limit", null);
                Assert.NotNull(def);
                Assert.Equal(OptionKind.Int, def!.Kind);
                Assert.Equal("50", def.Default);
                Assert.Equal(1, def.Min);
                Assert.Equal(10000, def.Max);
                Assert.Equal(500, def.SliderMax);
                Assert.Equal(OptionApply.DaemonReload,
                    def.Apply);
                Assert.True(OptionsRegistry.IsCovered(
                    "alpha", "paused"));
                // corrupt table throws naming the path
                DeclaredSettings.Clear();
                File.WriteAllText(path, "{nope");
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    DeclaredSettings.SeedFromFile(path));
                Assert.Contains(path, ex.Message);
            }
            finally
            {
                DeclaredSettings.Clear();
                try { dir.Delete(true); } catch { }
            }
        }
    }
}
