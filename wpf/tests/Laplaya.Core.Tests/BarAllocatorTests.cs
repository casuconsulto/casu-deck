using System;
using System.Collections.Generic;
using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // appbar allocator (contract v20, surfaces spec
    // slice 2): zones rigid, user order beats
    // priority, flexible floor before collapse,
    // lowest priority collapses through steps into
    // overflow, nothing clipped at any width.
    public sealed class BarAllocatorTests
    {
        private static BarSegmentInput Seg(string id,
            string zone, int priority, double size,
            string module = "shell",
            double? rank = null, bool flexible = false,
            bool pinned = false,
            bool neverOverflow = false,
            params (string Name, double Size,
                double Floor)[] steps)
        {
            var input = new BarSegmentInput
            {
                Id = id,
                ModuleId = module,
                Zone = zone,
                Priority = priority,
                Flexible = flexible,
                Pinned = pinned,
                NeverOverflow = neverOverflow,
            };
            if (rank.HasValue)
                input.CollapseRank = rank.Value;
            if (steps.Length == 0)
                input.Steps.Add(new BarSegmentStep
                {
                    Name = "full", Size = size,
                });
            else
                foreach (var (name, stepSize, floor)
                         in steps)
                    input.Steps.Add(new BarSegmentStep
                    {
                        Name = name,
                        Size = stepSize,
                        Floor = floor,
                    });
            return input;
        }

        // the shell's default bar, horizontal sizes:
        // grip/station/transport leading, now-playing
        // flexible primary, volume trailing, chips
        // trailing cells, action buttons actions
        private static List<BarSegmentInput> ShellBar(
            bool chips = false) =>
            new List<BarSegmentInput>
            {
                Seg("shell.grip", "leading", 0, 14,
                    rank: 0, neverOverflow: true),
                Seg("shell.station", "leading", 10, 0,
                    rank: 35,
                    steps: new[]
                    {
                        ("full", 87.0, -1.0),
                        ("icon", 40.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("shell.transport", "leading", 20, 0,
                    rank: 25,
                    steps: new[]
                    {
                        ("full", 114.0, -1.0),
                        ("icon", 50.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("shell.now-playing", "primary", 10,
                    0, rank: 15, flexible: true,
                    steps: new[]
                    {
                        ("full", 0.0, 30.0),
                        ("compact", 0.0, 24.0),
                        ("icon", 24.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("shell.volume", "trailing", 0, 0,
                    rank: 40,
                    steps: new[]
                    {
                        ("full", 139.0, -1.0),
                        ("compact", 96.0, -1.0),
                        ("icon", 52.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
            }.Concat(chips
                ? new[]
                {
                    Seg("pet.keyboard", "trailing", 110,
                        70, module: "la.pet", rank: 61),
                    Seg("cast.tv", "trailing", 120, 70,
                        module: "la.cast", rank: 62),
                }
                : Array.Empty<BarSegmentInput>())
            .Concat(new[]
            {
                Seg("hub.approvals", "actions", 0, 79,
                    rank: 70, pinned: true),
                Seg("player.search", "actions", 1, 48,
                    rank: 71),
                Seg("player.library", "actions", 2, 42,
                    rank: 72),
                Seg("player.queue", "actions", 3, 48,
                    rank: 73),
                Seg("player.eq", "actions", 4, 36,
                    rank: 74),
                Seg("cast.open", "actions", 5, 36,
                    rank: 75),
                Seg("hub.options", "actions", 6, 34,
                    rank: 76),
                Seg("hub.bar", "actions", 7, 34,
                    rank: 77),
            }).ToList();

        [Fact]
        public void ZonesOrderAndPriority()
        {
            var order = BarAllocator.Order(new[]
            {
                Seg("b.two", "trailing", 10, 10,
                    module: "la.b"),
                Seg("a.one", "leading", 50, 10,
                    module: "la.a"),
                Seg("a.two", "primary", 10, 10,
                    module: "la.a"),
                Seg("b.one", "leading", 50, 10,
                    module: "la.b"),
                Seg("a.three", "actions", 0, 10,
                    module: "la.a"),
            }, null);
            // zone first; priority tie in leading
            // breaks by module id, never load order
            Assert.Equal(
                new[]
                {
                    "a.one", "b.one", "a.two", "b.two",
                    "a.three",
                },
                order.Select(s => s.Id));
        }

        [Fact]
        public void UserOrderBeatsPriorityWithinZone()
        {
            var segs = new[]
            {
                Seg("shell.station", "leading", 10, 90),
                Seg("shell.transport", "leading", 20,
                    110),
                Seg("shell.volume", "trailing", 0, 150),
                Seg("pet.keyboard", "trailing", 110,
                    70, module: "la.pet"),
            };
            var order = BarAllocator.Order(segs,
                new[]
                {
                    "shell.transport", "pet.keyboard",
                    "shell.station", "shell.volume",
                });
            // user order inside each zone; zones stay
            // rigid even though the persisted list
            // interleaves them
            Assert.Equal(
                new[]
                {
                    "shell.transport", "shell.station",
                    "pet.keyboard", "shell.volume",
                },
                order.Select(s => s.Id));
        }

        [Fact]
        public void UnmovedSegmentKeepsDeclaredPlace()
        {
            var segs = new[]
            {
                Seg("shell.volume", "trailing", 0, 150),
                Seg("pet.keyboard", "trailing", 110,
                    70, module: "la.pet"),
                Seg("cast.tv", "trailing", 120, 70,
                    module: "la.cast"),
            };
            // user moved cast before volume; pet was
            // never moved and keeps its declared
            // place relative to both neighbors
            var order = BarAllocator.Order(segs,
                new[] { "cast.tv", "shell.volume" });
            Assert.Equal(
                new[]
                {
                    "cast.tv", "shell.volume",
                    "pet.keyboard",
                },
                order.Select(s => s.Id));
            // a returning segment re-enters where
            // the user left it (absent ids in the
            // persisted list are skipped, not lost)
            var withAbsent = BarAllocator.Order(segs,
                new[]
                {
                    "gone.segment", "cast.tv",
                    "pet.keyboard", "shell.volume",
                });
            Assert.Equal(
                new[]
                {
                    "cast.tv", "pet.keyboard",
                    "shell.volume",
                },
                withAbsent.Select(s => s.Id));
        }

        [Fact]
        public void DefaultBarFitsHorizontal760()
        {
            var alloc = BarAllocator.Allocate(
                ShellBar(), null, 760, 40);
            Assert.Empty(alloc.Overflow);
            Assert.False(alloc.Overfull);
            Assert.Equal(
                new[]
                {
                    "shell.grip", "shell.station",
                    "shell.transport",
                    "shell.now-playing",
                    "shell.volume", "hub.approvals",
                    "player.search", "player.library",
                    "player.queue", "player.eq",
                    "cast.open", "hub.options",
                    "hub.bar",
                },
                alloc.Placed.Select(p => p.Input.Id));
            // flexible now-playing absorbs the slack
            var nowPlaying = alloc.Placed.Single(p =>
                p.Input.Id == "shell.now-playing");
            Assert.True(nowPlaying.Size >= 30);
            Assert.Equal(760, alloc.UsedSize, 3);
        }

        [Fact]
        public void ChipsPushActionsIntoOverflowNotClip()
        {
            var alloc = BarAllocator.Allocate(
                ShellBar(chips: true), null, 760, 40);
            // lowest priority (highest rank) cells
            // overflow first; approvals pinned stays
            Assert.Contains(alloc.Placed, p =>
                p.Input.Id == "hub.approvals");
            Assert.Contains(alloc.Placed, p =>
                p.Input.Id == "pet.keyboard");
            Assert.NotEmpty(alloc.Overflow);
            Assert.All(alloc.Overflow, p =>
                Assert.Equal("hidden", p.StepName));
            // placed + overflow affordance fits
            Assert.True(alloc.UsedSize + 40 <= 760.001);
            Assert.False(alloc.Overfull);
        }

        [Fact]
        public void CollapseWalksStepsBeforeOverflow()
        {
            var segs = new[]
            {
                Seg("shell.grip", "leading", 0, 14,
                    rank: 0, neverOverflow: true),
                Seg("shell.volume", "trailing", 0, 0,
                    rank: 40,
                    steps: new[]
                    {
                        ("full", 150.0, -1.0),
                        ("compact", 96.0, -1.0),
                        ("icon", 52.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("player.search", "actions", 0, 51,
                    rank: 71),
            };
            // 220: everything full, no overflow
            var alloc = BarAllocator.Allocate(segs,
                null, 220, 40);
            Assert.Empty(alloc.Overflow);
            Assert.Equal("full", alloc.Placed.Single(
                p => p.Input.Id == "shell.volume")
                .StepName);
            // 200: button overflows first (lowest
            // priority), volume steps to compact to
            // make room for the affordance itself
            alloc = BarAllocator.Allocate(segs,
                null, 200, 40);
            Assert.Equal("compact", alloc.Placed
                .Single(p =>
                    p.Input.Id == "shell.volume")
                .StepName);
            Assert.Equal(
                new[] { "player.search" },
                alloc.Overflow.Select(p => p.Input.Id));
            // 130: volume icon, button still out
            alloc = BarAllocator.Allocate(segs, null,
                130, 40);
            Assert.Equal("icon", alloc.Placed.Single(
                p => p.Input.Id == "shell.volume")
                .StepName);
            // 100: volume hidden into overflow, grip
            // never overflows
            alloc = BarAllocator.Allocate(segs, null,
                100, 40);
            Assert.Equal(
                new[] { "shell.grip" },
                alloc.Placed.Select(p => p.Input.Id));
            Assert.Equal(
                new[]
                {
                    "shell.volume", "player.search",
                },
                alloc.Overflow.Select(p => p.Input.Id));
        }

        [Fact]
        public void FlexibleShrinksToFloorBeforeCollapse()
        {
            var segs = ShellBar();
            // downloads appear in primary: now-playing
            // truncates, nothing else moves or hides
            segs.Add(Seg("shell.downloads", "primary",
                20, 170, rank: 45,
                steps: new[]
                {
                    ("full", 170.0, -1.0),
                    ("compact", 110.0, -1.0),
                    ("hidden", 0.0, -1.0),
                }));
            var wide = BarAllocator.Allocate(segs,
                null, 1200, 40);
            var narrow = BarAllocator.Allocate(segs,
                null, 960, 40);
            Assert.Empty(wide.Overflow);
            Assert.Empty(narrow.Overflow);
            double Wide(string id) => wide.Placed
                .Single(p => p.Input.Id == id).Size;
            double Narrow(string id) => narrow.Placed
                .Single(p => p.Input.Id == id).Size;
            Assert.True(Narrow("shell.now-playing") <
                        Wide("shell.now-playing"));
            Assert.Equal(Wide("shell.volume"),
                Narrow("shell.volume"));
            Assert.Equal(Wide("shell.transport"),
                Narrow("shell.transport"));
        }

        [Fact]
        public void NothingClippedAtAnyWidth()
        {
            foreach (var chips in new[] { false, true })
            for (double width = 40; width <= 1600;
                 width += 7)
            {
                var alloc = BarAllocator.Allocate(
                    ShellBar(chips), null, width, 40);
                double total = alloc.UsedSize +
                    (alloc.Overflow.Count > 0 ? 40 : 0);
                Assert.True(total <= width + 0.001 ||
                            alloc.Overfull,
                    "width " + width + " chips " +
                    chips + " total " + total);
                // every cell placed or named
                Assert.Equal(
                    ShellBar(chips).Count,
                    alloc.Placed.Count +
                    alloc.Overflow.Count);
                // grip never overflows
                Assert.Contains(alloc.Placed, p =>
                    p.Input.Id == "shell.grip");
            }
        }

        [Fact]
        public void PinnedCollapsesLast()
        {
            var segs = new[]
            {
                Seg("hub.approvals", "actions", 0, 79,
                    rank: 70, pinned: true),
                Seg("shell.volume", "trailing", 0, 150,
                    rank: 40),
            };
            var alloc = BarAllocator.Allocate(segs,
                null, 140, 40);
            // volume (unpinned) hides before the
            // pinned approvals button despite its
            // better rank
            Assert.Equal(
                new[] { "hub.approvals" },
                alloc.Placed.Select(p => p.Input.Id));
            Assert.Equal(
                new[] { "shell.volume" },
                alloc.Overflow.Select(p => p.Input.Id));
        }

        [Fact]
        public void VerticalIsSameAllocatorRotated()
        {
            // vertical strip heights: same cells,
            // height sizes, scarce axis is height
            var segs = new[]
            {
                Seg("shell.grip", "leading", 0, 14,
                    rank: 0, neverOverflow: true),
                Seg("shell.station", "leading", 10, 38,
                    rank: 35),
                Seg("shell.transport", "leading", 20, 0,
                    rank: 25,
                    steps: new[]
                    {
                        ("full", 78.0, -1.0),
                        ("compact", 46.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("shell.now-playing", "primary", 10,
                    0, rank: 15, flexible: true,
                    steps: new[]
                    {
                        ("full", 0.0, 56.0),
                        ("compact", 0.0, 40.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("shell.volume", "trailing", 0, 0,
                    rank: 40,
                    steps: new[]
                    {
                        ("full", 150.0, -1.0),
                        ("compact", 96.0, -1.0),
                        ("icon", 40.0, -1.0),
                        ("hidden", 0.0, -1.0),
                    }),
                Seg("hub.approvals", "actions", 0, 31,
                    rank: 70, pinned: true),
            };
            var alloc = BarAllocator.Allocate(segs,
                null, 640, 34);
            Assert.Empty(alloc.Overflow);
            Assert.Equal(640, alloc.UsedSize, 3);
            // short strip: actions/volume collapse,
            // grip + transport + now-playing remain
            alloc = BarAllocator.Allocate(segs, null,
                240, 34);
            Assert.Contains(alloc.Placed, p =>
                p.Input.Id == "shell.grip");
            Assert.Contains(alloc.Placed, p =>
                p.Input.Id == "shell.now-playing");
            Assert.True(alloc.UsedSize +
                (alloc.Overflow.Count > 0 ? 34 : 0)
                <= 240.001);
        }

        [Fact]
        public void OrderCsvAndPersistedMerge()
        {
            Assert.Equal(
                new[] { "a.one", "b.two" },
                BarAllocator.ParseOrder(
                    " a.one, b.two ,a.one, none,"));
            Assert.Empty(BarAllocator.ParseOrder(null));
            Assert.Empty(BarAllocator.ParseOrder(""));
            // drag persists present ids in new order;
            // absent ids keep their slots
            var merged = BarAllocator
                .MergePersistedOrder(
                    new[]
                    {
                        "shell.volume", "gone.segment",
                        "pet.keyboard", "cast.tv",
                    },
                    new[]
                    {
                        "cast.tv", "shell.volume",
                        "pet.keyboard",
                    });
            Assert.Equal(
                new[]
                {
                    "cast.tv", "gone.segment",
                    "shell.volume", "pet.keyboard",
                },
                merged);
            // first drag: nothing persisted yet
            Assert.Equal(
                new[] { "b.two", "a.one" },
                BarAllocator.MergePersistedOrder(
                    Array.Empty<string>(),
                    new[] { "b.two", "a.one" }));
        }
    }
}
