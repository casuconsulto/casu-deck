using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // appbar allocator (contract v20, surfaces spec
    // slice 2): the bar is a host, not a layout. every
    // cell in it -- shell segments, module segments,
    // status chips, action buttons -- is an input here;
    // the allocator orders them into zones, honors the
    // user's ctrl+drag order over declared priority,
    // shrinks flexible segments to their floor, then
    // collapses lowest-priority cells through their
    // declared steps into overflow. nothing is clipped:
    // a cell is placed at a declared form, or it is
    // named in overflow, never half-rendered.
    //
    // pure logic, no wpf: the shell measures/declares
    // long-axis sizes per orientation (width horizontal,
    // height vertical -- the same allocator rotated) and
    // renders the placements. priority is both the
    // within-zone order and the collapse importance:
    // lower number orders earlier and collapses later.
    // ties break by module id, then surface id, never
    // by load order (which changes across swaps).

    // one collapse form of a segment, full first.
    // Size is the long-axis size the form wants;
    // Floor is the smallest it accepts (flexible
    // segments shrink Size -> Floor before anything
    // collapses; a truncatable form ellipsizes its
    // text instead of clipping controls). the hidden
    // form has Size 0 and lands in overflow.
    public sealed class BarSegmentStep
    {
        public string Name { get; set; } = "full";
        public double Size { get; set; }
        public double Floor { get; set; } = -1;

        public double EffectiveFloor =>
            Floor < 0 ? Size : Math.Min(Floor, Size);
    }

    public sealed class BarSegmentInput
    {
        public string Id { get; set; } = "";
        public string ModuleId { get; set; } = "";
        // leading | primary | trailing | actions
        public string Zone { get; set; } = "primary";
        // within-zone order; lower earlier
        public int Priority { get; set; }
        // collapse importance; lower collapses later.
        // defaults to Priority when unset (host maps
        // chip/action cells onto their own band so a
        // chip's declared row order is not also its
        // claim against the volume segment).
        public double CollapseRank { get; set; } =
            double.NaN;
        // flexible segments share the slack and shrink
        // to their floor before collapse begins
        public bool Flexible { get; set; }
        // user-pinned (approvals): collapses last
        public bool Pinned { get; set; }
        // never hides into overflow (the grip: the
        // bar's drag identity stays on the edge)
        public bool NeverOverflow { get; set; }
        public List<BarSegmentStep> Steps { get; set; } =
            new List<BarSegmentStep>();

        public double Rank => double.IsNaN(CollapseRank)
            ? Priority : CollapseRank;
    }

    public sealed class BarPlacement
    {
        public BarSegmentInput Input { get; set; } =
            new BarSegmentInput();
        public int StepIndex { get; set; }
        public string StepName { get; set; } = "full";
        // allocated long-axis size (0 in overflow)
        public double Size { get; set; }
        public bool InOverflow { get; set; }
    }

    public sealed class BarAllocation
    {
        // placed cells in bar order
        public List<BarPlacement> Placed { get; set; } =
            new List<BarPlacement>();
        // hidden cells in bar order, named by the
        // overflow affordance
        public List<BarPlacement> Overflow { get; set; } =
            new List<BarPlacement>();
        // long-axis size the placed cells take
        // (overflow affordance not included)
        public double UsedSize { get; set; }
        // true only when never-overflow cells alone
        // exceed the bar; everything else is placed
        // or named in overflow within the length
        public bool Overfull { get; set; }
    }

    public static class BarAllocator
    {
        public static int ZoneRank(string? zone) =>
            (zone ?? "").Trim().ToLowerInvariant() switch
            {
                "leading" => 0,
                "primary" => 1,
                "trailing" => 2,
                "actions" => 3,
                _ => 1,
            };

        // declared order: zone, priority, module id,
        // surface id.
        public static List<BarSegmentInput> DeclaredOrder(
            IEnumerable<BarSegmentInput> segments) =>
            segments
                .OrderBy(s => ZoneRank(s.Zone))
                .ThenBy(s => s.Priority)
                .ThenBy(s => s.ModuleId,
                    StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Id,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

        // bar order: zones are rigid (a segment never
        // leaves its declared zone), user order beats
        // declared priority inside the zone. a segment
        // the user has never moved keeps its declared
        // place relative to moved neighbors: it inserts
        // after the neighbors declared before it. user
        // order survives absence -- ids in the list with
        // no live segment are skipped here and kept in
        // the persisted list, so a returning segment
        // re-enters where the user left it.
        public static List<BarSegmentInput> Order(
            IEnumerable<BarSegmentInput> segments,
            IReadOnlyList<string>? userOrder)
        {
            var declared = DeclaredOrder(segments);
            if (userOrder == null || userOrder.Count == 0)
                return declared;
            var userIndex =
                new Dictionary<string, int>(
                    StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < userOrder.Count; i++)
                if (!userIndex.ContainsKey(userOrder[i]))
                    userIndex[userOrder[i]] = i;
            var result = new List<BarSegmentInput>();
            foreach (var zone in declared
                         .GroupBy(s => ZoneRank(s.Zone))
                         .OrderBy(g => g.Key))
            {
                var inZone = zone.ToList();
                var moved = inZone
                    .Where(s => userIndex.ContainsKey(s.Id))
                    .OrderBy(s => userIndex[s.Id])
                    .ToList();
                if (moved.Count == 0)
                {
                    result.AddRange(inZone);
                    continue;
                }
                var merged = new List<BarSegmentInput>(
                    moved);
                foreach (var seg in inZone.Where(s =>
                             !userIndex.ContainsKey(s.Id)))
                {
                    // insert after every merged neighbor
                    // declared before this segment
                    // (priority, then module, then id);
                    // moved neighbors keep user order
                    // among themselves
                    int at = 0;
                    for (int i = 0; i < merged.Count; i++)
                        if (DeclaredBefore(merged[i], seg))
                            at = i + 1;
                    merged.Insert(at, seg);
                }
                result.AddRange(merged);
            }
            return result;
        }

        private static bool DeclaredBefore(
            BarSegmentInput a, BarSegmentInput b)
        {
            if (a.Priority != b.Priority)
                return a.Priority < b.Priority;
            int byModule = string.Compare(a.ModuleId,
                b.ModuleId,
                StringComparison.OrdinalIgnoreCase);
            if (byModule != 0) return byModule < 0;
            return string.Compare(a.Id, b.Id,
                StringComparison.OrdinalIgnoreCase) < 0;
        }

        // allocate `available` long-axis length.
        // overflowSize is the affordance's own size,
        // reserved only when overflow is non-empty
        // (reserving can push more cells out; iterate
        // to a fixed point, the overflow set only grows).
        public static BarAllocation Allocate(
            IEnumerable<BarSegmentInput> segments,
            IReadOnlyList<string>? userOrder,
            double available, double overflowSize)
        {
            var ordered = Order(segments, userOrder);
            var allocation = AllocateOnce(ordered,
                available);
            if (overflowSize > 0)
                for (int guard = 0;
                     guard <= ordered.Count + 1 &&
                     allocation.Overflow.Count > 0;
                     guard++)
                {
                    var next = AllocateOnce(ordered,
                        available - overflowSize);
                    bool same = next.Overflow
                        .Select(p => p.Input.Id)
                        .SequenceEqual(allocation.Overflow
                            .Select(p => p.Input.Id),
                            StringComparer
                                .OrdinalIgnoreCase);
                    allocation = next;
                    if (same) break;
                }
            return allocation;
        }

        private sealed class Cell
        {
            public BarSegmentInput Input = null!;
            public int Order;
            public int Step;
            public bool Hidden;
            public BarSegmentStep Form =>
                Input.Steps[Math.Min(Step,
                    Input.Steps.Count - 1)];
            public double Floor => Hidden
                ? 0 : Form.EffectiveFloor;
            public double Want => Hidden
                ? 0 : Form.Size;
            // can this cell shrink further, by step
            // or by hiding?
            public bool CanCollapse =>
                !Hidden &&
                (Step + 1 < Input.Steps.Count ||
                 !Input.NeverOverflow);
        }

        private static BarAllocation AllocateOnce(
            List<BarSegmentInput> ordered,
            double available)
        {
            available = Math.Max(0, available);
            var cells = ordered.Select((s, i) =>
            {
                var input = Normalize(s);
                return new Cell
                {
                    Input = input,
                    Order = i,
                    Step = 0,
                    Hidden = input.Steps[0].Name ==
                        "hidden",
                };
            }).ToList();

            // shrink flexible to floor, then collapse
            // lowest-priority one step at a time until
            // the floors fit or nothing can collapse
            while (cells.Sum(c => c.Floor) > available)
            {
                var candidate = cells
                    .Where(c => c.CanCollapse)
                    .OrderBy(c => c.Input.Pinned)
                    .ThenByDescending(c => c.Input.Rank)
                    .ThenByDescending(c => c.Order)
                    .FirstOrDefault();
                if (candidate == null) break;
                if (candidate.Step + 1 <
                    candidate.Input.Steps.Count)
                {
                    candidate.Step++;
                    if (candidate.Form.Name == "hidden")
                        candidate.Hidden = true;
                }
                else candidate.Hidden = true;
            }

            // sizes: floors first, flexible share the
            // slack up to their form size (a flexible
            // form with Size 0 is uncapped and takes
            // whatever remains, the star column)
            var sizes = cells.ToDictionary(c => c,
                c => c.Floor);
            double slack = available -
                cells.Sum(c => c.Floor);
            if (slack > 0)
            {
                var flexible = cells.Where(c =>
                    !c.Hidden && c.Input.Flexible)
                    .ToList();
                // water-fill: flexible cells grow in
                // equal shares; a capped form (Size >
                // Floor) stops at its size, an uncapped
                // form (Size <= Floor, the star column)
                // keeps taking. slack left when every
                // flexible cell is capped stays
                // unallocated.
                double remaining = slack;
                var growing = new List<Cell>(flexible);
                while (remaining > 0.001 &&
                       growing.Count > 0)
                {
                    double share = remaining /
                        growing.Count;
                    var next = new List<Cell>();
                    foreach (var c in growing)
                    {
                        double room = c.Want > c.Floor
                            ? c.Want - sizes[c]
                            : double.PositiveInfinity;
                        double give = Math.Min(room,
                            share);
                        sizes[c] += give;
                        remaining -= give;
                        if (room > share + 0.001)
                            next.Add(c);
                    }
                    if (next.Count == growing.Count)
                        break;
                    growing = next;
                }
            }

            var result = new BarAllocation();
            foreach (var c in cells)
            {
                var placement = new BarPlacement
                {
                    Input = c.Input,
                    StepIndex = c.Hidden
                        ? c.Input.Steps.Count - 1
                        : c.Step,
                    StepName = c.Hidden
                        ? "hidden" : c.Form.Name,
                    Size = c.Hidden ? 0 : sizes[c],
                    InOverflow = c.Hidden,
                };
                if (c.Hidden)
                    result.Overflow.Add(placement);
                else
                    result.Placed.Add(placement);
            }
            result.UsedSize = result.Placed
                .Sum(p => p.Size);
            result.Overfull = cells
                .Where(c => !c.Hidden)
                .Sum(c => c.Floor) > available + 0.001;
            return result;
        }

        // defensive copy: at least one form, sizes
        // clamped, hidden form zeroed. host-declared
        // step order is trusted (validation checks the
        // vocabulary upstream).
        private static BarSegmentInput Normalize(
            BarSegmentInput s)
        {
            var steps = (s.Steps ??
                         new List<BarSegmentStep>())
                .Where(st => st != null)
                .Select(st => new BarSegmentStep
                {
                    Name = (st.Name ?? "full").Trim()
                        .ToLowerInvariant(),
                    Size = st.Name != null &&
                           st.Name.Trim().Equals(
                               "hidden",
                               StringComparison
                                   .OrdinalIgnoreCase)
                        ? 0
                        : Math.Max(0,
                            double.IsNaN(st.Size)
                                ? 0 : st.Size),
                    Floor = st.Floor,
                }).ToList();
            if (steps.Count == 0)
                steps.Add(new BarSegmentStep
                {
                    Name = "full", Size = 0,
                });
            return new BarSegmentInput
            {
                Id = s.Id ?? "",
                ModuleId = s.ModuleId ?? "",
                Zone = s.Zone ?? "primary",
                Priority = s.Priority,
                CollapseRank = s.CollapseRank,
                Flexible = s.Flexible,
                Pinned = s.Pinned,
                NeverOverflow = s.NeverOverflow,
                Steps = steps,
            };
        }

        // [bar] segment_order csv: ids trimmed,
        // deduped, order preserved. unknown ids are
        // kept -- user order survives module absence.
        public static List<string> ParseOrder(
            string? raw)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(raw))
                return result;
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var part in raw.Split(','))
            {
                var id = part.Trim();
                if (id == "" ||
                    id.Equals("none",
                        StringComparison
                            .OrdinalIgnoreCase))
                    continue;
                if (seen.Add(id)) result.Add(id);
            }
            return result;
        }

        public static string OrderToCsv(
            IEnumerable<string> ids) =>
            string.Join(",", ids);

        // persist a drag: the present ids take their
        // new order in the slots the present ids held
        // in the persisted list, absent ids keep their
        // slots (a returning segment re-enters where
        // the user left it, not at the end).
        public static List<string> MergePersistedOrder(
            IReadOnlyList<string> persisted,
            IReadOnlyList<string> presentInNewOrder)
        {
            var present = new HashSet<string>(
                presentInNewOrder,
                StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<string>(
                presentInNewOrder);
            var result = new List<string>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var id in persisted)
            {
                if (present.Contains(id))
                {
                    if (queue.Count > 0)
                    {
                        var next = queue.Dequeue();
                        if (seen.Add(next))
                            result.Add(next);
                    }
                }
                else if (seen.Add(id)) result.Add(id);
            }
            while (queue.Count > 0)
            {
                var next = queue.Dequeue();
                if (seen.Add(next)) result.Add(next);
            }
            return result;
        }
    }
}
