using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // declared module surfaces (contract v20,
    // surfaces spec slice 1): validation of the
    // declaration + its module.json mirror, and
    // the host registry that aggregates active
    // generations' surfaces for the shell to
    // render (chip row, tray menu, tray badge).
    //
    // pure logic, no wpf: the shell renders chips
    // and tray items from the snapshot; content
    // factories/probes/callbacks ride the
    // descriptor as object/delegates exactly like
    // overlay elements. thread-safe; change
    // subscribers fire outside the registry lock.
    //
    // swap shape mirrors OverlayElementRegistry:
    // declarations register at stage beside the
    // running generation, the snapshot carries
    // active generations only, membership flips at
    // cutover, drain withdraws everything (chips
    // clear, tray items and the badge claim
    // release) so a dead generation cannot pin
    // itself through chrome. the shell declares
    // its own surfaces under shell. through the
    // same registry; shell surfaces never
    // withdraw.

    // one surface in the snapshot lent to the
    // shell: descriptor + host-stamped provider
    // identity. generation 0 = shell provider.
    public sealed class SurfaceSnapshotEntry
    {
        public string ModuleId { get; set; } = "";
        public int Generation { get; set; }
        public SurfaceDescriptor Surface { get; set; } =
            new SurfaceDescriptor();
        // status-chip live state; label null =
        // hidden (declared, not currently shown)
        public string? ChipLabel { get; set; }
        public string ChipTooltip { get; set; } = "";
    }

    // the rendered surface set: visible chips in
    // chip-row order, tray items in menu order,
    // and the resolved tray badge claim (null =
    // no active claim, count cleared).
    public sealed class SurfaceSnapshot
    {
        public List<SurfaceSnapshotEntry> Chips
            { get; set; } =
            new List<SurfaceSnapshotEntry>();
        public List<SurfaceSnapshotEntry> TrayItems
            { get; set; } =
            new List<SurfaceSnapshotEntry>();
        public SurfaceSnapshotEntry? BadgeClaim
            { get; set; }
        public int BadgeCount { get; set; }
    }

    public static class SurfaceValidation
    {
        // kinds this host can render. slice 1:
        // status-chip + tray-item. later slices
        // widen this set; declaring a kind outside
        // it refuses the generation by name (the
        // module never loads and silently never
        // surfaces).
        public static readonly HashSet<string>
            HostedKinds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                SurfaceKinds.StatusChip,
                SurfaceKinds.TrayItem,
            };

        private static readonly HashSet<string>
            Zones = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "leading", "primary", "trailing",
                "actions",
            };

        private static readonly HashSet<string>
            Visibilities = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "always", "when-active", "on-demand",
            };

        private static readonly HashSet<string>
            HidePolicies = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "never", "on-fullscreen",
                "on-overlay",
                "on-fullscreen-or-overlay",
            };

        private static readonly HashSet<string>
            CollapseSteps = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "full", "compact", "icon", "hidden",
            };

        // "la.pet" -> "pet", "shell" -> "shell":
        // the prefix a provider's surface ids must
        // carry (same rule as overlay tenants).
        public static string ShortName(string moduleId)
        {
            var dot = (moduleId ?? "")
                .LastIndexOf('.');
            return dot >= 0
                ? moduleId!.Substring(dot + 1)
                : moduleId ?? "";
        }

        // validate one provider's declaration.
        // returns "" when valid, else the named
        // refusal. normalizes kind/zone/visibility/
        // hide-policy casing on the descriptors.
        public static string Validate(string moduleId,
            IReadOnlyList<SurfaceDescriptor> surfaces)
        {
            var prefix = ShortName(moduleId) + ".";
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var s in surfaces)
            {
                if (s == null)
                    return "surface descriptor is null";
                var id = (s.Id ?? "").Trim();
                if (!id.StartsWith(prefix,
                        StringComparison
                            .OrdinalIgnoreCase) ||
                    id.Length <= prefix.Length ||
                    !ModuleManifest.IsValidId(id))
                    return "surface id '" + id +
                        "' must start with '" + prefix +
                        "' (" + moduleId +
                        " declares only its own " +
                        "prefix)";
                if (!seen.Add(id))
                    return "duplicate surface id: " + id;
                s.Id = id;
                var kind = (s.Kind ?? "").Trim()
                    .ToLowerInvariant();
                if (!SurfaceKinds.All.Contains(kind))
                    return "surface " + id + " kind '" +
                        s.Kind + "' unknown (" +
                        string.Join(" | ",
                            SurfaceKinds.All) + ")";
                if (!HostedKinds.Contains(kind))
                    return "surface " + id + " kind '" +
                        kind + "' is not hosted by " +
                        "this shell yet (contract v20 " +
                        "slice 1 hosts status-chip + " +
                        "tray-item); refusing to load " +
                        "a module whose surface would " +
                        "silently never appear";
                s.Kind = kind;
                if (string.IsNullOrWhiteSpace(s.Title))
                    return "surface " + id +
                        " needs a title";
                s.Title = s.Title.Trim();
                var zone = (s.Zone ?? "").Trim()
                    .ToLowerInvariant();
                if (kind == SurfaceKinds.TrayItem)
                {
                    if (zone != "")
                        return "tray-item surface " +
                            id + " zone '" + s.Zone +
                            "' invalid (tray items " +
                            "have no appbar zone)";
                }
                else
                {
                    if (zone == "") zone = "trailing";
                    if (!Zones.Contains(zone))
                        return "surface " + id +
                            " zone '" + s.Zone +
                            "' unknown (leading | " +
                            "primary | trailing | " +
                            "actions)";
                }
                s.Zone = zone;
                var visibility = (s.Visibility ?? "")
                    .Trim().ToLowerInvariant();
                if (visibility == "")
                    visibility =
                        kind == SurfaceKinds.StatusChip
                            ? "when-active" : "always";
                if (!Visibilities.Contains(visibility))
                    return "surface " + id +
                        " visibility '" + s.Visibility +
                        "' unknown (always | " +
                        "when-active | on-demand)";
                s.Visibility = visibility;
                var hide = (s.HidePolicy ?? "").Trim()
                    .ToLowerInvariant();
                if (hide == "") hide = "never";
                if (!HidePolicies.Contains(hide))
                    return "surface " + id +
                        " hide policy '" +
                        s.HidePolicy + "' unknown " +
                        "(never | on-fullscreen | " +
                        "on-overlay | " +
                        "on-fullscreen-or-overlay)";
                s.HidePolicy = hide;
                foreach (var step in s.CollapseSteps ??
                         Array.Empty<string>())
                    if (!CollapseSteps.Contains(
                            (step ?? "").Trim()))
                        return "surface " + id +
                            " collapse step '" + step +
                            "' unknown (full | " +
                            "compact | icon | hidden)";
                if (s.MinWidth < 0 || s.MinHeight < 0 ||
                    s.PreferredWidth < 0 ||
                    s.PreferredHeight < 0 ||
                    double.IsNaN(s.MinWidth) ||
                    double.IsNaN(s.MinHeight) ||
                    double.IsNaN(s.PreferredWidth) ||
                    double.IsNaN(s.PreferredHeight))
                    return "surface " + id +
                        " sizes must be >= 0";
                // host-rendered kinds carry no
                // content factory: the host renders
                // the chip label / tray item itself
                if (s.CreateSurface != null)
                    return "surface " + id + " kind '" +
                        kind + "' is host-rendered; " +
                        "CreateSurface must be null";
                if (kind == SurfaceKinds.StatusChip)
                {
                    bool hasAction =
                        !string.IsNullOrWhiteSpace(
                            s.Action);
                    bool hasGroup =
                        !string.IsNullOrWhiteSpace(
                            s.OptionsGroup);
                    if (hasAction == hasGroup)
                        return "status-chip surface " +
                            id + " must declare " +
                            "exactly one click target " +
                            "(Action dispatch or " +
                            "OptionsGroup)";
                    if (s.ClaimsBadge)
                        return "status-chip surface " +
                            id + " cannot claim the " +
                            "tray badge (tray-item " +
                            "field)";
                }
                else // tray-item
                {
                    if (string.IsNullOrWhiteSpace(
                            s.Action) &&
                        s.OnInvoke == null)
                        return "tray-item surface " +
                            id + " needs an Action " +
                            "to dispatch";
                    if (s.ClaimsBadge &&
                        (string.IsNullOrWhiteSpace(
                             s.BadgeNounSingular) ||
                         string.IsNullOrWhiteSpace(
                             s.BadgeNounPlural)))
                        return "tray-item surface " +
                            id + " claims the badge " +
                            "but names no badge " +
                            "nouns (singular/plural)";
                }
            }
            return "";
        }

        // code declaration vs module.json mirror:
        // the static part (id/kind/title/zone)
        // must agree exactly, both directions.
        // returns "" when they agree.
        public static string Compare(
            IReadOnlyList<SurfaceDescriptor> declared,
            IReadOnlyList<SurfaceDescriptor> manifest)
        {
            static string Key(SurfaceDescriptor s) =>
                (s.Id ?? "").Trim().ToLowerInvariant() +
                "|" + (s.Kind ?? "").Trim()
                    .ToLowerInvariant() +
                "|" + (s.Title ?? "").Trim() +
                "|" + (s.Zone ?? "").Trim()
                    .ToLowerInvariant();
            var code = declared.Select(Key)
                .OrderBy(k => k,
                    StringComparer.Ordinal).ToList();
            var mirror = manifest.Select(Key)
                .OrderBy(k => k,
                    StringComparer.Ordinal).ToList();
            if (code.SequenceEqual(mirror)) return "";
            var onlyCode = code.Except(mirror)
                .Select(k => k.Split('|')[0]);
            var onlyMirror = mirror.Except(code)
                .Select(k => k.Split('|')[0]);
            return "surface declaration disagrees " +
                "with module.json mirror (code-only: " +
                string.Join(", ", onlyCode) +
                "; manifest-only: " +
                string.Join(", ", onlyMirror) +
                "); the static part (id/kind/title/" +
                "zone) must mirror exactly";
        }
    }

    public sealed class SurfaceRegistry
    {
        private sealed class Declaration
        {
            public string ModuleId = "";
            public int Generation; // 0 = shell
            public List<SurfaceDescriptor> Surfaces =
                new List<SurfaceDescriptor>();
            // live chip state by surface id
            public Dictionary<string,
                (string? Label, string Tooltip)>
                Chips = new Dictionary<string,
                    (string?, string)>(
                    StringComparer
                        .OrdinalIgnoreCase);
            // module-pushed badge count by surface
            // id; absent = shell count applies
            public Dictionary<string, int> Badges =
                new Dictionary<string, int>(
                    StringComparer
                        .OrdinalIgnoreCase);
        }

        private readonly object _gate = new object();
        private readonly List<Declaration> _decls =
            new List<Declaration>();
        private Dictionary<string, int> _active =
            new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
        // shell-counted badge value (approvals:
        // the daemon poll counts, the declared
        // claim renders -- approval visibility
        // never depends on the module pushing)
        private int _shellBadgeCount;
        private readonly List<Action> _subscribers =
            new List<Action>();
        private readonly Action<string> _log;

        public SurfaceRegistry(
            Action<string>? log = null) =>
            _log = log ?? (_ => { });

        public IDisposable Subscribe(Action onChanged)
        {
            lock (_gate) _subscribers.Add(onChanged);
            return new Subscription(this, onChanged);
        }

        private sealed class Subscription : IDisposable
        {
            private SurfaceRegistry? _owner;
            private readonly Action _callback;
            public Subscription(SurfaceRegistry owner,
                Action callback)
            {
                _owner = owner;
                _callback = callback;
            }
            public void Dispose()
            {
                if (_owner == null) return;
                lock (_owner._gate)
                    _owner._subscribers.Remove(_callback);
                _owner = null;
            }
        }

        private void Publish()
        {
            List<Action> subscribers;
            lock (_gate)
                subscribers = _subscribers.ToList();
            foreach (var subscriber in subscribers)
            {
                try { subscriber(); }
                catch (Exception ex)
                {
                    _log("surface subscriber failed: " +
                        ex.Message +
                        " (swap continues)");
                }
            }
        }

        // shell provider declarations (shell.
        // prefix, generation 0, never withdraw).
        // validated like any provider; a bad shell
        // declaration is a shell bug, named loudly.
        public void DeclareShell(
            IReadOnlyList<SurfaceDescriptor> surfaces)
        {
            var error = SurfaceValidation.Validate(
                "shell", surfaces);
            if (error != "")
            {
                _log("shell surface declaration " +
                    "refused: " + error);
                return;
            }
            lock (_gate)
            {
                _decls.RemoveAll(d =>
                    d.Generation == 0);
                _decls.Add(new Declaration
                {
                    ModuleId = "shell",
                    Generation = 0,
                    Surfaces = surfaces.ToList(),
                });
            }
            Publish();
        }

        // one generation's declaration, registered
        // at stage beside the running generation;
        // the snapshot flips it in at cutover via
        // SetActiveGenerations.
        public void DeclareGeneration(string moduleId,
            int generation,
            IReadOnlyList<SurfaceDescriptor> surfaces)
        {
            lock (_gate)
            {
                _decls.RemoveAll(d =>
                    d.Generation == generation &&
                    string.Equals(d.ModuleId, moduleId,
                        StringComparison
                            .OrdinalIgnoreCase));
                _decls.Add(new Declaration
                {
                    ModuleId = moduleId,
                    Generation = generation,
                    Surfaces = surfaces.ToList(),
                });
            }
        }

        // host pushes the active set at cutover /
        // rollback / shutdown, the same moments the
        // overlay snapshot flips.
        public void SetActiveGenerations(
            IReadOnlyDictionary<string, int> active)
        {
            lock (_gate)
                _active = new Dictionary<string, int>(
                    active,
                    StringComparer.OrdinalIgnoreCase);
            Publish();
        }

        // drain/dispose: withdraw the whole
        // generation -- chips clear, tray items and
        // badge claim release, OnDrain callbacks
        // fire and drop. idempotent.
        public int WithdrawGeneration(string moduleId,
            int generation)
        {
            List<SurfaceDescriptor> dropped;
            lock (_gate)
            {
                var decl = _decls.FirstOrDefault(d =>
                    d.Generation == generation &&
                    string.Equals(d.ModuleId, moduleId,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (decl == null) return 0;
                _decls.Remove(decl);
                dropped = decl.Surfaces;
            }
            foreach (var s in dropped)
            {
                try { s.OnDrain?.Invoke(); }
                catch (Exception ex)
                {
                    _log("surface " + s.Id + " (" +
                        moduleId + " gen " + generation +
                        ") OnDrain failed: " +
                        ex.Message +
                        " (drain continues)");
                }
            }
            Publish();
            return dropped.Count;
        }

        private Declaration? ActiveDeclLocked(
            string moduleId, int generation)
        {
            if (!_active.TryGetValue(moduleId,
                    out var active) ||
                active != generation)
                return null;
            return _decls.FirstOrDefault(d =>
                d.Generation == generation &&
                string.Equals(d.ModuleId, moduleId,
                    StringComparison.OrdinalIgnoreCase));
        }

        // runtime chip state. refused by name
        // (false + error) when the id is not a
        // status-chip this active generation
        // declared -- never silently dropped.
        public bool SetChip(string moduleId,
            int generation, string surfaceId,
            string? label, string tooltip,
            out string error)
        {
            error = "";
            lock (_gate)
            {
                var decl = ActiveDeclLocked(moduleId,
                    generation);
                var surface = decl?.Surfaces
                    .FirstOrDefault(s => string.Equals(
                        s.Id, surfaceId,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (surface == null ||
                    surface.Kind !=
                        SurfaceKinds.StatusChip)
                {
                    error = "status chip '" + surfaceId +
                        "' refused: " + moduleId +
                        " gen " + generation +
                        " declares no such " +
                        "status-chip surface";
                    return false;
                }
                // change-only publish: state feeds
                // re-set the same chip every poll;
                // rebuilding chip chrome under the
                // cursor is churn (tray badge rule)
                if (decl!.Chips.TryGetValue(
                        surface.Id, out var existing) &&
                    existing.Label == label &&
                    existing.Tooltip == (tooltip ?? ""))
                    return true;
                decl.Chips[surface.Id] =
                    (label, tooltip ?? "");
            }
            Publish();
            return true;
        }

        // module-pushed badge count for its own
        // badge-claiming tray item.
        public bool SetBadge(string moduleId,
            int generation, string surfaceId,
            int count, out string error)
        {
            error = "";
            lock (_gate)
            {
                var decl = ActiveDeclLocked(moduleId,
                    generation);
                var surface = decl?.Surfaces
                    .FirstOrDefault(s => string.Equals(
                        s.Id, surfaceId,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (surface == null ||
                    surface.Kind !=
                        SurfaceKinds.TrayItem ||
                    !surface.ClaimsBadge)
                {
                    error = "surface badge '" +
                        surfaceId + "' refused: " +
                        moduleId + " gen " + generation +
                        " declares no such " +
                        "badge-claiming tray item";
                    return false;
                }
                if (decl!.Badges.TryGetValue(
                        surface.Id, out var existing) &&
                    existing == Math.Max(0, count))
                    return true;
                decl.Badges[surface.Id] =
                    Math.Max(0, count);
            }
            Publish();
            return true;
        }

        // shell-counted badge value, applied to
        // whichever surface currently holds the
        // claim (approvals count source stays the
        // shell daemon poll).
        public void SetShellBadgeCount(int count)
        {
            lock (_gate)
            {
                if (_shellBadgeCount == count) return;
                _shellBadgeCount = Math.Max(0, count);
            }
            Publish();
        }

        // the snapshot the shell renders: shell +
        // active generations only, ordered by
        // priority, ties by module id then surface
        // id -- never load order.
        public SurfaceSnapshot Snapshot()
        {
            lock (_gate)
            {
                var entries = new List<
                    SurfaceSnapshotEntry>();
                foreach (var decl in _decls)
                {
                    bool live = decl.Generation == 0 ||
                        (_active.TryGetValue(
                             decl.ModuleId,
                             out var active) &&
                         active == decl.Generation);
                    if (!live) continue;
                    foreach (var s in decl.Surfaces)
                    {
                        var entry =
                            new SurfaceSnapshotEntry
                            {
                                ModuleId =
                                    decl.ModuleId,
                                Generation =
                                    decl.Generation,
                                Surface = s,
                            };
                        if (decl.Chips.TryGetValue(
                                s.Id, out var chip))
                        {
                            entry.ChipLabel =
                                chip.Label;
                            entry.ChipTooltip =
                                chip.Tooltip;
                        }
                        entries.Add(entry);
                    }
                }
                static int Compare(
                    SurfaceSnapshotEntry a,
                    SurfaceSnapshotEntry b)
                {
                    int byPriority = a.Surface.Priority
                        .CompareTo(b.Surface.Priority);
                    if (byPriority != 0)
                        return byPriority;
                    int byModule = string.Compare(
                        a.ModuleId, b.ModuleId,
                        StringComparison
                            .OrdinalIgnoreCase);
                    if (byModule != 0) return byModule;
                    return string.Compare(
                        a.Surface.Id, b.Surface.Id,
                        StringComparison
                            .OrdinalIgnoreCase);
                }
                var chips = entries
                    .Where(e => e.Surface.Kind ==
                        SurfaceKinds.StatusChip &&
                        e.ChipLabel != null)
                    .ToList();
                chips.Sort(Compare);
                var tray = entries
                    .Where(e => e.Surface.Kind ==
                        SurfaceKinds.TrayItem)
                    .ToList();
                tray.Sort(Compare);
                // exactly one badge claim holds: the
                // highest-priority claimant (lowest
                // priority number wins the claim;
                // ties by module/surface id)
                var claim = tray
                    .Where(e => e.Surface.ClaimsBadge)
                    .FirstOrDefault();
                int count = 0;
                if (claim != null)
                {
                    var decl = _decls.First(d =>
                        d.Generation ==
                            claim.Generation &&
                        string.Equals(d.ModuleId,
                            claim.ModuleId,
                            StringComparison
                                .OrdinalIgnoreCase));
                    count = decl.Badges.TryGetValue(
                            claim.Surface.Id,
                            out var pushed)
                        ? pushed
                        : _shellBadgeCount;
                }
                return new SurfaceSnapshot
                {
                    Chips = chips,
                    TrayItems = tray,
                    BadgeClaim = claim,
                    BadgeCount = count,
                };
            }
        }

        // declared surface ids of one generation
        // (diagnostics), empty when unknown.
        public List<string> SurfaceIdsFor(
            string moduleId, int generation)
        {
            lock (_gate)
                return _decls
                    .Where(d =>
                        d.Generation == generation &&
                        string.Equals(d.ModuleId,
                            moduleId,
                            StringComparison
                                .OrdinalIgnoreCase))
                    .SelectMany(d => d.Surfaces)
                    .Select(s => s.Id)
                    .ToList();
        }
    }
}
