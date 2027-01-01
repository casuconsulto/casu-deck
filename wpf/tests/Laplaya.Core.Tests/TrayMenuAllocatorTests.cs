using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // customizable tray (oz dec 28 2026): module-
    // exposed tray items reorder / hide / pin like
    // appbar segments. declared priority is the
    // default, user order beats it, pinned block
    // first, hidden withdrawn, quit/lifecycle/badge
    // unhideable, prefs survive module absence.
    public sealed class TrayMenuAllocatorTests
    {
        private static TrayItemInput Item(string id,
            int priority, string module = "shell",
            bool separator = false,
            bool unhideable = false) =>
            new TrayItemInput
            {
                Id = id,
                ModuleId = module,
                Priority = priority,
                SeparatorBefore = separator,
                Unhideable = unhideable,
            };

        private static List<TrayItemInput> Menu() =>
            new List<TrayItemInput>
            {
                Item("shell.search", 20),
                Item("shell.options", 80),
                Item("logia.logs", 110, "la.logia"),
                Item("approvals.queue", 120,
                    "la.approvals", unhideable: true),
                Item("irc.tray", 140, "la.irc"),
                Item("shell.daemon-toggle", 190,
                    separator: true),
                Item("shell.quit", 220,
                    separator: true,
                    unhideable: true),
            };

        private static string[] Ids(
            List<TrayItemInput> items) =>
            items.Select(i => i.Id).ToArray();

        [Fact]
        public void DaemonToggleTextFlipsWithState()
        {
            // one dynamic entry (oz dec 28 2026):
            // start when stopped, stop when started,
            // supervisor tray words.
            Assert.Equal("start daemon",
                TrayMenuAllocator.DaemonToggleText(
                    daemonOnline: false));
            Assert.Equal("stop daemon",
                TrayMenuAllocator.DaemonToggleText(
                    daemonOnline: true));
        }

        [Fact]
        public void DeclaredOrderIsDefault()
        {
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), new TrayPrefs());
            Assert.Equal(new[]
            {
                "shell.search", "shell.options",
                "logia.logs", "approvals.queue",
                "irc.tray", "shell.daemon-toggle",
                "shell.quit",
            }, Ids(arranged));
            Assert.False(arranged[0].SeparatorBefore);
            Assert.True(arranged[5].SeparatorBefore);
            Assert.True(arranged[6].SeparatorBefore);
        }

        [Fact]
        public void UserOrderBeatsPriority()
        {
            var prefs = TrayPrefs.Parse(
                "irc.tray,shell.options", "", "");
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            // moved items take user order; unmoved
            // keep declared place relative to them
            Assert.Equal("shell.search",
                arranged[0].Id);
            Assert.True(
                System.Array.IndexOf(Ids(arranged),
                    "irc.tray") <
                System.Array.IndexOf(Ids(arranged),
                    "shell.options"));
            Assert.Equal("shell.quit",
                arranged[^1].Id);
        }

        [Fact]
        public void HiddenWithdrawsUnhideableStays()
        {
            var prefs = TrayPrefs.Parse("",
                "shell.search,approvals.queue," +
                "shell.quit", "");
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            Assert.DoesNotContain("shell.search",
                Ids(arranged));
            Assert.Contains("approvals.queue",
                Ids(arranged));
            Assert.Contains("shell.quit",
                Ids(arranged));
        }

        [Fact]
        public void PinnedBlockFirstWithSeparator()
        {
            var prefs = TrayPrefs.Parse("", "",
                "irc.tray,approvals.queue");
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            // pinned in declared order (no user
            // order), then separator, then the rest
            Assert.Equal(new[]
            {
                "approvals.queue", "irc.tray",
                "shell.search",
            }, Ids(arranged).Take(3).ToArray());
            Assert.False(arranged[0].SeparatorBefore);
            Assert.False(arranged[1].SeparatorBefore);
            Assert.True(arranged[2].SeparatorBefore);
        }

        [Fact]
        public void PinnedAndHiddenAndOrderCompose()
        {
            var prefs = TrayPrefs.Parse(
                "shell.options,irc.tray",
                "logia.logs",
                "shell.options");
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            Assert.Equal("shell.options",
                arranged[0].Id);
            Assert.DoesNotContain("logia.logs",
                Ids(arranged));
            Assert.True(arranged[1].SeparatorBefore);
        }

        [Fact]
        public void AbsentIdsKeepSlotsAndReturn()
        {
            var prefs = TrayPrefs.Parse(
                "pet.tray,shell.search",
                "pet.tray", "pet.tray");
            // pet absent: prefs inert, menu intact
            var without = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            Assert.Contains("shell.search",
                Ids(without));
            // pet returns: hidden still applies even
            // though pinned + ordered first
            var menu = Menu();
            menu.Add(Item("pet.tray", 150, "la.pet"));
            var with = TrayMenuAllocator.Arrange(
                menu, prefs);
            Assert.DoesNotContain("pet.tray",
                Ids(with));
        }

        [Fact]
        public void SeparatorNeverLeadsAfterHide()
        {
            var prefs = TrayPrefs.Parse("",
                "shell.search,shell.options," +
                "logia.logs,irc.tray", "");
            var arranged = TrayMenuAllocator.Arrange(
                Menu(), prefs);
            Assert.Equal("approvals.queue",
                arranged[0].Id);
            Assert.False(arranged[0].SeparatorBefore);
        }

        [Fact]
        public void UnhideableTableNamesLifecycle()
        {
            Assert.True(TrayMenuAllocator
                .IsUnhideable("shell.quit"));
            Assert.True(TrayMenuAllocator
                .IsUnhideable("supervisor.quit"));
            Assert.True(TrayMenuAllocator
                .IsUnhideable("SUPERVISOR.TOGGLE-SHELL"));
            Assert.False(TrayMenuAllocator
                .IsUnhideable("shell.search"));
            Assert.False(TrayMenuAllocator
                .IsUnhideable(""));
        }

        [Fact]
        public void PrefsParseCsvRules()
        {
            var prefs = TrayPrefs.Parse(
                " a.x , b.y ,a.x,none,",
                null, "c.z");
            Assert.Equal(new[] { "a.x", "b.y" },
                prefs.Order.ToArray());
            Assert.Empty(prefs.Hidden);
            Assert.Equal(new[] { "c.z" },
                prefs.Pinned.ToArray());
        }

        [Fact]
        public void ConfigReadsTraySection()
        {
            var cfg = ConfigResolver.Resolve(
                IniDocument.Parse(
                    "[tray]\n" +
                    "item_order=irc.tray,shell.search\n" +
                    "hidden_items=shell.pond\n" +
                    "pinned_items=approvals.queue\n"),
                "/base", _ => null);
            Assert.Equal(
                new[] { "irc.tray", "shell.search" },
                cfg.Tray.Order.ToArray());
            Assert.Equal(new[] { "shell.pond" },
                cfg.Tray.Hidden.ToArray());
            Assert.Equal(new[] { "approvals.queue" },
                cfg.Tray.Pinned.ToArray());
            var empty = ConfigResolver.Resolve(
                IniDocument.Parse(""), "/base",
                _ => null);
            Assert.Empty(empty.Tray.Order);
            Assert.Empty(empty.Tray.Hidden);
            Assert.Empty(empty.Tray.Pinned);
            var ctx = ConfigResolver.Resolve(
                IniDocument.Parse(
                    "[context-menu]\n" +
                    "item_order=shell.ctx.auth\n" +
                    "hidden_items=shell.ctx.eq\n" +
                    "pinned_items=shell.ctx.auth\n"),
                "/base", _ => null);
            Assert.Equal(
                new[] { "shell.ctx.auth" },
                ctx.ContextMenu.Order.ToArray());
            Assert.Equal(
                new[] { "shell.ctx.eq" },
                ctx.ContextMenu.Hidden.ToArray());
            Assert.Equal(
                new[] { "shell.ctx.auth" },
                ctx.ContextMenu.Pinned.ToArray());
            // context prefs arrange like tray;
            // ctx quit ignores hidden
            var arranged = TrayMenuAllocator.Arrange(
                new[]
                {
                    Item("shell.ctx.search", 10),
                    Item("shell.ctx.auth", 85),
                    Item("shell.ctx.quit", 160,
                        unhideable: TrayMenuAllocator
                            .IsUnhideable(
                                "shell.ctx.quit")),
                },
                TrayPrefs.Parse("shell.ctx.auth",
                    "shell.ctx.search,shell.ctx.quit",
                    "shell.ctx.auth"));
            Assert.Equal(
                new[]
                {
                    "shell.ctx.auth",
                    "shell.ctx.quit",
                },
                arranged.Select(i => i.Id)
                    .ToArray());
            Assert.True(TrayMenuAllocator
                .IsUnhideable("shell.ctx.quit"));
        }
    }
}
