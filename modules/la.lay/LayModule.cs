using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaLay
{
    // la.lay entry (oz dec 25 2026 spec,
    // docs/la-lay.md): generalized overlay layer
    // hosting tenant elements over borderless
    // games. this generation is the host-contract
    // slice: it subscribes to the shell-aggregated
    // overlay element snapshot (contract v17),
    // tracks tenant membership across swaps, and
    // declares lay.toggle / lay.next-tenant /
    // lay.prev-tenant (generated lay.<tenant>
    // summon commands come from the snapshot,
    // shell-composed). the overlay window itself
    // (summon/dismiss, tenant tabs, focus handoff,
    // geometry persistence) is the la.lay lane's
    // build on this contract; until it lands,
    // dispatch names that plainly instead of
    // silently doing nothing -- the chord, palette
    // rows, and tenant commands are real, the pane
    // is not yet.
    //
    // swap: snapshot carries last tenant; draining
    // drops the subscription only -- tenants and
    // their surfaces are untouched by la.lay
    // draining (contract). fallback: bundled
    // artifact + host last-good; module absent =
    // named dispatch failure, declared commands
    // survive. own channel/version 0.1 epoch.
    public sealed class LayModule : ICasuModule
    {
        public string Id => "la.lay";
        public string Version =>
            typeof(LayModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: la.lay speaks v17;
        // a shell contract bump must not silently
        // re-version it
        public int ContractVersion => 17;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = LayCommands.All
            .Select(c =>
                new ModuleCommandDescriptor
                {
                    Id = c.Id,
                    Module = c.Module,
                    Title = c.Title,
                    Description = c.Description,
                    Action = c.Action,
                    Keywords = c.Keywords,
                }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            OptionsRegistry.All
                .Where(o => o.Section == "lay")
                .Select(o =>
                    new ModuleSettingsRowDescriptor
                    {
                        Section = o.Section,
                        Key = o.Key,
                        Label = o.Label,
                        Group = o.Group,
                        Kind = o.Kind.ToString()
                            .ToLowerInvariant(),
                        Default = o.Default,
                        Help = o.Help,
                        Min = o.Min,
                        Max = o.Max,
                        Step = o.Step,
                        Choices = o.Choices,
                    }).ToList();

        private IModuleHostContext? _host;
        private IDisposable? _subscription;
        private bool _drained;
        private IReadOnlyList<OverlayElementSnapshot>
            _elements =
            Array.Empty<OverlayElementSnapshot>();
        private string _lastTenant = "";

        // test seams
        internal IReadOnlyList<OverlayElementSnapshot>
            Elements => _elements;
        internal string LastTenant => _lastTenant;

        public void Initialize(
            IModuleHostContext host)
        {
            _host = host;
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _elements = _host.GetOverlayElements();
            _subscription =
                _host.SubscribeOverlayElements(
                    OnElementsChanged);
            _host.Log("la.lay active: " +
                _elements.Count +
                " overlay element(s) [" +
                string.Join(", ", _elements.Select(
                    e => e.Element.Id + " (" +
                        e.TenantModuleId + " gen " +
                        e.Generation + ")")) + "]");
        }

        // snapshot membership changed (tenant
        // cutover/drain/rollback). may fire on the
        // swap-driving thread; tracking membership
        // is lock-free data swap, the overlay
        // window build marshals surface work to the
        // ui thread from here.
        private void OnElementsChanged(
            IReadOnlyList<OverlayElementSnapshot>
                snapshot)
        {
            _elements = snapshot;
            _host?.Log("la.lay elements: " +
                snapshot.Count + " [" +
                string.Join(", ", snapshot.Select(
                    e => e.Element.Id)) + "]");
        }

        public void OnConfigChanged() { }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.lay generation not active");
            if (LayCommands.TryParseTenantAction(
                    action, out var tenant))
            {
                if (!_elements.Any(e => string.Equals(
                        e.TenantModuleId, tenant,
                        StringComparison
                            .OrdinalIgnoreCase)))
                    throw new InvalidOperationException(
                        "la.lay tenant " + tenant +
                        " has no registered overlay " +
                        "element (module down or not " +
                        "yet a tenant)");
                _lastTenant = tenant;
                throw new InvalidOperationException(
                    "la.lay overlay window not built " +
                    "yet (host contract slice); " +
                    tenant + " element registered " +
                    "and tracked");
            }
            switch (action)
            {
                case "lay-toggle":
                case "lay-next-tenant":
                case "lay-prev-tenant":
                    throw new InvalidOperationException(
                        "la.lay overlay window not " +
                        "built yet (host contract " +
                        "slice); " + _elements.Count +
                        " tenant element(s) tracked");
                default:
                    throw new InvalidOperationException(
                        "unknown la.lay action " +
                        action);
            }
        }

        public string? CaptureSnapshot() =>
            _lastTenant == ""
                ? null
                : "{\"last_tenant\":\"" +
                  _lastTenant + "\"}";

        public void RestoreSnapshot(
            string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(
                    snapshotJson))
                return;
            try
            {
                var obj = System.Text.Json.Nodes
                    .JsonNode.Parse(snapshotJson)
                    as System.Text.Json.Nodes
                        .JsonObject;
                _lastTenant = obj?["last_tenant"]
                    ?.GetValue<string>() ?? "";
            }
            catch
            {
                _lastTenant = "";
                _host?.Log("la.lay snapshot " +
                    "unreadable; fresh start");
            }
        }

        public void Drain()
        {
            _drained = true;
            // subscription only: tenants untouched
            _subscription?.Dispose();
            _subscription = null;
        }

        public void Dispose() => Drain();
    }
}
