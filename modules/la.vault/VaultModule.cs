using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaVault
{
    // la.vault entry (oz dec 31 2026, spec
    // vault-fill-deck-dialog): notification-only
    // surface for vault fill prompts. the prompt is
    // agent-owned (local-agent helper owns plaintext
    // input + sealing); this module renders metadata,
    // consequence, and prompt age, toasts on arrival,
    // and offers open/focus agent prompt + dismiss.
    // no input fields, no ciphertext, no token, no
    // key -- those types do not exist here.
    //
    // feed: contract v24 SubscribeVaultPrompts (daemon
    // vault_prompts status readout; ingress is the
    // relay fan-out __vault_fill_prompt and, once the
    // check-in loop wires, signed check-in items
    // verified daemon-side). auth/identity degradation
    // arrives as a named string and renders in the
    // dialog; the shell never dies for it.
    //
    // commands: vault.open (action vault-open) and
    // toast-click vault-open:<id>. swap: snapshot
    // carries open state + toasted surface seqs, so a
    // generation swap never re-toasts a waiting
    // prompt. own channel module-la.vault / 0.1 epoch.
    public sealed class VaultModule : ICasuModule
    {
        public string Id => "la.vault";
        public string Version =>
            typeof(VaultModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: v24 is the vault feed
        // seam; floor 24 refuses this generation on a
        // pre-v24 shell by name instead of loading
        // deaf.
        public int ContractVersion => 24;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = VaultCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                LegacyId =
                    c.Id.StartsWith("hub.") ||
                    c.Id.StartsWith("player."),
            }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = new[]
        {
            new ModuleSettingsRowDescriptor
            {
                Section = "vault",
                Key = "identity_pubkey_spki_b64",
                Label =
                    "vault identity public key (spki b64)",
                Group = "vault",
                Kind = "text",
                Default = "",
                Help = "pinned vault identity signed " +
                    "check-in prompts verify against; " +
                    "empty = signed door closed " +
                    "(fan-out notification only). " +
                    "public key, not a secret.",
            },
        };

        private IModuleHostContext? _host;
        private VaultWindow? _window;
        private IDisposable? _windowHandle;
        private IDisposable? _feedSub;
        private bool _drained;
        private bool _restoreOpen;
        private List<VaultPromptNotice> _prompts =
            new List<VaultPromptNotice>();
        private string _degraded = "";
        private readonly Dictionary<string, int>
            _toastedSeq = new Dictionary<string, int>();

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            _feedSub = host.SubscribeVaultPrompts(OnFeed);
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _host.Log("la.vault notification active" +
                (_degraded != ""
                    ? " (degraded: " + _degraded + ")"
                    : ""));
            if (_restoreOpen)
            {
                _restoreOpen = false;
                Open("");
            }
        }

        public void OnConfigChanged() { }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.vault generation not active");
            if (action == "vault-open")
            {
                if (_window != null &&
                    _window.IsVisible)
                    _window.Hide();
                else
                    Open("");
                return null;
            }
            if (action.StartsWith("vault-open:",
                    StringComparison.Ordinal))
            {
                Open(action.Substring(
                    "vault-open:".Length));
                return null;
            }
            throw new InvalidOperationException(
                "unknown la.vault action " + action);
        }

        private void OnFeed(
            IReadOnlyList<object> prompts, string degraded)
        {
            if (_host == null || _drained) return;
            var next = prompts
                .OfType<VaultPromptNotice>().ToList();
            _degraded = degraded ?? "";
            var now = DateTimeOffset.Now;
            var liveIds = new HashSet<string>(
                next.Select(p => p.Id));
            foreach (var old in _prompts)
            {
                if (!liveIds.Contains(old.Id))
                {
                    // filled/cancelled/expired elsewhere:
                    // toast + dialog close by name.
                    _host.DismissApprovalToasts(
                        "vault:" + old.Id);
                    _host.Log("vault prompt closed: " +
                        old.DisplayTitle + " (" + old.Id +
                        ")");
                    _toastedSeq.Remove(old.Id);
                }
            }
            foreach (var p in next)
            {
                var seen = _toastedSeq.TryGetValue(
                    p.Id, out var seq) ? seq : 0;
                if (p.SurfaceSeq > seen && !p.Dismissed)
                {
                    _toastedSeq[p.Id] = p.SurfaceSeq;
                    _host.Log("vault fill prompt pending: " +
                        p.DisplayTitle + " (" + p.Id +
                        ", source " + p.Source + ")");
                    // proposal kind = persistent dwell,
                    // never evicted; route vault:<id>
                    // clicks back into this dialog.
                    _host.ShowApprovalToast(
                        VaultPrompt.ToastTitle(p),
                        VaultPrompt.ToastBody(p, now),
                        "vault:" + p.Id, "proposal");
                }
                else if (p.SurfaceSeq > seen)
                {
                    _toastedSeq[p.Id] = p.SurfaceSeq;
                }
            }
            _prompts = next;
            _window?.Refresh(_prompts, _degraded);
        }

        private void Open(string selectId)
        {
            if (_host == null || _drained) return;
            if (_window == null)
            {
                _window = new VaultWindow(_host);
                _windowHandle = _host.RegisterWindow(
                    _window,
                    new ModuleWindowDescriptor
                    {
                        Key = "vault",
                        Title = "la.vault",
                        DefaultPinned = false,
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
                _window.Closed += (_, _) =>
                {
                    _window = null;
                    _windowHandle?.Dispose();
                    _windowHandle = null;
                };
            }
            _window.Refresh(_prompts, _degraded, selectId);
            _window.Show();
            _host.BringWindowToFront(_window, "vault");
        }

        public string? CaptureSnapshot()
        {
            var toasted = new JsonObject();
            foreach (var kv in _toastedSeq)
                toasted[kv.Key] = kv.Value;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = _window != null &&
                    _window.IsVisible,
                ["toasted"] = toasted,
            };
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0) != 1)
                    return;
                _restoreOpen =
                    obj["open"]?.GetValue<bool>() ?? false;
                if (obj["toasted"] is JsonObject toasted)
                    foreach (var kv in toasted)
                        _toastedSeq[kv.Key] =
                            kv.Value?.GetValue<int>() ?? 0;
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.vault snapshot restore", ex);
            }
        }

        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            _feedSub?.Dispose();
            _feedSub = null;
            _window?.Close();
            _window = null;
            _windowHandle?.Dispose();
            _windowHandle = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
