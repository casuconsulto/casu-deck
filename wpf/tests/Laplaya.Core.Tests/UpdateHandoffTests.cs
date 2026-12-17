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
