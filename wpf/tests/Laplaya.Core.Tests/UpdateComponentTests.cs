using System.Collections.Generic;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // per-component feed + hash-diff plan
    // (docs/module-feed.md). hashes are fake 64-hex.
    public class UpdateComponentTests
    {
        private static string H(char c) => new string(c, 64);

        private static UpdateComponent Comp(string id,
            string kind, params (string Path, string Hash)[] files)
        {
            var c = new UpdateComponent
            {
                Id = id,
                Kind = kind,
                Version = "0.1.0+build.200.abc1234",
                Build = 200,
                ArtifactName = "casu-deck-" +
                    id.Replace(':', '-') + ".zip",
                ArtifactUrls = new List<string>
                {
                    "https://up.example/deck/x-200.zip",
                    "https://github.example/x.zip",
                },
                ArtifactSha256 = H('f'),
                ArtifactSize = 1234,
            };
            foreach (var (path, hash) in files)
                c.Files.Add(new ComponentFile
                {
                    Path = path,
                    ArtifactPath = kind == "module" &&
                        path.StartsWith("modules/" +
                            c.ModuleId + "/")
                        ? path.Substring(
                            ("modules/" + c.ModuleId + "/")
                                .Length)
                        : path,
                    Sha256 = hash,
                    Size = 10,
                });
            return c;
        }

        private static List<UpdateComponent> Feed() => new()
        {
            Comp("daemon", "daemon",
                ("laplaya.exe", H('a'))),
            Comp("shell", "shell",
                ("casu-deck.exe", H('b')),
                ("laplaya-wpf.exe", H('c'))),
            Comp("module:la.pet", "module",
                ("modules/la.pet/LaPet.dll", H('d')),
                ("modules/la.pet/pet.json", H('e'))),
        };

        private static Dictionary<string, string> Installed(
            bool daemon = true, bool shell = true,
            bool module = true) => new()
        {
            ["laplaya.exe"] = daemon ? H('a') : H('0'),
            ["casu-deck.exe"] = shell ? H('b') : H('0'),
            ["laplaya-wpf.exe"] = H('c'),
            ["modules/la.pet/LaPet.dll"] =
                module ? H('d') : H('0'),
            ["modules/la.pet/pet.json"] = H('e'),
        };

        private static UpdatePlan Plan(
            Dictionary<string, string> installed,
            bool moduleOnly = false) =>
            UpdatePlanner.Plan(Feed(), installed, "modules",
                moduleOnly);

        [Fact]
        public void PlanNothingChanged()
        {
            var plan = Plan(Installed());
            Assert.True(plan.NothingToDo);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.False(plan.ModuleOnlyChange);
            Assert.False(plan.ManifestIncomplete);
        }

        [Fact]
        public void PlanDaemonOnlyNoShellHandoff()
        {
            var plan = Plan(Installed(daemon: false));
            Assert.True(plan.DaemonChanged);
            Assert.True(plan.NeedsBrainReload);
            Assert.False(plan.ShellChanged);
            Assert.False(plan.NeedsShellHandoff);
            Assert.False(plan.ModuleOnlyChange);
            Assert.Single(plan.Changed);
        }

        [Fact]
        public void PlanShellOnlyNoBrainReload()
        {
            var plan = Plan(Installed(shell: false));
            Assert.True(plan.ShellChanged);
            Assert.True(plan.NeedsShellHandoff);
            Assert.False(plan.DaemonChanged);
            Assert.False(plan.NeedsBrainReload);
            Assert.Single(plan.Changed);
        }

        [Fact]
        public void PlanShellOnlyDaemonUntouched()
        {
            // oz dec 26 2026: shell-only apply restarts
            // the shell, daemon untouched -- even with a
            // module riding along
            var plan = Plan(Installed(shell: false,
                module: false));
            Assert.True(plan.ShellOnlyChange);
            Assert.True(plan.DaemonUntouched);
            Assert.False(plan.NeedsBrainReload);
            Assert.Contains("shell-only daemon-untouched",
                plan.Describe());
            var daemonToo = Plan(Installed(
                daemon: false, shell: false));
            Assert.False(daemonToo.ShellOnlyChange);
            Assert.False(daemonToo.DaemonUntouched);
        }

        [Fact]
        public void PlanModuleOnly()
        {
            var plan = Plan(Installed(module: false));
            Assert.True(plan.ModuleOnlyChange);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.Single(plan.Changed);
            Assert.Equal("module:la.pet",
                plan.Changed[0].Id);
        }

        [Fact]
        public void PlanModuleMissingInstallIsChanged()
        {
            var installed = Installed();
            installed.Remove("modules/la.pet/LaPet.dll");
            installed.Remove("modules/la.pet/pet.json");
            var plan = Plan(installed);
            Assert.True(plan.ModuleOnlyChange);
        }

        [Fact]
        public void PlanAllChanged()
        {
            var plan = Plan(Installed(daemon: false,
                shell: false, module: false));
            Assert.Equal(3, plan.Changed.Count);
            Assert.True(plan.NeedsBrainReload);
            Assert.True(plan.NeedsShellHandoff);
            Assert.False(plan.ModuleOnlyChange);
        }

        [Fact]
        public void PlanDaemonAndModuleNoShell()
        {
            var plan = Plan(Installed(daemon: false,
                module: false));
            Assert.Equal(2, plan.Changed.Count);
            Assert.True(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.False(plan.ModuleOnlyChange);
        }

        [Fact]
        public void PlanModuleOnlyRestrictionIgnoresDaemonShell()
        {
            // module.update class never authorizes daemon/
            // shell tiers, even when they changed too
            var plan = Plan(Installed(daemon: false,
                shell: false, module: false),
                moduleOnly: true);
            Assert.Single(plan.Verdicts);
            Assert.True(plan.ModuleOnlyChange);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.False(plan.ManifestIncomplete);
        }

        [Fact]
        public void PlanModuleOnlyNothingToDo()
        {
            var plan = Plan(Installed(daemon: false),
                moduleOnly: true);
            Assert.True(plan.NothingToDo);
        }

        private static List<UpdateComponent>
            FeedTwoModules()
        {
            var feed = Feed();
            feed.Add(Comp("module:la.irc", "module",
                ("modules/la.irc/LaIrc.dll", H('1'))));
            return feed;
        }

        private static Dictionary<string, string>
            InstalledTwoModules(bool pet = true,
                bool irc = true)
        {
            var installed = Installed(module: pet);
            installed["modules/la.irc/LaIrc.dll"] =
                irc ? H('1') : H('0');
            return installed;
        }

        [Fact]
        public void PlanScopedModulesOnlyThose()
        {
            // per-module scoped pull (oz dec 28 2026):
            // both modules + daemon changed, scope names
            // la.pet only -- the plan holds exactly it,
            // moduleOnly implied even when not passed.
            var installed = InstalledTwoModules(
                pet: false, irc: false);
            installed["laplaya.exe"] = H('0');
            var plan = UpdatePlanner.Plan(
                FeedTwoModules(), installed, "modules",
                moduleOnly: false, manifestErrors: null,
                moduleIds: new[] { "la.pet" });
            Assert.True(plan.ModuleOnly);
            Assert.True(plan.Scoped);
            Assert.Equal(new[] { "la.pet" },
                plan.RequestedModules);
            Assert.Empty(plan.MissingModules);
            Assert.Single(plan.Verdicts);
            Assert.Single(plan.Changed);
            Assert.Equal("module:la.pet",
                plan.Changed[0].Id);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.Contains("modules=la.pet only",
                plan.Describe());
        }

        [Fact]
        public void PlanScopedMissingModuleNamed()
        {
            var plan = UpdatePlanner.Plan(
                FeedTwoModules(),
                InstalledTwoModules(pet: false),
                "modules", moduleOnly: true,
                manifestErrors: null,
                moduleIds: new[] { "la.pet", "la.nope" });
            Assert.Equal(new[] { "la.nope" },
                plan.MissingModules);
            Assert.Single(plan.Verdicts);
            Assert.Contains("missing-modules=la.nope",
                plan.Describe());
        }

        [Fact]
        public void PlanScopedAllMissingPlansNothing()
        {
            // nothing-to-do by hash, but MissingModules
            // is the signal: the service must fail named
            // instead of reporting already-current.
            var plan = UpdatePlanner.Plan(
                FeedTwoModules(), InstalledTwoModules(),
                "modules", moduleOnly: true,
                manifestErrors: null,
                moduleIds: new[] { "la.nope" });
            Assert.Empty(plan.Verdicts);
            Assert.True(plan.NothingToDo);
            Assert.Equal(new[] { "la.nope" },
                plan.MissingModules);
        }

        [Fact]
        public void PlanScopedDedupesAndTrims()
        {
            var plan = UpdatePlanner.Plan(
                FeedTwoModules(), InstalledTwoModules(),
                "modules", moduleOnly: false,
                manifestErrors: null,
                moduleIds: new[]
                {
                    "la.pet", "LA.PET", " la.irc ",
                });
            Assert.Equal(2, plan.RequestedModules.Count);
            Assert.Empty(plan.MissingModules);
            Assert.Equal(2, plan.Verdicts.Count);
        }

        [Fact]
        public void PlanEmptyModuleIdsUnscoped()
        {
            var plan = UpdatePlanner.Plan(
                FeedTwoModules(), InstalledTwoModules(),
                "modules", moduleOnly: false,
                manifestErrors: null,
                moduleIds: new string[0]);
            Assert.False(plan.Scoped);
            Assert.Empty(plan.MissingModules);
            Assert.Equal(4, plan.Verdicts.Count);
        }

        [Fact]
        public void PlanManifestIncompleteWithoutShell()
        {
            var feed = Feed();
            feed.RemoveAll(c => c.Kind == "shell");
            var plan = UpdatePlanner.Plan(feed, Installed(),
                "modules", moduleOnly: false);
            Assert.True(plan.ManifestIncomplete);
            // module-only does not need daemon/shell entries
            var modulePlan = UpdatePlanner.Plan(feed,
                Installed(), "modules", moduleOnly: true);
            Assert.False(modulePlan.ManifestIncomplete);
        }

        [Fact]
        public void PlanRefusedDaemonIsIncomplete()
        {
            var plan = UpdatePlanner.Plan(Feed(),
                Installed(), "modules", moduleOnly: false,
                new List<string>
                {
                    "component daemon refused: no files",
                });
            Assert.True(plan.ManifestIncomplete);
            var moduleRefused = UpdatePlanner.Plan(Feed(),
                Installed(), "modules", moduleOnly: false,
                new List<string>
                {
                    "component module:la.pet refused: x",
                });
            Assert.False(moduleRefused.ManifestIncomplete);
        }

        private static string V2Json() =>
            "{\"build\":200," +
            "\"version\":\"0.1.0+build.200.abc1234\"," +
            "\"sha\":\"abc1234\"," +
            "\"zip_url\":\"https://up.example/deck/casu-deck-200.zip\"," +
            "\"zip_urls\":[\"https://up.example/deck/casu-deck-200.zip\"," +
            "\"https://github.example/casu-deck.zip\"]," +
            "\"zip_sha256\":\"" + H('9') + "\"," +
            "\"zip_size\":999," +
            "\"manifest_version\":2," +
            "\"components\":[" +
            "{\"id\":\"daemon\",\"kind\":\"daemon\"," +
            "\"version\":\"0.1.71+build.71.abc1234\",\"build\":71," +
            "\"history_url\":\"https://github.example/o/r/commits/main/go\"," +
            "\"history_paths\":[\"go\"]," +
            "\"artifact_name\":\"casu-deck-daemon.zip\"," +
            "\"artifact_urls\":[\"https://up.example/deck/casu-deck-daemon-200.zip\"," +
            "\"https://github.example/casu-deck-daemon.zip\"]," +
            "\"artifact_sha256\":\"" + H('f') + "\"," +
            "\"artifact_size\":1234," +
            "\"files\":[{\"path\":\"laplaya.exe\"," +
            "\"artifact_path\":\"laplaya.exe\",\"sha256\":\"" +
            H('a') + "\",\"size\":10}]}," +
            "{\"id\":\"module:la.pet\",\"kind\":\"module\"," +
            "\"version\":\"0.3.8+build.8.abc1234\",\"build\":8," +
            "\"history_url\":\"https://github.example/o/r/commits/main/modules/la.pet\"," +
            "\"history_paths\":[\"modules/la.pet\",\"wpf/Pet\"]," +
            "\"artifact_name\":\"casu-deck-module-la.pet.zip\"," +
            "\"artifact_urls\":[\"https://up.example/deck/m-200.zip\"]," +
            "\"artifact_sha256\":\"" + H('f') + "\"," +
            "\"artifact_size\":55," +
            "\"files\":[{\"path\":\"modules/la.pet/LaPet.dll\"," +
            "\"artifact_path\":\"LaPet.dll\",\"sha256\":\"" +
            H('d') + "\",\"size\":10}]}" +
            "]}";

        [Fact]
        public void ParsesManifestV2BesideV1Fields()
        {
            var info = UpdateInfo.Parse(V2Json());
            Assert.NotNull(info);
            // v1 fields intact for old updaters
            Assert.Equal(200, info!.Build);
            Assert.Equal(H('9'), info.ZipSha256);
            Assert.Equal(2, info.ZipUrls.Count);
            // v2 components
            Assert.Equal(2, info.ManifestVersion);
            Assert.True(info.HasComponents);
            Assert.Equal(2, info.Components.Count);
            Assert.Empty(info.ComponentErrors);
            // per-artifact versions: daemon build 71 and
            // la.pet build 8 inside snapshot 200 -- the
            // snapshot is not any component's build
            Assert.Equal(71, info.Components[0].Build);
            Assert.Contains("/commits/main/go",
                info.Components[0].HistoryUrl);
            var module = info.Components[1];
            Assert.Equal(8, module.Build);
            Assert.Equal("0.3.8+build.8.abc1234",
                module.Version);
            Assert.Contains("/commits/main/modules/la.pet",
                module.HistoryUrl);
            Assert.Equal(2, module.HistoryPaths.Count);
            Assert.True(module.IsModule);
            Assert.Equal("la.pet", module.ModuleId);
            Assert.Equal("LaPet.dll",
                module.Files[0].ArtifactPath);
            Assert.Equal("modules/la.pet/LaPet.dll",
                module.Files[0].Path);
        }

        [Fact]
        public void RefusesNonHttpHistoryUrl()
        {
            var json = V2Json().Replace(
                "https://github.example/o/r/commits/main/go",
                "file:///etc/passwd");
            var info = UpdateInfo.Parse(json);
            Assert.NotNull(info);
            Assert.Single(info!.Components); // module survives
            Assert.Contains("history url",
                info.ComponentErrors[0]);
        }

        [Fact]
        public void ParsesManifestV1NoComponents()
        {
            var info = UpdateInfo.Parse(
                "{\"build\":123,\"zip_url\":\"https://x/y.zip\"," +
                "\"zip_sha256\":\"" + H('9') + "\"}");
            Assert.NotNull(info);
            Assert.Equal(1, info!.ManifestVersion);
            Assert.False(info.HasComponents);
            Assert.Empty(info.Components);
        }

        [Fact]
        public void RefusesMalformedComponents()
        {
            var json = V2Json().Replace(
                "\"path\":\"laplaya.exe\"",
                "\"path\":\"../laplaya.exe\"");
            var info = UpdateInfo.Parse(json);
            Assert.NotNull(info);
            Assert.Single(info!.Components); // module survives
            Assert.Single(info.ComponentErrors);
            Assert.Contains("daemon", info.ComponentErrors[0]);
        }

        [Fact]
        public void RefusesProtectedAndTraversalPaths()
        {
            Assert.False(ComponentManifest
                .IsSafeRelativePath("../evil.exe"));
            Assert.False(ComponentManifest
                .IsSafeRelativePath("modules/../../evil"));
            Assert.False(ComponentManifest
                .IsSafeRelativePath("/abs/path"));
            Assert.False(ComponentManifest
                .IsSafeRelativePath("C:/evil.exe"));
            Assert.True(ComponentManifest
                .IsSafeRelativePath("modules/la.pet/x.dll"));
            var ini = Comp("module:la.pet", "module",
                ("modules/la.pet/laplaya-remote.ini", H('d')));
            Assert.Contains("protected",
                ComponentManifest.Validate(ini));
        }

        [Fact]
        public void RefusesCrossTierFiles()
        {
            // module.update must never reach shell/daemon
            var evilModule = Comp("module:la.pet", "module",
                ("casu-deck.exe", H('d')));
            Assert.Contains("outside",
                ComponentManifest.Validate(evilModule));
            var evilDaemon = Comp("daemon", "daemon",
                ("casu-deck.exe", H('a')));
            Assert.Contains("shell exe",
                ComponentManifest.Validate(evilDaemon));
            var evilShell = Comp("shell", "shell",
                ("laplaya.exe", H('b')));
            Assert.Contains("daemon exe",
                ComponentManifest.Validate(evilShell));
            // renamed daemon exe is equally cross-tier
            var evilShell2 = Comp("shell", "shell",
                ("casu-daemon.exe", H('b')));
            Assert.Contains("daemon exe",
                ComponentManifest.Validate(evilShell2));
            foreach (var c in Feed())
                Assert.Equal("",
                    ComponentManifest.Validate(c));
        }

        [Fact]
        public void ArtifactHashMismatchRefused()
        {
            var c = Feed()[0];
            Assert.Equal("", UpdatePlanner.VerifyArtifact(
                c, H('f'), 1234));
            Assert.Contains("sha256 mismatch",
                UpdatePlanner.VerifyArtifact(c, H('0'), 1234));
            Assert.Contains("size mismatch",
                UpdatePlanner.VerifyArtifact(c, H('f'), 999));
            Assert.Contains("sha256 mismatch",
                UpdatePlanner.VerifyArtifact(c, "", 1234));
        }

        [Fact]
        public void StagedHashMismatchRefused()
        {
            var c = Feed()[2];
            var ok = new Dictionary<string, string>
            {
                ["LaPet.dll"] = H('d'),
                ["pet.json"] = H('e'),
            };
            Assert.Empty(UpdatePlanner.VerifyStaged(c, ok));
            var bad = new Dictionary<string, string>
            {
                ["LaPet.dll"] = H('0'),
                ["pet.json"] = H('e'),
            };
            Assert.Single(UpdatePlanner.VerifyStaged(c, bad));
            var missing = new Dictionary<string, string>
            {
                ["LaPet.dll"] = H('d'),
            };
            Assert.Single(
                UpdatePlanner.VerifyStaged(c, missing));
        }

        [Fact]
        public void ModulesDirRemapsInstalledPath()
        {
            var c = Feed()[2];
            Assert.Equal("modules/la.pet/LaPet.dll",
                ComponentManifest.MapInstalledPath(
                    c, c.Files[0], "modules"));
            Assert.Equal("mods/la.pet/LaPet.dll",
                ComponentManifest.MapInstalledPath(
                    c, c.Files[0], "mods"));
            var daemon = Feed()[0];
            Assert.Equal("laplaya.exe",
                ComponentManifest.MapInstalledPath(
                    daemon, daemon.Files[0], "mods"));
        }

        [Fact]
        public void PendingSwapMarkerRoundTrips()
        {
            var marker = new PendingModuleSwap
            {
                ModuleId = "la.pet",
                // module's own build; snapshot is provenance
                Build = 8,
                Snapshot = 273,
                Version = "0.3.8+build.8.abc1234",
                StagedDir = PendingModuleSwap
                    .StagedDirName("la.pet", 8),
                ArtifactSha256 = H('f'),
                StagedAt = "2026-12-19T20:00:00Z",
            };
            Assert.Equal("la.pet.staged-8",
                marker.StagedDir);
            Assert.Equal("la.pet.pending.json",
                PendingModuleSwap.MarkerName("la.pet"));
            var parsed = PendingModuleSwap.Parse(
                marker.ToJson());
            Assert.NotNull(parsed);
            Assert.Equal("la.pet", parsed!.ModuleId);
            Assert.Equal(8, parsed.Build);
            Assert.Equal(273, parsed.Snapshot);
            Assert.Equal(marker.StagedDir, parsed.StagedDir);
            Assert.Null(PendingModuleSwap.Parse("{}"));
            Assert.Null(PendingModuleSwap.Parse("nope"));
        }

        private static string ChannelJson(int build,
            string dllHash) =>
            "{\"channel_version\":1,\"module_id\":\"la.pet\"," +
            "\"base_snapshot\":200,\"sha\":\"def5678\"," +
            "\"published_at\":\"2026-12-20T08:00:00Z\"," +
            "\"component\":{\"id\":\"module:la.pet\"," +
            "\"kind\":\"module\"," +
            "\"version\":\"0.4." + build + "+build." + build +
            ".def5678\",\"build\":" + build + "," +
            "\"history_url\":\"https://github.example/o/r/commits/main/modules/la.pet\"," +
            "\"history_paths\":[\"modules/la.pet\"]," +
            "\"artifact_name\":\"casu-deck-module-la.pet.zip\"," +
            "\"artifact_urls\":[\"https://up.example/deck/casu-deck-module-la.pet-" +
            build + ".zip\"]," +
            "\"artifact_sha256\":\"" + H('f') + "\"," +
            "\"artifact_size\":55," +
            "\"files\":[{\"path\":\"modules/la.pet/LaPet.dll\"," +
            "\"artifact_path\":\"LaPet.dll\",\"sha256\":\"" +
            dllHash + "\",\"size\":10}]}}";

        [Fact]
        public void ChannelAheadOfSnapshotMergesAndPlansModuleOnly()
        {
            var info = UpdateInfo.Parse(V2Json());
            Assert.NotNull(info);
            Assert.Equal(200, info!.Build); // snapshot
            var channel = ModuleChannelFeed.ParseChannel(
                ChannelJson(9, H('1')));
            Assert.Empty(channel.Errors);
            Assert.NotNull(channel.Component);
            Assert.Equal(200, channel.BaseSnapshot);
            var notes = ModuleChannelFeed.Merge(
                info.Components,
                new[] { channel.Component! },
                out var newer);
            Assert.Equal(new[] { "module:la.pet" }, newer);
            Assert.Contains("ahead of snapshot", notes[0]);
            // snapshot number untouched by the merge
            Assert.Equal(200, info.Build);
            var module = info.Components.Find(
                c => c.IsModule);
            Assert.Equal(9, module!.Build);
            // plan against installed snapshot-era files:
            // module-only change, no brain/shell tiers
            var installed = new Dictionary<string, string>
            {
                ["laplaya.exe"] = H('a'),
                ["modules/la.pet/LaPet.dll"] = H('d'),
            };
            var plan = UpdatePlanner.Plan(info.Components,
                installed, "modules", moduleOnly: true);
            Assert.True(plan.ModuleOnlyChange);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
        }

        [Fact]
        public void ChannelNotAheadNeverDowngrades()
        {
            var info = UpdateInfo.Parse(V2Json());
            var channel = ModuleChannelFeed.ParseChannel(
                ChannelJson(8, H('1'))); // equal build
            var notes = ModuleChannelFeed.Merge(
                info!.Components,
                new[] { channel.Component! },
                out var newer);
            Assert.Empty(newer);
            Assert.Contains("snapshot entry stands",
                notes[0]);
            var module = info.Components.Find(
                c => c.IsModule);
            Assert.Equal(H('d'), module!.Files[0].Sha256);
        }

        [Fact]
        public void ChannelComponentValidatedLikeManifest()
        {
            // traversal path inside channel component is
            // refused by the shared v2 validation
            var bad = ChannelJson(9, H('1')).Replace(
                "modules/la.pet/LaPet.dll",
                "../LaPet.dll");
            var channel = ModuleChannelFeed.ParseChannel(bad);
            Assert.Null(channel.Component);
            Assert.NotEmpty(channel.Errors);
            // module_id mismatch refused
            var mismatched = ModuleChannelFeed.ParseChannel(
                ChannelJson(9, H('1')).Replace(
                    "\"module_id\":\"la.pet\"",
                    "\"module_id\":\"la.other\""));
            Assert.Null(mismatched.Component);
            Assert.Contains("does not match",
                mismatched.Errors[0]);
        }

        [Fact]
        public void ParsesModuleChannelRefsBesideV2()
        {
            var json = V2Json().Replace(
                "\"components\":[",
                "\"module_channels\":[{\"id\":\"la.pet\"," +
                "\"urls\":[\"https://up.example/deck/module-la.pet.json\"," +
                "\"https://github.example/module-la.pet.json\"]}," +
                "{\"id\":\"bad/id\",\"urls\":[\"https://x/y.json\"]}]," +
                "\"components\":[");
            var info = UpdateInfo.Parse(json);
            Assert.NotNull(info);
            Assert.Single(info!.ModuleChannels);
            Assert.Equal("la.pet",
                info.ModuleChannels[0].Id);
            Assert.Equal(2,
                info.ModuleChannels[0].Urls.Count);
            Assert.Contains(info.ComponentErrors,
                e => e.Contains("module channel refused"));
        }


        // declared artifacts (docs/module-feed.md):
        // kind=artifact, id artifact:<id>, own dests only.
        private static List<UpdateComponent> FeedArtifact(
            string restart = "none")
        {
            var feed = Feed();
            var art = Comp("artifact:deck-auth", "artifact",
                ("deck-auth.exe", H('7')));
            art.Restart = restart;
            feed.Add(art);
            return feed;
        }

        [Fact]
        public void ArtifactValidatesAndRefusesCrossTier()
        {
            var ok = Comp("artifact:deck-auth", "artifact",
                ("deck-auth.exe", H('7')));
            Assert.Equal("",
                ComponentManifest.Validate(ok));
            Assert.True(ok.IsArtifact);
            Assert.Equal("deck-auth", ok.ArtifactId);
            foreach (var path in new[]
            {
                "modules/la.pet/x.dll", // module tier
                "casu-deck.exe",        // shell launcher
                "casu-deck-shell.exe",  // shell
                "laplaya-wpf.exe",      // legacy shell
                "casu-daemon.exe",      // daemon
                "laplaya.exe",          // legacy daemon
                "tools/casu-daemon.exe",
                "../deck-auth.exe",     // traversal
            })
            {
                var evil = Comp("artifact:deck-auth",
                    "artifact", (path, H('7')));
                Assert.NotEqual("",
                    ComponentManifest.Validate(evil));
            }
            var badId = Comp("artifact:Deck/Auth",
                "artifact", ("deck-auth.exe", H('7')));
            Assert.Contains("artifact:<id>",
                ComponentManifest.Validate(badId));
            var badRestart = Comp("artifact:deck-auth",
                "artifact", ("deck-auth.exe", H('7')));
            badRestart.Restart = "everything";
            Assert.Contains("restart",
                ComponentManifest.Validate(badRestart));
        }

        [Fact]
        public void PlanArtifactOnlyNoRestart()
        {
            var installed = Installed();
            installed["deck-auth.exe"] = H('0');
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                installed, "modules", moduleOnly: false);
            Assert.True(plan.AnyArtifactChanged);
            Assert.False(plan.ModuleOnlyChange);
            Assert.True(plan.NoRestartChange);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.Single(plan.Changed);
            Assert.Equal("artifact:deck-auth",
                plan.Changed[0].Id);
            Assert.False(plan.ManifestIncomplete);
        }

        [Fact]
        public void PlanArtifactMissingInstallIsChanged()
        {
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                Installed(), "modules", moduleOnly: false);
            Assert.True(plan.AnyArtifactChanged);
            Assert.True(plan.NoRestartChange);
        }

        [Fact]
        public void PlanArtifactRestartTiers()
        {
            var installed = Installed();
            installed["deck-auth.exe"] = H('0');
            var shell = UpdatePlanner.Plan(
                FeedArtifact("shell"), installed,
                "modules", moduleOnly: false);
            Assert.True(shell.NeedsShellHandoff);
            Assert.False(shell.NeedsBrainReload);
            var daemon = UpdatePlanner.Plan(
                FeedArtifact("daemon"), installed,
                "modules", moduleOnly: false);
            Assert.True(daemon.NeedsBrainReload);
            Assert.False(daemon.NeedsShellHandoff);
        }

        [Fact]
        public void PlanScopedArtifactOnlyThat()
        {
            // daemon + module + artifact all changed;
            // scope names the artifact only.
            var installed = Installed(daemon: false,
                module: false);
            installed["deck-auth.exe"] = H('0');
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                installed, "modules", moduleOnly: false,
                manifestErrors: null, moduleIds: null,
                componentIds: new[] { "artifact:deck-auth" });
            Assert.True(plan.Scoped);
            Assert.False(plan.ModuleOnly);
            Assert.Single(plan.Verdicts);
            Assert.Single(plan.Changed);
            Assert.Equal("artifact:deck-auth",
                plan.Changed[0].Id);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
            Assert.False(plan.ManifestIncomplete);
            Assert.Contains(
                "components=artifact:deck-auth only",
                plan.Describe());
        }

        [Fact]
        public void PlanScopedMissingArtifactNamed()
        {
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                Installed(), "modules", moduleOnly: false,
                manifestErrors: null, moduleIds: null,
                componentIds: new[]
                {
                    "artifact:deck-auth", "artifact:nope",
                });
            Assert.Equal(new[] { "artifact:nope" },
                plan.MissingComponents);
            Assert.Empty(plan.MissingModules);
            Assert.Single(plan.Verdicts);
        }

        [Fact]
        public void PlanModuleOnlyIgnoresArtifact()
        {
            // module.update class does not pull artifacts
            var installed = Installed(module: false);
            installed["deck-auth.exe"] = H('0');
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                installed, "modules", moduleOnly: true);
            Assert.Single(plan.Verdicts);
            Assert.True(plan.ModuleOnlyChange);
            Assert.False(plan.AnyArtifactChanged);
        }

        [Fact]
        public void PlanModuleOnlyPlusArtifactScopeUnion()
        {
            // channel step: all modules plus the named
            // channel-ahead artifact; daemon/shell never.
            var installed = Installed(daemon: false,
                module: false);
            installed["deck-auth.exe"] = H('0');
            var plan = UpdatePlanner.Plan(FeedArtifact(),
                installed, "modules", moduleOnly: true,
                manifestErrors: null, moduleIds: null,
                componentIds: new[] { "artifact:deck-auth" });
            Assert.Equal(2, plan.Verdicts.Count);
            Assert.Equal(2, plan.Changed.Count);
            Assert.True(plan.AnyArtifactChanged);
            Assert.True(plan.AnyModuleChanged);
            Assert.False(plan.NeedsBrainReload);
            Assert.False(plan.NeedsShellHandoff);
        }

        [Fact]
        public void ArtifactChannelMergesAheadOfSnapshot()
        {
            var feed = FeedArtifact();
            var channelJson =
                "{\"channel_version\":1," +
                "\"component_id\":\"artifact:deck-auth\"," +
                "\"artifact_id\":\"deck-auth\"," +
                "\"base_snapshot\":200," +
                "\"component\":{\"id\":\"artifact:deck-auth\"," +
                "\"kind\":\"artifact\",\"restart\":\"none\"," +
                "\"version\":\"0.1.9+build.9.def5678\"," +
                "\"build\":201," +
                "\"artifact_name\":\"casu-deck-artifact-deck-auth.zip\"," +
                "\"artifact_urls\":[\"https://github.example/a.zip\"]," +
                "\"artifact_sha256\":\"" + H('f') + "\"," +
                "\"artifact_size\":55," +
                "\"files\":[{\"path\":\"deck-auth.exe\"," +
                "\"artifact_path\":\"deck-auth.exe\"," +
                "\"sha256\":\"" + H('8') + "\",\"size\":10}]}}";
            var channel = ModuleChannelFeed.ParseChannel(
                channelJson);
            Assert.Empty(channel.Errors);
            Assert.NotNull(channel.Component);
            Assert.Equal("artifact:deck-auth",
                channel.ComponentId);
            var notes = ModuleChannelFeed.Merge(feed,
                new[] { channel.Component! },
                out var newer);
            Assert.Equal(new[] { "artifact:deck-auth" },
                newer);
            Assert.Contains("ahead of snapshot", notes[0]);
            var art = feed.Find(c => c.IsArtifact);
            Assert.Equal(201, art!.Build);
        }

        [Fact]
        public void ParsesArtifactChannelRefsBesideV2()
        {
            var json = V2Json().Replace(
                "\"components\":[",
                "\"artifact_channels\":[{\"id\":\"deck-auth\"," +
                "\"urls\":[\"https://github.example/artifact-deck-auth.json\"]}]," +
                "\"components\":[");
            var info = UpdateInfo.Parse(json);
            Assert.NotNull(info);
            Assert.Single(info!.ArtifactChannels);
            Assert.Equal("deck-auth",
                info.ArtifactChannels[0].Id);
        }

        [Fact]
        public void HubActionModuleUpdateParses()
        {
            using var doc = System.Text.Json.JsonDocument
                .Parse("{\"hub_actions\":[{\"id\":\"x1\"," +
                    "\"action\":\"module-update\"," +
                    "\"reason\":\"pet fix\"}]}");
            var errors = new List<string>();
            var actions = HubAction.Parse(doc.RootElement,
                errors);
            Assert.Single(actions);
            Assert.True(actions[0].IsModuleUpdate);
            Assert.Empty(actions[0].Modules);
            Assert.Empty(errors);
        }
    }
}
