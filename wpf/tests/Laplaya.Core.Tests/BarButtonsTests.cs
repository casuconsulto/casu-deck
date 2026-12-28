using System;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // customizable bar buttons (oz dec 16 22:53 cst)
    [Collection("declared-commands")]
    public class BarButtonsTests
    {
        private static AppConfig Resolve(string ini,
            Func<string, string?>? env = null) =>
            ConfigResolver.Resolve(IniDocument.Parse(ini),
                "/base", env ?? (_ => null));

        [Fact]
        public void DefaultsIncludeApprovalsAlways()
        {
            var cfg = Resolve("");
            Assert.Equal(BarButtons.Defaults, cfg.BarButtonIds);
            Assert.Contains("hub.approvals", cfg.BarButtonIds);
            // la.cast discoverable by default (oz dec 18)
            Assert.Contains("cast.open", cfg.BarButtonIds);
        }

        [Fact]
        public void CsvOrderPreservedDedupedUnknownWarned()
        {
            // module ids known via declared table
            // (step 3; synthetic sets stand in for
            // la.irc/la.approvals, persisted on a
            // real install)
            DeclaredCommands.Register("la.irc",
                new[]
                {
                    new CommandDef { Id = "hub.irc",
                        Module = "irc", Title = "irc",
                        Action = "irc",
                        LegacyId = true },
                });
            DeclaredCommands.Register("la.approvals",
                new[]
                {
                    new CommandDef
                    {
                        Id = "hub.approvals",
                        Module = "approvals",
                        Title = "approvals queue",
                        Action = "approvals",
                        LegacyId = true,
                    },
                });
            try
            {
            var cfg = Resolve(
                "[bar]\nbuttons=hub.irc, hub.approvals," +
                "hub.irc,nope.bogus,player.eq\n");
            Assert.Equal(
                new[] { "hub.irc", "hub.approvals", "player.eq" },
                cfg.BarButtonIds);
            Assert.Contains(cfg.Warnings,
                w => w.Contains("nope.bogus"));
            }
            finally
            {
                DeclaredCommands.Clear();
            }
        }

        [Fact]
        public void ExplicitNoneMeansNoButtons()
        {
            Assert.Empty(Resolve("[bar]\nbuttons=none\n")
                .BarButtonIds);
            Assert.Empty(Resolve("[bar]\nbuttons=\n")
                .BarButtonIds);
        }

        [Fact]
        public void EnvWinsOverIni()
        {
            var cfg = Resolve("[bar]\nbuttons=hub.irc\n",
                name => name == "LAPLAYA_BAR_BUTTONS"
                    ? "hub.logs" : null);
            Assert.Equal(new[] { "hub.logs" }, cfg.BarButtonIds);
        }

        [Fact]
        public void LabelsShortForDefaultsDerivedOtherwise()
        {
            Assert.Equal("approvals", BarButtons.Label(
                new CommandDef { Id = "hub.approvals" }));
            Assert.Equal("find", BarButtons.Label(
                new CommandDef { Id = "player.search" }));
            Assert.Equal("tv", BarButtons.Label(
                new CommandDef { Id = "cast.open" }));
            Assert.Equal("spectrum", BarButtons.Label(
                new CommandDef { Id = "player.viz-spectrum" }));
        }
        [Fact]
        public void MoveReordersAndClamps()
        {
            var ids = new[] { "a", "b", "c", "d" };
            Assert.Equal(new[] { "b", "c", "a", "d" },
                BarButtons.Move(ids, "a", 2));
            Assert.Equal(new[] { "d", "a", "b", "c" },
                BarButtons.Move(ids, "d", 0));
            Assert.Equal(new[] { "b", "c", "d", "a" },
                BarButtons.Move(ids, "a", 99));
            Assert.Equal(ids, BarButtons.Move(ids, "nope", 1));
            Assert.Equal(ids, BarButtons.Move(ids, "b", 1));
        }

        [Fact]
        public void OptionsOrderEnabledBubbleTopDisabledAlpha()
        {
            var all = new[] { "hub.logs", "hub.irc",
                "hub.approvals", "player.eq", "hub.audit" };
            Assert.Equal(
                new[] { "player.eq", "hub.approvals",
                    "hub.audit", "hub.irc", "hub.logs" },
                BarButtons.OptionsOrder(all,
                    new[] { "player.eq", "hub.approvals",
                        "player.eq", "nope.bogus" }));
            Assert.Equal(
                new[] { "hub.approvals", "hub.audit",
                    "hub.irc", "hub.logs", "player.eq" },
                BarButtons.OptionsOrder(all,
                    System.Array.Empty<string>()));
        }

        [Fact]
        public void SetEnabledAppendsAndRemoves()
        {
            var on = new[] { "a", "b" };
            Assert.Equal(new[] { "a", "b", "c" },
                BarButtons.SetEnabled(on, "c", true));
            Assert.Equal(new[] { "b", "a" },
                BarButtons.SetEnabled(on, "a", true));
            Assert.Equal(new[] { "b" },
                BarButtons.SetEnabled(on, "a", false));
            Assert.Equal(on,
                BarButtons.SetEnabled(on, "nope", false));
        }
    }
}
