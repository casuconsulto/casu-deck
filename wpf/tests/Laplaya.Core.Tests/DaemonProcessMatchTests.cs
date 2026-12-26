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
