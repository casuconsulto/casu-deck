using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // core-extraction step 8 (oz jan 1 2027,
    // contract v24): modules claim their config
    // sections by declaration; core keeps the
    // registry mechanism only. these pin the real
    // declarations: every module's claimed
    // sections register without collision, the
    // static registry carries nothing for a
    // claimed section, and ini.example parity
    // holds over static + declared together
    // (moved from Laplaya.Core.Tests, which
    // cannot reference module assemblies).
    [Collection("declared-commands")]
    public sealed class DeclaredModuleSettingsTests
    {
        private static ICasuModule[] AllModules() =>
            new ICasuModule[]
            {
                new CasuDeck.LaApprovals
                    .ApprovalsModule(),
                new CasuDeck.LaBroker.BrokerModule(),
                new CasuDeck.LaCast.CastModule(),
                new CasuDeck.LaIrc.IrcModule(),
                new CasuDeck.LaKeys.KeysModule(),
                new CasuDeck.LaLay.LayModule(),
                new CasuDeck.LaLibrary
                    .LibraryModule(),
                new CasuDeck.LaLogia.LogiaModule(),
                new CasuDeck.LaMidi.MidiModule(),
                new CasuDeck.LaOptions
                    .OptionsModule(),
                new CasuDeck.LaPalette
                    .PaletteModule(),
                new CasuDeck.LaPet.PetModule(),
                new CasuDeck.LaPrompt.PromptModule(),
                new CasuDeck.LaScreenshots
                    .ScreenshotsModule(),
                new CasuDeck.LaSearch.SearchModule(),
                new CasuDeck.LaThemes.ThemesModule(),
                new CasuDeck.LaToasts.ToastsModule(),
                new CasuDeck.LaTrackist
                    .TrackistModule(),
            };

        private static void RegisterAll()
        {
            foreach (var module in AllModules())
                if (module.ConfigSections.Count > 0)
                    DeclaredSettings.Register(module.Id,
                        module.ConfigSections,
                        module.SettingsRows);
        }

        [Fact]
        public void ClaimedSectionsRegisterClean()
        {
            try
            {
                RegisterAll();
                // la.screenshots is the first claim
                Assert.Equal("la.screenshots",
                    DeclaredSettings.OwnerOf(
                        "screenshots"));
                // step 6: la.logia claims [logia]
                Assert.Equal("la.logia",
                    DeclaredSettings.OwnerOf(
                        "logia"));
                Assert.DoesNotContain(
                    OptionsRegistry.All,
                    d => d.Section == "logia");
                var floor = ModuleSettings.Find(
                    "logia", "error_toast_floor",
                    null);
                Assert.NotNull(floor);
                Assert.Equal("error", floor!.Default);
                Assert.Equal(OptionApply.Live,
                    floor.Apply);
                // step 6: la.themes partial [ui]
                // claim (v25) -- theme keys owned,
                // shell [ui] rows stay static
                Assert.Equal("la.themes",
                    DeclaredSettings.OwnerOf("ui",
                        "theme"));
                Assert.Equal("la.themes",
                    DeclaredSettings.OwnerOf("ui",
                        "accent"));
                Assert.Null(DeclaredSettings.OwnerOf(
                    "ui", "anchor"));
                Assert.DoesNotContain(
                    OptionsRegistry.All,
                    d => d.Section == "ui" &&
                         (d.Key == "theme" ||
                          d.Key == "accent" ||
                          d.Key == "motion"));
                Assert.Contains(OptionsRegistry.All,
                    d => d.Section == "ui" &&
                         d.Key == "anchor");
                var motion = ModuleSettings.Find(
                    "ui", "motion", null);
                Assert.NotNull(motion);
                Assert.Equal("auto", motion!.Default);
                Assert.Equal(OptionKind.Enum,
                    motion.Kind);
                // core carries nothing for the
                // claimed section: no static rows,
                // no static excluded keys
                Assert.DoesNotContain(
                    OptionsRegistry.All,
                    d => d.Section == "screenshots");
                Assert.DoesNotContain(
                    OptionsRegistry.Excluded,
                    e => e.Section == "screenshots");
                // rows resolve module-down through
                // the declared table, apply tiers
                // and secret shape intact
                var enabled = ModuleSettings.Find(
                    "screenshots", "enabled", null);
                Assert.NotNull(enabled);
                Assert.Equal(OptionApply.DaemonReload,
                    enabled!.Apply);
                var token = ModuleSettings.Find(
                    "screenshots", "token", null);
                Assert.Equal(OptionKind.Secret,
                    token!.Kind);
                Assert.Equal(OptionApply.Restart,
                    token.Apply);
                Assert.Contains(
                    ModuleSettings.ExtraDefs(null),
                    d => d.Section == "screenshots" &&
                         d.Key == "watch_dirs");
                // every declared default validates
                foreach (var row in
                         DeclaredSettings.AllRows)
                {
                    var def = ModuleSettings
                        .ToOptionDef(row);
                    Assert.True(
                        OptionsRegistry.TryValidate(
                            def, def.Default,
                            out var normalized,
                            out var error),
                        def.Section + "/" + def.Key +
                        " default invalid: " + error);
                    Assert.Equal(def.Default,
                        normalized);
                }
            }
            finally
            {
                DeclaredSettings.Clear();
            }
        }

        [Fact]
        public void EveryIniExampleKeyIsCovered()
        {
            try
            {
                RegisterAll();
                var keys = IniExampleKeys();
                Assert.True(keys.Count >= 140,
                    "only parsed " + keys.Count +
                    " ini.example keys");
                var uncovered = keys
                    .Where(k => !OptionsRegistry
                        .IsCovered(k.Section, k.Key))
                    .Select(k => "[" + k.Section +
                                 "] " + k.Key)
                    .ToList();
                Assert.True(uncovered.Count == 0,
                    "ini.example keys missing from " +
                    "static registry + declared " +
                    "sections: " +
                    string.Join(", ", uncovered));
            }
            finally
            {
                DeclaredSettings.Clear();
            }
        }

        private static string IniExamplePath()
        {
            var dir = new DirectoryInfo(
                AppContext.BaseDirectory);
            for (var i = 0; i < 10 && dir != null; i++)
            {
                var candidate = Path.Combine(
                    dir.FullName,
                    "laplaya-remote.ini.example");
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }
            throw new FileNotFoundException(
                "laplaya-remote.ini.example not " +
                "found walking up from " +
                AppContext.BaseDirectory);
        }

        private static List<(string Section, string Key)>
            IniExampleKeys()
        {
            var keys = new List<(string, string)>();
            var section = "";
            foreach (var line in File.ReadAllLines(
                         IniExamplePath()))
            {
                var s = line.Trim();
                var head = Regex.Match(s,
                    @"^\[([^\]]+)\]$");
                if (head.Success)
                {
                    section = head.Groups[1].Value;
                    continue;
                }
                var m = Regex.Match(s,
                    @"^;\s*([A-Za-z0-9_.\-]+)=");
                if (m.Success && section != "")
                    keys.Add((section,
                        m.Groups[1].Value));
            }
            return keys;
        }
    }
}
