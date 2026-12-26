using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // update in place via holder handoff (oz dec 17 2026
    // 15:42 cst): decision, rename-aside, shell handoff
    // args, holder status parse.
    public class UpdateHandoffTests
    {
        [Fact]
        public void InPlaceOnlyWhenSplitBrainLive()
        {
            Assert.True(UpdateHandoff.Decide(
                true, true, "brain").InPlace);
            Assert.False(UpdateHandoff.Decide(
                false, true, "brain").InPlace);
            Assert.False(UpdateHandoff.Decide(
                true, false, "brain").InPlace);
            Assert.False(UpdateHandoff.Decide(
                true, true, "both").InPlace);
            Assert.False(UpdateHandoff.Decide(
                true, true, "").InPlace);
        }

        [Fact]
        public void ComponentApplyShellOnlyNeedsNoSplit()
        {
            // shell-only: eligible with no holder split
            // and update_in_place off; never whole-zip
            // (that path stops the daemon)
            var shellOnly = UpdateHandoff
                .DecideComponentApply(
                    needsBrainReload: false,
                    needsShellHandoff: true,
                    configEnabled: false,
                    holderProcessSplit: false,
                    holderRole: "");
            Assert.True(shellOnly.Eligible);
            Assert.Contains("daemon untouched",
                shellOnly.Reason);
            // daemon change still gated on the split
            Assert.False(UpdateHandoff
                .DecideComponentApply(true, true,
                    true, false, "brain").Eligible);
            Assert.True(UpdateHandoff
                .DecideComponentApply(true, true,
                    true, true, "brain").Eligible);
            // module-only always eligible
            Assert.True(UpdateHandoff
                .DecideComponentApply(false, false,
                    false, false, "").Eligible);
        }

        [Fact]
        public void RenameAsideRoundTrip()
        {
            var name = UpdateHandoff.RenameAsideName(
                "casu-deck.exe", 189);
            Assert.Equal("casu-deck.exe.old-189", name);
            Assert.True(UpdateHandoff.IsRenameAside(name));
            Assert.True(UpdateHandoff.IsRenameAside(
                "laplaya.exe.old-7"));
            Assert.False(UpdateHandoff.IsRenameAside(
                "casu-deck.exe"));
            Assert.False(UpdateHandoff.IsRenameAside(
                "casu-deck.exe.old-"));
            Assert.False(UpdateHandoff.IsRenameAside(
                "casu-deck.exe.old-189.bak"));
            Assert.False(UpdateHandoff.IsRenameAside(null));
        }

        [Fact]
        public void ShellHandoffArgsParse()
        {
            Assert.Equal(4242,
                UpdateHandoff.ParseShellHandoffPid(
                    new[] { "--shell-handoff", "4242" }));
            Assert.Equal(-1,
                UpdateHandoff.ParseShellHandoffPid(
                    new[] { "--show" }));
            Assert.Equal(-1,
                UpdateHandoff.ParseShellHandoffPid(
                    new[] { "--shell-handoff", "nope" }));
            Assert.Equal("--shell-handoff 4242",
                UpdateHandoff.ShellHandoffArgs(4242));
        }

        [Fact]
        public void OverlapHandoffArgsAndVerdict()
        {
            var args = UpdateHandoff.ShellHandoffArgs(
                4242, "C:\\Temp\\ready.flag");
            Assert.Equal(
                "--shell-handoff 4242 " +
                "--shell-handoff-ready " +
                "\"C:\\Temp\\ready.flag\"", args);
            var split = new[]
            {
                "--shell-handoff", "4242",
                "--shell-handoff-ready",
                "C:\\Temp\\ready.flag",
            };
            Assert.Equal(4242,
                UpdateHandoff.ParseShellHandoffPid(split));
            Assert.Equal("C:\\Temp\\ready.flag",
                UpdateHandoff.ParseShellHandoffReady(split));
            Assert.Equal("",
                UpdateHandoff.ParseShellHandoffReady(
                    new[] { "--shell-handoff", "4242" }));
            // ready wins even past timeout; exit beats
            // waiting; timeout quits anyway
            Assert.Equal("ready",
                UpdateHandoff.OverlapVerdict(
                    true, false, 99999, 45000));
            Assert.Equal("exited",
                UpdateHandoff.OverlapVerdict(
                    false, true, 100, 45000));
            Assert.Equal("timeout",
                UpdateHandoff.OverlapVerdict(
                    false, false, 45000, 45000));
            Assert.Equal("waiting",
                UpdateHandoff.OverlapVerdict(
                    false, false, 100, 45000));
        }

        [Fact]
        public void GenerationParseNeverInvented()
        {
            Assert.Equal(3, UpdateHandoff.ParseGeneration(
                "{\"ok\":true,\"generation\":3}"));
            Assert.Equal(-1, UpdateHandoff.ParseGeneration(
                "{\"ok\":false}"));
            Assert.Equal(-1,
                UpdateHandoff.ParseGeneration("garbage"));
            Assert.Equal(-1,
                UpdateHandoff.ParseGeneration(null));
        }

        [Fact]
        public void RestartAfterPidParses()
        {
            Assert.Equal(4242,
                UpdateHandoff.ParseRestartAfterPid(
                    new[] { "--restart-after",
                        "4242" }));
            Assert.Equal(-1,
                UpdateHandoff.ParseRestartAfterPid(
                    new[] { "--restart-after" }));
            Assert.Equal(-1,
                UpdateHandoff.ParseRestartAfterPid(
                    new[] { "--show" }));
        }

        [Fact]
        public void StatusParsesHolderBlock()
        {
            var s = StatusSnapshot.Parse(
                "{\"ok\":true,\"daemon\":true,\"holder\":{" +
                "\"enabled\":true,\"role\":\"brain\"," +
                "\"generation\":4,\"process_split\":true}}");
            Assert.NotNull(s);
            Assert.True(s!.HolderProcessSplit);
            Assert.Equal("brain", s.HolderRole);
            Assert.Equal(4, s.HolderGeneration);

            var old = StatusSnapshot.Parse(
                "{\"ok\":true,\"daemon\":true}");
            Assert.NotNull(old);
            Assert.False(old!.HolderProcessSplit);
            Assert.Equal("", old.HolderRole);
        }
    }
}
