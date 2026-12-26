using System.Collections.Generic;
using Laplaya.Core.Hub;
using Xunit;
namespace Laplaya.Core.Tests
{
    public class LogiaViewerTests
    {
        private static LogiaEntry E(long seq, string level,
            string kind, string component, string module,
            string message) => LogiaEntry.Parse(
            "{\"seq\":" + seq +
            ",\"ts\":\"2026-12-26T07:00:00Z\",\"level\":\"" +
            level + "\",\"kind\":\"" + kind +
            "\",\"message\":\"" + message +
            "\",\"source\":{\"component\":\"" + component +
            "\",\"module\":\"" + module +
            "\",\"boot_id\":\"b1\"}," +
            "\"fields\":{\"take_id\":\"t-1\"}," +
            "\"correlation_id\":\"act-1\"}")!;

        [Fact]
        public void ParseRowDetailAndShapes()
        {
            var e = E(7, "error", "toast", "shell",
                "la.logos", "transcription failed");
            Assert.Equal(7, e.Seq);
            Assert.Contains("■ [error] la.logos toast",
                e.RowText());
            Assert.Contains("take_id", e.DetailText());
            Assert.Contains("act-1", e.DetailText());
            Assert.Null(LogiaEntry.Parse("not json"));
            Assert.Null(LogiaEntry.Parse(""));
        }

        [Fact]
        public void FilterPanesFloorKindRegexErrorsOnly()
        {
            var err = E(1, "error", "toast", "shell",
                "la.logos", "boom 42");
            var info = E(2, "info", "legacy", "daemon",
                "", "heartbeat");
            var wpf = E(3, "warn", "legacy", "wpf",
                "", "slow");
            Assert.True(new LogiaFilter { Pane = "shell" }
                .Matches(wpf));
            Assert.True(new LogiaFilter
                { Pane = "module:la.logos" }.Matches(err));
            Assert.False(new LogiaFilter
                { Pane = "module:la.logos" }.Matches(info));
            Assert.False(new LogiaFilter
                { LevelFloor = "warn" }.Matches(info));
            Assert.True(new LogiaFilter { ErrorsOnly = true }
                .Matches(err));
            Assert.False(new LogiaFilter
                { ErrorsOnly = true }.Matches(wpf));
            Assert.True(new LogiaFilter { Kind = "toa" }
                .Matches(err));
            Assert.True(new LogiaFilter
                { Text = "boom \\d+", Regex = true }
                .Matches(err));
            Assert.False(new LogiaFilter
                { Text = "[bad", Regex = true }
                .Matches(err));
            var panes = LogiaViewer.Panes(
                new[] { err, info });
            Assert.Equal("all", panes[0]);
            Assert.Contains("module:la.logos", panes);
        }

        [Fact]
        public void CrashBannerDumpRelaunchDismissed()
        {
            var entries = new[]
            {
                E(1, "info", "legacy", "daemon", "",
                    "shell watchdog: relaunched shell " +
                    "(snapshot 469 heartbeat stale, " +
                    "relaunch 2/3 in 10m)"),
                E(2, "fatal", "crash", "shell", "",
                    "native crash casu-deck.exe.41644.dmp"),
                E(3, "error", "toast", "shell",
                    "la.logos", "ordinary error"),
                E(4, "warn", "legacy", "daemon", "",
                    "previous-unclean boot"),
            };
            var banner = LogiaViewer.CrashBanner(entries,
                new HashSet<long> { 4 });
            Assert.Equal(2, banner.Count);
            Assert.Equal(2, banner[0].Entry.Seq);
            Assert.Equal("casu-deck.exe.41644.dmp",
                banner[0].DumpName);
            Assert.Equal(2, banner[1].RelaunchCount);
            var round = LogiaViewer.DismissedFromJson(
                LogiaViewer.DismissedToJson(
                    new long[] { 4, 9 }));
            Assert.Contains(4L, round);
            Assert.Contains(9L, round);
        }

        [Fact]
        public void ExportAndFollowTailBadge()
        {
            var err = E(1, "error", "toast", "shell",
                "la.logos", "boom");
            Assert.Contains("\"seq\":1",
                LogiaViewer.ExportJsonl(new[] { err }));
            Assert.Contains("[error]",
                LogiaViewer.ExportText(new[] { err }));
            var tail = new LogiaFollowTail();
            tail.OnScroll(atBottom: false);
            tail.OnNewEntries(new[] { err });
            Assert.Equal(1, tail.PausedNewErrors);
            Assert.Contains("1 new errors",
                tail.BadgeText());
            tail.OnScroll(atBottom: true);
            Assert.Equal(0, tail.PausedNewErrors);
            Assert.True(tail.Following);
        }
        [Fact]
        public void ParseQueryResponseEntriesAndOldDaemon()
        {
            var raw = "{\"ok\":true,\"entries\":[" +
                "{\"seq\":1,\"ts\":\"2026-12-26T07:00:00Z\"," +
                "\"level\":\"error\",\"kind\":\"toast\"," +
                "\"message\":\"boom\",\"source\":" +
                "{\"component\":\"shell\"," +
                "\"module\":\"la.logos\"}}]," +
                "\"next_cursor\":{\"boot_id\":\"b1\"," +
                "\"seq\":1},\"resync\":false," +
                "\"truncated\":false}";
            var entries =
                LogiaViewer.ParseQueryResponse(raw);
            Assert.NotNull(entries);
            Assert.Single(entries!);
            Assert.Equal("la.logos", entries![0].Module);
            // older daemon: unknown verb, plain ok
            Assert.Null(LogiaViewer.ParseQueryResponse(
                "{\"ok\":true}"));
            Assert.Null(
                LogiaViewer.ParseQueryResponse(""));
            Assert.Null(LogiaViewer.ParseQueryResponse(
                "not json"));
            var empty = LogiaViewer.ParseQueryResponse(
                "{\"ok\":true,\"entries\":[]}");
            Assert.NotNull(empty);
            Assert.Empty(empty!);
        }

    }
}
