using System;
using System.Collections.Generic;
using System.Linq;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // shell aggregation of overlay element
    // registrations (contract v17, oz dec 25 2026
    // la.lay spec): tenants register during
    // Initialize, the registry keys every
    // registration by (tenant module id, generation)
    // and the snapshot lent to la.lay carries only
    // ACTIVE generations. that split is what makes
    // hot-swap safe: a candidate generation
    // registers beside the running one during
    // Initialize without displacing it, the snapshot
    // flips at cutover (before the old generation
    // drains and before the new one activates), and
    // an initialize/activate failure drops the
    // candidate's registrations with the running
    // tenant untouched. la.lay therefore never holds
    // a surface from a drained generation, and its
    // own drain removes only its subscription --
    // tenants and their other surfaces are untouched.
    //
    // pure logic, no wpf: surfaces cross as object
    // inside the descriptor factory, exactly like
    // module windows. thread-safe; callbacks
    // (snapshot subscribers, element OnDrain) fire
    // outside the registry lock.
    public sealed class OverlayElementRegistry
    {
        private sealed class Registration
        {
            public string TenantModuleId = "";
            public int Generation;
            public OverlayElementDescriptor Element =
                new OverlayElementDescriptor();
            public bool Removed;
        }

        private sealed class Handle :
            IOverlayElementHandle
        {
            private readonly OverlayElementRegistry
                _owner;
            private readonly Registration _reg;
            public Handle(
                OverlayElementRegistry owner,
                Registration reg)
            {
                _owner = owner;
                _reg = reg;
            }
            public string Id => _reg.Element.Id;
            public void Dispose() =>
                _owner.Unregister(_reg);
        }

        private sealed class Subscription : IDisposable
        {
            private readonly OverlayElementRegistry
                _owner;
            private readonly Action<IReadOnlyList<
                OverlayElementSnapshot>> _callback;
            public Subscription(
                OverlayElementRegistry owner,
                Action<IReadOnlyList<
                    OverlayElementSnapshot>> callback)
            {
                _owner = owner;
                _callback = callback;
            }
            public void Dispose() =>
                _owner.Unsubscribe(_callback);
        }

        private static readonly HashSet<string> Anchors =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "center", "top-left", "top-center",
                "top-right", "center-left",
                "center-right", "bottom-left",
                "bottom-center", "bottom-right",
            };

        private readonly object _gate = new object();
        private readonly List<Registration> _regs =
            new List<Registration>();
        private readonly List<Action<IReadOnlyList<
            OverlayElementSnapshot>>> _subscribers =
            new List<Action<IReadOnlyList<
                OverlayElementSnapshot>>>();
        private readonly Action<string> _log;
        // last published snapshot membership, so
        // subscribers fire only on real change
        // (tenant cutover/drain), never on a staged
        // candidate registering beside the running
        // generation.
        private string _publishedSignature = "";

        public OverlayElementRegistry(
            Action<string>? log = null) =>
            _log = log ?? (_ => { });

        // validate + register one element for a
        // generation. throws ArgumentException naming
        // the refusal: Initialize fails by name and
        // the running generation keeps serving, the
        // same honesty shape as a bad command
        // registration. la.lay is the host, not a
        // tenant -- its registrations are refused so
        // the overlay never hosts itself.
        public IOverlayElementHandle Register(
            string tenantModuleId, int generation,
            OverlayElementDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentException(
                    "overlay element descriptor is null");
            if (string.Equals(tenantModuleId,
                    "la.lay",
                    StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "la.lay is the overlay host, not " +
                    "a tenant: it cannot register " +
                    "overlay elements");
            var id = (descriptor.Id ?? "").Trim();
            var prefix = OverlayTenantCommands.TenantShort(
                tenantModuleId) + ".";
            if (!id.StartsWith(prefix,
                    StringComparison.OrdinalIgnoreCase) ||
                id.Length <= prefix.Length)
                throw new ArgumentException(
                    "overlay element id '" + id +
                    "' must start with '" + prefix +
                    "' (tenant " + tenantModuleId +
                    " registers only its own prefix)");
            if (string.IsNullOrWhiteSpace(
                    descriptor.Title))
                throw new ArgumentException(
                    "overlay element " + id +
                    " needs a title");
            if (descriptor.CreateSurface == null)
                throw new ArgumentException(
                    "overlay element " + id +
                    " needs a surface factory");
            if (!FinitePositive(
                    descriptor.PreferredWidth) ||
                !FinitePositive(
                    descriptor.PreferredHeight))
                throw new ArgumentException(
                    "overlay element " + id +
                    " preferred size must be " +
                    "positive (got " +
                    descriptor.PreferredWidth + "x" +
                    descriptor.PreferredHeight + ")");
            var anchor = (descriptor.Anchor ?? "")
                .Trim().ToLowerInvariant();
            if (anchor == "") anchor = "center";
            if (!Anchors.Contains(anchor))
                throw new ArgumentException(
                    "overlay element " + id +
                    " anchor '" + descriptor.Anchor +
                    "' unknown (center, top-left, " +
                    "top-center, top-right, " +
                    "center-left, center-right, " +
                    "bottom-left, bottom-center, " +
                    "bottom-right)");
            lock (_gate)
            {
                foreach (var existing in _regs)
                    if (!existing.Removed &&
                        existing.Generation ==
                            generation &&
                        string.Equals(
                            existing.TenantModuleId,
                            tenantModuleId,
                            StringComparison
                                .OrdinalIgnoreCase) &&
                        string.Equals(
                            existing.Element.Id, id,
                            StringComparison
                                .OrdinalIgnoreCase))
                        throw new ArgumentException(
                            "overlay element " + id +
                            " already registered by " +
                            tenantModuleId + " gen " +
                            generation);
                // normalize the stored copy: tenant
                // identity is shell-stamped at
                // snapshot time, never read off the
                // descriptor.
                descriptor.Id = id;
                descriptor.Anchor = anchor;
                var reg = new Registration
                {
                    TenantModuleId = tenantModuleId,
                    Generation = generation,
                    Element = descriptor,
                };
                _regs.Add(reg);
                return new Handle(this, reg);
            }
        }

        private static bool FinitePositive(double v) =>
            v > 0 && !double.IsNaN(v) &&
            !double.IsInfinity(v);

        private void Unregister(Registration reg)
        {
            lock (_gate)
            {
                if (reg.Removed) return;
                reg.Removed = true;
                _regs.Remove(reg);
            }
        }

        // drop every registration of one generation
        // (drain/dispose), firing each element's
        // OnDrain first so the tenant stops rendering
        // into overlay surfaces. idempotent: handle
        // dispose + generation drain race safely.
        // returns how many elements were dropped.
        public int UnregisterGeneration(
            string tenantModuleId, int generation)
        {
            List<Registration> dropped;
            lock (_gate)
            {
                dropped = _regs.Where(r =>
                    !r.Removed &&
                    r.Generation == generation &&
                    string.Equals(r.TenantModuleId,
                        tenantModuleId,
                        StringComparison
                            .OrdinalIgnoreCase))
                    .ToList();
                foreach (var reg in dropped)
                {
                    reg.Removed = true;
                    _regs.Remove(reg);
                }
            }
            foreach (var reg in dropped)
            {
                try { reg.Element.OnDrain?.Invoke(); }
                catch (Exception ex)
                {
                    _log("overlay element " +
                        reg.Element.Id + " (" +
                        tenantModuleId + " gen " +
                        generation + ") OnDrain " +
                        "failed: " + ex.Message +
                        " (drain continues)");
                }
            }
            return dropped.Count;
        }

        // the snapshot lent to la.lay: registrations
        // whose generation is the tenant's active
        // generation, in tenant/registration order.
        // staged candidates and drained generations
        // are excluded by construction.
        public List<OverlayElementSnapshot> Snapshot(
            IReadOnlyDictionary<string, int>
                activeGenerations)
        {
            lock (_gate)
            {
                return _regs
                    .Where(r => !r.Removed &&
                        activeGenerations.TryGetValue(
                            r.TenantModuleId,
                            out var active) &&
                        active == r.Generation)
                    .OrderBy(r => r.TenantModuleId,
                        StringComparer
                            .OrdinalIgnoreCase)
                    .Select(r =>
                        new OverlayElementSnapshot
                        {
                            TenantModuleId =
                                r.TenantModuleId,
                            Generation = r.Generation,
                            Element = r.Element,
                        })
                    .ToList();
            }
        }

        public IDisposable Subscribe(
            Action<IReadOnlyList<
                OverlayElementSnapshot>> onChanged)
        {
            lock (_gate) _subscribers.Add(onChanged);
            return new Subscription(this, onChanged);
        }

        private void Unsubscribe(
            Action<IReadOnlyList<
                OverlayElementSnapshot>> callback)
        {
            lock (_gate)
                _subscribers.Remove(callback);
        }

        // publish the current snapshot to subscribers
        // when its membership changed since the last
        // publish. the host calls this at cutover,
        // activate-failure rollback, and drain --
        // the moments the active-generation set
        // moves. subscriber failures are logged by
        // name and never break the swap.
        public void PublishIfChanged(
            IReadOnlyDictionary<string, int>
                activeGenerations)
        {
            var snapshot = Snapshot(activeGenerations);
            var signature = string.Join(";",
                snapshot.Select(e =>
                    e.TenantModuleId + "@" +
                    e.Generation + ":" +
                    e.Element.Id));
            List<Action<IReadOnlyList<
                OverlayElementSnapshot>>> subscribers;
            lock (_gate)
            {
                if (signature == _publishedSignature)
                    return;
                _publishedSignature = signature;
                subscribers = _subscribers.ToList();
            }
            foreach (var subscriber in subscribers)
            {
                try { subscriber(snapshot); }
                catch (Exception ex)
                {
                    _log("overlay element subscriber " +
                        "failed: " + ex.Message +
                        " (swap continues)");
                }
            }
        }
    }
}
