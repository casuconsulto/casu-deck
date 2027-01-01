using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using CasuDeck.LaScreenshots;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // screenshot indexer domain (oz dec 16 2026, box
    // contract; moved with the domain from
    // Laplaya.Core.Tests at core-extraction step 8):
    // config defaults/overrides, denylist,
    // debounce stability, dedupe, queue transitions/
    // resume/park+retry, mirror search, backfill plan,
    // contract wire parse.
    [Collection("declared-commands")]
    public sealed class ScreenshotTests
    {
        private static ScreenshotConfig Cfg(string ini,
            Func<string, string?>? env = null) =>
            ScreenshotConfigResolver.Resolve(
                IniDocument.Parse(ini)
                    .SectionValues("screenshots"),
                env ?? (_ => null));

        private static ScreenshotRecord Rec(string hash,
            string path = "C:/shots/a.png",
            DateTimeOffset? at = null) =>
            new ScreenshotRecord
            {
                Sha256 = hash,
                Path = path,
                FileName = "a.png",
                CapturedAt = at ?? DateTimeOffset.UnixEpoch,
                DetectedAt = at ?? DateTimeOffset.UnixEpoch,
            };

        private static ScreenshotWire.UploadResult
            Uploaded(string id = "abc123") =>
            new ScreenshotWire.UploadResult
            {
                Ok = true,
                Id = id,
                Url = "https://up.example/img/" + id +
                    "/2026-12-16-code.webp",
                Status = "uploaded",
            };

        [Fact]
        public void ConfigDefaultsAreOzRulings()
        {
            var cfg = Cfg("");
            Assert.True(cfg.Enabled);          // auto all
            Assert.Equal(
                "https://up.casuconsulto.click",
                cfg.BaseUrl);
            Assert.Equal("url", cfg.Privacy);
            Assert.True(cfg.WatchCaptures);
            Assert.False(cfg.Clipboard);       // later, off
            Assert.False(cfg.Paused);
            Assert.Equal(0, cfg.BackfillRecentDays);
            Assert.True(cfg.CopyUrl);
            Assert.Contains("1Password*",
                cfg.DenylistProcesses);
            Assert.Empty(cfg.Warnings);
            var dirs = cfg.ResolveWatchDirs(
                "/home/oz/Pictures", "/home/oz/Videos");
            Assert.Equal(2, dirs.Count);
            Assert.EndsWith("Screenshots", dirs[0]);
            Assert.EndsWith("Captures", dirs[1]);
        }

        [Fact]
        public void ConfigOverridesAndClears()
        {
            var cfg = Cfg(
                "[screenshots]\n" +
                "enabled=false\nclipboard=true\n" +
                "watch_captures=false\n" +
                "denylist_processes=\n" +
                "denylist_titles=*bank*;secret chat\n" +
                "base_url=https://up.example.com/\n" +
                "backfill_recent_days=7\n" +
                "paused=true\n");
            Assert.False(cfg.Enabled);
            Assert.True(cfg.Clipboard);
            Assert.False(cfg.WatchCaptures);
            Assert.Empty(cfg.DenylistProcesses);
            Assert.Equal(2, cfg.DenylistTitles.Count);
            Assert.Equal("https://up.example.com",
                cfg.BaseUrl);
            Assert.Equal(7, cfg.BackfillRecentDays);
            Assert.True(cfg.Paused);
            Assert.Single(cfg.ResolveWatchDirs("/p", "/v"));
        }

        [Fact]
        public void ConfigExplicitWatchDirsReplaceDefaults()
        {
            var cfg = Cfg("[screenshots]\n" +
                "watch_dirs=D:\\shots; E:\\caps\n");
            Assert.Equal(new[] { "D:\\shots", "E:\\caps" },
                cfg.ResolveWatchDirs("/p", "/v"));
        }

        [Fact]
        public void ConfigInvalidWarnsAndDefaults()
        {
            var cfg = Cfg("[screenshots]\n" +
                "base_url=notaurl\nenabled=maybe\n" +
                "search_limit=99999\n");
            Assert.Equal(
                ScreenshotConfig.DefaultBaseUrl,
                cfg.BaseUrl);
            Assert.True(cfg.Enabled);
            Assert.Equal(50, cfg.SearchLimit);
            Assert.Equal(3, cfg.Warnings.Count);
            // token never rides a warning
            var cfg2 = Cfg("[screenshots]\n" +
                "token=sekrit-value\nenabled=maybe\n");
            Assert.DoesNotContain(cfg2.Warnings,
                w => w.Contains("sekrit"));
        }

        [Fact]
        public void StateDirResolvesSharedBySeamAndModule()
        {
            // module half of the state-dir rule;
            // the shell token seam mirrors it
            // shell-side (step 8)
            var cfg = Cfg("");
            Assert.EndsWith("casu-deck-screenshots",
                cfg.ResolveStateDir("/cache"));
            var rel = Cfg("[screenshots]\n" +
                "state_dir=shots-state\n");
            Assert.Equal(
                System.IO.Path.Combine("/cache",
                    "shots-state"),
                rel.ResolveStateDir("/cache"));
            var abs = Cfg("[screenshots]\n" +
                "state_dir=/elsewhere/shots\n");
            Assert.Equal("/elsewhere/shots",
                abs.ResolveStateDir("/cache"));
        }

        [Fact]
        public void DeclaredCommandsKeepHubIds()
        {
            // la.screenshots extraction: ids/actions
            // preserved (bar-button ini points at
            // hub.screenshots), owner screenshots,
            // declared so dispatch names the dead
            // module when the generation is down.
            // synthetic set stands in for the module
            // (step 3; real descriptors pinned in
            // Laplaya.Wpf.Tests)
            var declared = new[]
            {
                "hub.screenshots",
                "hub.screenshots-pause",
                "hub.screenshots-status",
                "hub.screenshots-retry",
            }.Select(id => new CommandDef
            {
                Id = id,
                Module = "screenshots",
                Title = id,
                Action = id.Substring(4),
            }).ToList();
            DeclaredCommands.Register(
                "la.screenshots", declared);
            try
            {
                Assert.All(declared, c =>
                    Assert.Contains(c,
                        CommandRegistry
                            .DeclaredModuleCommands));
                Assert.DoesNotContain(
                    CommandRegistry.CodeCommands,
                    c => c.Module == "screenshots");
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void DenylistWildcardAndSubstring()
        {
            var cfg = Cfg("");
            Assert.NotEqual("", ScreenshotDenylist
                .DenyReason(cfg, "1Password", "vault"));
            Assert.Equal("", ScreenshotDenylist
                .DenyReason(cfg, "Code", "main.cs"));
            var cfg2 = Cfg("[screenshots]\n" +
                "denylist_processes=\n" +
                "denylist_titles=bank;*private*\n");
            Assert.NotEqual("", ScreenshotDenylist
                .DenyReason(cfg2, "chrome",
                    "My Bank - login"));
            Assert.NotEqual("", ScreenshotDenylist
                .DenyReason(cfg2, "chrome",
                    "a private thing"));
            Assert.Equal("", ScreenshotDenylist
                .DenyReason(cfg2, "chrome", "news"));
            Assert.True(ScreenshotDenylist.Matches(
                new[] { "keep?ss" }, "KeePass"));
            Assert.False(ScreenshotDenylist.Matches(
                new[] { "keep?ss" }, "keepassx"));
        }

        [Fact]
        public void StabilityNeedsTwoPollsAcrossDebounce()
        {
            var t = new FileStabilityTracker(800);
            var t0 = DateTimeOffset.UnixEpoch;
            Assert.False(t.Observe("a.png", 100, 1, t0));
            Assert.False(t.Observe("a.png", 100, 1,
                t0.AddMilliseconds(400)));
            Assert.True(t.Observe("a.png", 100, 1,
                t0.AddMilliseconds(900)));
            Assert.Equal(0, t.Pending);
        }

        [Fact]
        public void StabilityResetsWhenFileGrows()
        {
            var t = new FileStabilityTracker(800);
            var t0 = DateTimeOffset.UnixEpoch;
            Assert.False(t.Observe("a.png", 100, 1, t0));
            Assert.False(t.Observe("a.png", 200, 2,
                t0.AddMilliseconds(900)));
            Assert.False(t.Observe("a.png", 200, 2,
                t0.AddMilliseconds(1200)));
            Assert.True(t.Observe("a.png", 200, 2,
                t0.AddMilliseconds(1800)));
            Assert.False(t.Observe("b.png", 0, 1, t0));
            Assert.False(t.Observe("b.png", 0, 1,
                t0.AddSeconds(5)));
        }

        [Fact]
        public void DedupeByHashBumpsLastSeen()
        {
            var q = new ScreenshotQueue();
            var now = DateTimeOffset.UnixEpoch;
            var (r1, isNew1) = q.AddOrDedupe(
                Rec("abc"), now);
            var (r2, isNew2) = q.AddOrDedupe(
                Rec("abc", "C:/shots/copy.png"),
                now.AddMinutes(1));
            Assert.True(isNew1);
            Assert.False(isNew2);
            Assert.Same(r1, r2);
            Assert.Equal(1, q.Count);
            Assert.Equal(2, r1.SeenCount);
        }

        [Fact]
        public void QueueUploadCompletesToDone()
        {
            var q = new ScreenshotQueue();
            var now = DateTimeOffset.UnixEpoch;
            var (r, _) = q.AddOrDedupe(Rec("h1"), now);
            Assert.Same(r, q.NextDue(now));
            q.MarkUploaded(r, Uploaded(), now);
            Assert.Equal(ScreenshotRecord.Done, r.State);
            Assert.Equal("abc123", r.ServerId);
            Assert.Equal("uploaded", r.ServerStatus);
            Assert.True(r.IsTerminal);
            Assert.Null(q.NextDue(now));
            Assert.Equal(1,
                q.CountsByState()[ScreenshotRecord.Done]);
        }

        [Fact]
        public void UploadFailureBacksOffThenParks()
        {
            var cfg = Cfg("[screenshots]\n" +
                "max_attempts=3\nretry_base_secs=30\n");
            var q = new ScreenshotQueue();
            var now = DateTimeOffset.UnixEpoch;
            var (r, _) = q.AddOrDedupe(Rec("h1"), now);
            Assert.False(q.MarkUploadFailed(r, "boom",
                cfg, now));
            Assert.Null(q.NextDue(now));
            Assert.Same(r, q.NextDue(now.AddSeconds(31)));
            Assert.False(q.MarkUploadFailed(r, "boom",
                cfg, now.AddSeconds(31)));
            Assert.Equal(now.AddSeconds(31 + 60),
                r.NextRetryAt);
            Assert.True(q.MarkUploadFailed(r, "boom",
                cfg, now.AddSeconds(200)));
            Assert.Equal(ScreenshotRecord.Failed,
                r.State);
            Assert.Null(q.NextDue(now.AddDays(1)));
            Assert.Equal(1, q.RetryFailed(now));
            Assert.Equal(ScreenshotRecord.Captured,
                r.State);
            Assert.Equal(0, r.UploadAttempts);
            Assert.Same(r, q.NextDue(now));
        }

        [Fact]
        public void StoreRoundTripsAndResumes()
        {
            var q = new ScreenshotQueue();
            var now = DateTimeOffset.UnixEpoch;
            var (a, _) = q.AddOrDedupe(Rec("ha"), now);
            var (b, _) = q.AddOrDedupe(
                Rec("hb", "C:/shots/b.png"), now);
            q.MarkUploaded(b, Uploaded("srvb"), now);
            b.Description = "a dialog";
            b.Tags = new List<string> { "x", "y" };

            var loaded = ScreenshotQueue.ParseStoreJson(
                q.ToStoreJson(), out var dropped,
                out var error);
            Assert.Equal(0, dropped);
            Assert.Equal("", error);
            Assert.Equal(2, loaded.Count);
            // resume: a still due, b terminal
            Assert.Equal("ha",
                loaded.NextDue(now)!.Sha256);
            var lb = loaded.ByHash("hb")!;
            Assert.Equal("srvb", lb.ServerId);
            Assert.Equal("a dialog", lb.Description);
            Assert.Equal(new[] { "x", "y" }, lb.Tags);
            Assert.Same(lb, loaded.ByServerId("srvb"));
            _ = a;
        }

        [Fact]
        public void StoreDropsCorruptRowsHonestly()
        {
            var json = "{\"version\":1,\"records\":[" +
                "{\"sha256\":\"ok\",\"state\":\"done\"}," +
                "{\"sha256\":\"\",\"state\":\"done\"}," +
                "{\"sha256\":\"bad\",\"state\":\"weird\"}," +
                "{\"sha256\":\"ok\",\"state\":\"done\"}]}";
            var q = ScreenshotQueue.ParseStoreJson(json,
                out var dropped, out var error);
            Assert.Equal("", error);
            Assert.Equal(1, q.Count);
            Assert.Equal(3, dropped);
            var q2 = ScreenshotQueue.ParseStoreJson(
                "not json", out _, out var error2);
            Assert.Equal(0, q2.Count);
            Assert.NotEqual("", error2);
        }

        [Fact]
        public void MergeServerRowRefreshesMirror()
        {
            var q = new ScreenshotQueue();
            var now = DateTimeOffset.UnixEpoch;
            var (r, _) = q.AddOrDedupe(Rec("h1"), now);
            q.MarkUploaded(r, Uploaded("srv1"), now);
            var row = new ScreenshotWire.ServerRow
            {
                Id = "srv1",
                Url = "https://up.example/img/srv1/" +
                    "deck-error.webp",
                Status = "described",
                Description = "deck error dialog",
                Ocr = "null reference",
                Tags = new List<string> { "error" },
            };
            Assert.True(q.MergeServerRow(row, now));
            Assert.Equal("described", r.ServerStatus);
            Assert.Equal("deck error dialog",
                r.Description);
            Assert.Equal("null reference", r.OcrText);
            Assert.EndsWith("deck-error.webp", r.Url);
            Assert.False(q.MergeServerRow(
                new ScreenshotWire.ServerRow
                    { Id = "nope" }, now));
        }

        [Fact]
        public void MirrorSearchRanksAndRequiresAllTokens()
        {
            var q = new ScreenshotQueue();
            var t0 = DateTimeOffset.UnixEpoch;
            var (a, _) = q.AddOrDedupe(Rec("ha",
                at: t0.AddDays(1)), t0);
            a.Title = "deck crash dialog";
            a.Description = "an error dialog";
            a.OcrText = "null reference";
            var (b, _) = q.AddOrDedupe(Rec("hb",
                at: t0.AddDays(2)), t0);
            b.Title = "browser";
            b.OcrText = "crash course in cooking";
            var (c, _) = q.AddOrDedupe(Rec("hc",
                at: t0.AddDays(3)), t0);
            c.Description = "a cat";

            var hits = q.Search("crash");
            Assert.Equal(new[] { "ha", "hb" },
                hits.Select(r => r.Sha256).ToArray());
            Assert.Single(q.Search("crash dialog"));
            Assert.Empty(q.Search("crash cat"));
            Assert.Equal("hc", q.Search("")[0].Sha256);
            a.Tags.Add("stacktrace");
            Assert.Single(q.Search("stacktrace"));
        }

        [Fact]
        public void BackfillPlanReportsAndPicksRecent()
        {
            var now = DateTimeOffset.UnixEpoch
                .AddDays(100);
            var files = new[]
            {
                ("C:/s/old.png", 1000L, now.AddDays(-90)),
                ("C:/s/new.png", 2000L, now.AddDays(-2)),
                ("C:/s/known.png", 4000L, now.AddDays(-1)),
            };
            var off = ScreenshotBackfill.Make(files,
                p => p.Contains("known"), 0, now);
            Assert.Equal(2, off.UnindexedCount);
            Assert.Equal(3000, off.UnindexedBytes);
            Assert.Empty(off.RecentPaths);
            var on = ScreenshotBackfill.Make(files,
                p => p.Contains("known"), 7, now);
            Assert.Equal(new[] { "C:/s/new.png" },
                on.RecentPaths);
            Assert.Equal(2000, on.RecentBytes);
        }

        [Fact]
        public void UploadResultParse()
        {
            var ok = ScreenshotWire.ParseUploadResult(
                "{\"ok\":true,\"deduped\":true," +
                "\"id\":\"0123456789abcdef01234567\"," +
                "\"url\":\"https://up.casuconsulto.click" +
                "/img/0123456789abcdef01234567/" +
                "2026-12-16-code.webp\"," +
                "\"status\":\"uploaded\"}");
            Assert.NotNull(ok);
            Assert.True(ok!.Deduped);
            Assert.Equal("uploaded", ok.Status);
            Assert.Null(ScreenshotWire.ParseUploadResult(
                "{\"ok\":false,\"error\":\"nope\"}"));
            Assert.Null(ScreenshotWire.ParseUploadResult(
                "junk"));
            Assert.Equal("bad credential",
                ScreenshotWire.ErrorOf(
                    "{\"error\":\"bad credential\"}",
                    "fallback"));
            Assert.Equal("fallback",
                ScreenshotWire.ErrorOf("junk",
                    "fallback"));
        }

        [Fact]
        public void SearchResultsParse()
        {
            var rows = ScreenshotWire.ParseSearchResults(
                "{\"ok\":true,\"query\":\"deck error\"," +
                "\"results\":[{\"id\":\"srv1\"," +
                "\"url\":\"https://up.example/img/srv1" +
                "/deck-error.webp\",\"slug\":\"deck-" +
                "error\",\"captured_at\":\"2026-12-16T" +
                "21:42:00-06:00\",\"app\":\"Code\"," +
                "\"title\":\"main.cs\",\"description\":" +
                "\"deck error dialog\",\"tags\":[" +
                "\"error\",\"dialog\"],\"ocr\":\"null " +
                "reference\",\"privacy\":\"url\"," +
                "\"status\":\"described\",\"score\":1.5}" +
                "]}");
            Assert.NotNull(rows);
            var row = Assert.Single(rows!);
            Assert.Equal("srv1", row.Id);
            Assert.Equal("Code", row.App);
            Assert.Equal(new[] { "error", "dialog" },
                row.Tags);
            Assert.Equal(1.5, row.Score);
            Assert.NotNull(row.CapturedAt);
            Assert.Null(ScreenshotWire
                .ParseSearchResults("{\"ok\":false}"));
        }

        [Fact]
        public void IngestBodyShape()
        {
            var body = JsonNode.Parse(
                ScreenshotWire.BuildIngestBody(
                    "deadbeef", "ocr words", null, "Code",
                    null)) as JsonObject;
            Assert.NotNull(body);
            Assert.Equal("deadbeef",
                body!["sha256"]!.GetValue<string>());
            Assert.Equal("ocr words",
                body["ocr"]!.GetValue<string>());
            Assert.Null(body["title"]);
            Assert.Null(body["privacy"]);
        }

        [Fact]
        public void Sha256HexKnownVector()
        {
            Assert.Equal(
                "e3b0c44298fc1c149afbf4c8996fb924" +
                "27ae41e4649b934ca495991b7852b855",
                ScreenshotWire.Sha256Hex(
                    Array.Empty<byte>()));
        }
    }
}
