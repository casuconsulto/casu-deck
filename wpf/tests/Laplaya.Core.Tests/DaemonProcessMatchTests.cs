using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // daemon stop/kill escalation (oz dec 26 2026): the
    // holder runs from laplaya.exe.old-<build> after an
    // in-place update swap, so exact-path matching found
    // nothing to kill and stop falsely succeeded on a
    // wedged probe.
    public class DaemonProcessMatchTests
    {
        private const string Daemon =
            @"C:\Users\oz\AppData\Local\Programs\laplaya\laplaya.exe";

        [Fact]
        public void ExactDaemonExeMatches()
        {
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon, Daemon));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon.ToUpperInvariant(), Daemon));
        }

        [Fact]
        public void RenameAsideHolderMatches()
        {
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon + ".old-470", Daemon));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon + ".bak", Daemon));
        }

        [Fact]
        public void OtherProcessesDoNotMatch()
        {
            // shell beside the daemon, incl. its rename-aside
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"C:\Users\oz\AppData\Local\Programs\laplaya\casu-deck.exe",
                Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"C:\Users\oz\AppData\Local\Programs\laplaya\casu-deck.exe.old-470",
                Daemon));
            // same name, different install
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"D:\other\laplaya.exe", Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"D:\other\laplaya.exe.old-470", Daemon));
            // lookalikes
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                Daemon + ".old-abc", Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                Daemon + ".old-", Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                Daemon + "2", Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                null, Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                Daemon, ""));
        }

        // daemon exe rename (oz dec 26 2026): laplaya.exe ->
        // casu-daemon.exe. whichever name the shell resolves,
        // a holder serving from the other name (or its
        // rename-aside) in the same directory is the daemon.
        [Fact]
        public void RenameEraNamesMatchEachOther()
        {
            const string dir =
                @"C:\Users\oz\AppData\Local\Programs\laplaya\";
            var renamed = dir + "casu-daemon.exe";
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                renamed, Daemon));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon, renamed));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                Daemon + ".old-493", renamed));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                renamed + ".old-494", Daemon));
            Assert.True(DaemonProcessMatch.IsDaemonExePath(
                renamed + ".bak", Daemon));
            // same names, different install: still no
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"D:\other\casu-daemon.exe", Daemon));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                @"D:\other\laplaya.exe.old-493", renamed));
            // shell exe is never the daemon, either era
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                dir + "casu-deck-shell.exe", renamed));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                dir + "casu-deck-shell.exe.old-494", renamed));
        }

        [Fact]
        public void UiExeIsNeverTheDaemon()
        {
            var ui = @"C:\Users\oz\AppData\Local\Programs\laplaya\casu-deck.exe";
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                ui, ui));
            Assert.False(DaemonProcessMatch.IsDaemonExePath(
                ui + ".old-470", ui));
        }
    }
}
