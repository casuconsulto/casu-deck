using System;
using System.Collections.Generic;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.logia four-way kill test, native-crash
    // leg, ci half: the entry the crash hook
    // appends to the spool parses as a fatal
    // shell.native-crash entry and the crash
    // banner surfaces it with the dump name. the
    // fault itself (filter + minidump on the
    // lenovo) is the device leg.
    public sealed class LogiaKillTestTests
    {
        [Fact]
        public void NativeCrashEntryBannersWithDump()
        {
            var json = LogiaCrashEntry.EntryJson(
                0xC0000005, 0x1234,
                "casu-deck-crash-4242-20261226-070000.dmp",
                pid: 4242,
                utcNow: new DateTime(2026, 12, 26, 7, 0,
                    0, DateTimeKind.Utc),
                hash: "killtestnativecrash1");
            var entry = LogiaEntry.Parse(json);
            Assert.NotNull(entry);
            Assert.Equal("fatal", entry!.Level);
            Assert.Equal("shell.native-crash",
                entry.Kind);
            Assert.Equal("shell", entry.Component);
            Assert.Contains("native crash",
                entry.Message);
            Assert.Contains("0xC0000005",
                entry.Message);
            // sink assigns seq on ingest; banner
            // membership + dump name are what the
            // viewer renders next boot
            entry.Seq = 99;
            var banner = LogiaViewer.CrashBanner(
                new List<LogiaEntry> { entry },
                new HashSet<long>());
            var item = Assert.Single(banner);
            Assert.Equal(
                "casu-deck-crash-4242-20261226-070000.dmp",
                item.DumpName);
            Assert.Contains("[fatal]", item.Label);
            // dismissed per-entry, persisted by seq
            Assert.Empty(LogiaViewer.CrashBanner(
                new List<LogiaEntry> { entry },
                new HashSet<long> { 99 }));
        }

        [Fact]
        public void NativeCrashEntryWithoutDumpStillFatal()
        {
            var json = LogiaCrashEntry.EntryJson(
                0xC00000FD, 0x99, null, pid: 7,
                utcNow: DateTime.UtcNow, hash: "h2");
            var entry = LogiaEntry.Parse(json);
            Assert.NotNull(entry);
            Assert.Equal("fatal", entry!.Level);
            Assert.Contains("minidump failed",
                entry.Message);
            entry.Seq = 5;
            Assert.Single(LogiaViewer.CrashBanner(
                new List<LogiaEntry> { entry },
                new HashSet<long>()));
        }
    }
}
