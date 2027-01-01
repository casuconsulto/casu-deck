using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaThemes
{
    // channel proof (dec 21 2026): comment-only
    // module change; ci must publish the
    // la.themes channel snapshot-free. also the
    // retry vehicle: snapshot 407 install left
    // la.themes feed-staged/failed on device
    // (old v12 shell refused contract 13 swap,
    // marker kept; new shell boot did not take
    // it), channel swap into running v13 shell
    // is the recovery path under test.
    //
    // la.themes entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 23:55 cst
    // process themes, sequence after la.search).
    // naming: la.* module namespace + the
    // surface's own vocabulary -- hub.theme,
    // [ui] theme/palette, picker all say themes.
    //
    // cross-cutting split (contract v13; domain
    // moved in-module step 6, contract v25): the
    // module owns catalogue interpretation
    // (ThemeCatalogue/ThemeMaterial/ThemeTokens
    // + embedded generated definitions here,
    // drift gate deploy/sync-themes.py), its
    // six [ui] keys as a partial claim, the
    // picker window, hub.theme +
    // hub.theme.set.<id> commands, material
    // (texture tile + ambient drift +
    // theme-enter), palette memory, and
    // font-chain decisions. the shell lends the
    // Application brush dictionary mutation +
    // texture slot (every window consumes those
    // brushes; Theme.xaml defaults are the
    // ground), open-window enumeration,
    // bundled-font application, the options
    // manual font pick, ini, and the pet/
    // options notification. site preference
    // sync is the named not-yet it already was:
    // cookie shape in core ThemePreference, no
    // transport exists to lend.
    //
    // activate applies the configured (or
    // snapshot-carried) theme silently -- boot
    // and generation swap re-skin without toast,
    // persist, enter animation, or clearing a
    // manual font pick; a pick (picker/palette/
    // options/ini edit) persists + toasts +
    // plays theme-enter, compiled-in parity.
    // snapshot handoff: picker open/pinned/
    // geometry + current theme/palette. no
    // restart restore: the picker is a transient
    // surface (la.palette precedent), and the
    // theme itself persists in ini [ui], which
    // activate re-applies. fallback: bundled
    // artifact + host last-good; module absent =
    // named dispatch failure on hub.theme/
    // theme-set/options combo+picker/ini edit,
    // current brushes keep rendering -- never an
    // unstyled deck. themes owner themes, hub.*
    // ids preserved. own channel/version 0.1
    // epoch.
    public sealed class ThemesModule : ICasuModule
    {
        public string Id => "la.themes";
        public string Version =>
            typeof(ThemesModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: a shell contract
        // bump must not silently re-version it.
        // v25: catalogue/material domain +
        // partial [ui] claim in-module
        // (core-extraction step 6); floor 25
        // refuses pre-move generations (core
        // ThemeCatalogue references) by name
        public int ContractVersion => 25;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = ThemesCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                    // legacy hub./player. spelling,
                    // declared explicitly (v21)
                    LegacyId =
                        c.Id.StartsWith("hub.") ||
                        c.Id.StartsWith("player."),
            }).ToList();

        // [ui] theme keys claimed by name inside
        // the shared section (contract v25
        // partial claim); rows declared in-module
        // (ThemesSettings), static registry holds
        // no theme rows.
        public IReadOnlyList<
            ModuleConfigSectionDescriptor>
            ConfigSections => ThemesSettings.Sections;

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows => ThemesSettings.Rows;

        private IModuleHostContext? _host;
        private ThemePickerWindow? _picker;
        private IDisposable? _pickerHandle;
        private IDisposable? _petWeightsWant;
        private IDisposable? _catalogueProvide;
        private bool _drained;
        private bool _activated;
        private readonly ThemeMaterialRenderer
            _material = new ThemeMaterialRenderer();

        internal string CurrentId { get; private set; }
            = "hub";
        internal string CurrentPalette
            { get; private set; } = "";

        // snapshot handoff state
        private bool _restoreOpen;
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;
        private string? _restoreTheme;
        private string? _restorePalette;

        public void Initialize(
            IModuleHostContext host)
        {
            _host = host;
            // the pet tab's action-probability editor
            // reads la.pet's act registry through the
            // broker (core-extraction step 2): want,
            // degrade -- pet down renders the editor's
            // unavailable state, ini rows still edit.
            _petWeightsWant = host.Broker.Consume(
                PetCapabilities.WantActionWeights(
                    null));
            // themes.catalogue provider (step 6):
            // shell options/accent/fonts + la.pet
            // palette feature reach the catalogue
            // through the broker, never a reference
            _catalogueProvide =
                ThemesBrokerProvider.Register(
                    host.Broker);
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _activated = true;
            // apply failure must not fail the load:
            // dec 21 2026 first install on device
            // left la.themes failed/feed-staged with
            // no fallback tree; a generation that
            // is up can be retried from the picker/
            // palette/ini paths and names its error,
            // a dead generation cannot. current
            // brushes keep rendering either way --
            // never an unstyled deck, never a dead
            // module for a re-skin error.
            try
            {
                var cfg = _host.GetThemesConfig();
                var resolved = ResolveOwn();
                // snapshot theme wins over ini: a
                // swap mid-session keeps exactly
                // what was rendering, even if ini
                // moved under the old generation
                ApplyCore(
                    _restoreTheme ?? resolved.Theme,
                    _restorePalette ??
                        resolved.Palette,
                    cfg, resolved, clearManual: false);
                _host.NotifyThemeApplied(CurrentId,
                    CurrentPalette);
                // applied log line dec 21 2026 (snapshot publish, structure tokens): success is a log line, not just
                // absence of the failure toast:
                // diagnostics must be able to prove
                // an activate apply landed (dec 21
                // 2026 frozen-halftone failure was
                // invisible in capped log tails)
                _host.Log("la.themes applied: " +
                    CurrentId +
                    (CurrentPalette != ""
                        ? "/" + CurrentPalette : "") +
                    " (activate)");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.themes activate apply", ex);
                if (!_drained)
                    _host.ShowError(
                        "la.themes apply failed: " +
                        ex.Message +
                        " (current theme keeps " +
                        "rendering)");
            }
            if (_restoreOpen)
            {
                _restoreOpen = false;
                try { OpenPicker(restore: true); }
                catch (Exception ex)
                {
                    _host.LogError(
                        "la.themes picker restore",
                        ex);
                }
            }
        }

        // RefreshFromConfig parity: an options
        // save re-applies fonts for the current
        // theme (manual/font_lock/emphasis may
        // have moved); theme/palette/accent/motion
        // live-apply through their own paths
        // (picker/palette/options combo/ini
        // watcher), exactly as compiled-in.
        public void OnConfigChanged()
        {
            if (_host == null || _drained ||
                !_activated)
                return;
            try
            {
                ApplyFonts(_host.GetThemesConfig(),
                    ResolveOwn());
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.themes config fonts", ex);
            }
        }

        public string? ExecuteCommand(
            string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.themes generation not active");
            if (action == "theme-picker")
            {
                OpenPicker(restore: false);
                return null;
            }
            // pet.settings / pet context menu (oz dec
            // 21 2026): theme window, pet tab.
            if (action == "theme-picker-pet")
            {
                OpenPicker(restore: false,
                    focusPet: true);
                return null;
            }
            if (action.StartsWith("theme-set:",
                    StringComparison.Ordinal))
            {
                var themeId = action.Substring(
                    "theme-set:".Length);
                _ = GuardPickAsync(themeId, null);
                return null;
            }
            // internal routing from the shell ini
            // watcher: external [ui] theme/palette/
            // font_lock/motion edit re-applies the
            // configured theme as a pick
            // (compiled-in ApplyThemeAsync parity)
            if (action == "themes-apply-ini")
            {
                var resolved = ResolveOwn();
                _ = GuardPickAsync(resolved.Theme,
                    resolved.Palette);
                return null;
            }
            throw new InvalidOperationException(
                "unknown la.themes action " + action);
        }

        private async Task GuardPickAsync(
            string themeId, string? paletteId)
        {
            try
            {
                await ApplyPickAsync(themeId,
                    paletteId);
            }
            catch (Exception ex)
            {
                _host?.LogError("la.themes apply " +
                    themeId, ex);
                if (!_drained)
                    _host?.ShowError("theme " +
                        themeId + " failed: " +
                        ex.Message);
            }
        }

        // paletteId null = restore the theme's
        // remembered palette (cookie shape); "" =
        // explicit none, recorded as cleared.
        internal async Task ApplyPickAsync(
            string themeId, string? paletteId)
        {
            if (_host == null || _drained) return;
            var cfg = _host.GetThemesConfig();
            var resolved = ResolveOwn();
            var pref = new ThemePreference
            {
                Palettes = ThemePreference
                    .DecodePalettes(
                        resolved.Palettes),
            };
            var effectivePalette = paletteId ??
                pref.PaletteFor(themeId.Trim()
                    .ToLowerInvariant());
            var theme = ApplyCore(themeId,
                effectivePalette, cfg, resolved,
                clearManual: true);
            pref.RecordPick(theme.Id, CurrentPalette,
                DateTimeOffset.UtcNow);
            foreach (var window in OpenWindows())
                _material.PlayEnter(window, theme);
            await _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "ui",
                    Key = "theme",
                    Value = theme.Id,
                },
                new ModuleIniWrite
                {
                    Section = "ui",
                    Key = "palette",
                    Value = CurrentPalette,
                },
                new ModuleIniWrite
                {
                    Section = "ui",
                    Key = "palettes",
                    Value = ThemePreference
                        .EncodePalettes(pref.Palettes),
                },
            });
            // pet re-palettes live off the ini
            // change (shell notification)
            _host.NotifyThemeApplied(theme.Id,
                CurrentPalette);
            _host.Log("la.themes applied: " +
                theme.Id +
                (CurrentPalette != ""
                    ? "/" + CurrentPalette : "") +
                " (pick)");
            _host.ShowInfo("theme: " +
                theme.Name.ToLowerInvariant() +
                (CurrentPalette != ""
                    ? " / " + CurrentPalette : ""));
        }

        // live apply: token map -> shell brush
        // mutation, accent override wins over the
        // theme positive token when set, texture
        // material + fonts follow. returns the
        // resolved theme (unknown id = hub
        // default, compiled-in parity).
        private ThemeDef ApplyCore(string? themeId,
            string? paletteId,
            ThemesConfigSnapshot cfg,
            ThemesSettings.Resolved resolved,
            bool clearManual)
        {
            var theme = ThemeCatalogue.Find(themeId)
                ?? ThemeCatalogue.Default;
            var colors = theme.EffectiveColors(
                paletteId);
            var map = ThemeCatalogue.BrushMap(colors);
            string? accent = ThemeTokens
                .TryNormalizeAccent(resolved.Accent,
                    out var normalized)
                ? normalized : null;
            _host!.ApplyThemeBrushes(map, accent,
                colors.TryGetValue("tint",
                    out var tint) ? tint : "#2e4a38");
            _host.ApplyThemeStructure(
                theme.RadiusCardPx,
                theme.RadiusControlPx,
                theme.RadiusSheetPx,
                theme.BorderWidthPx);
            _material.ApplyTexture(theme,
                resolved.Motion,
                brush => _host.SetThemeTextureBrush(
                    brush));
            CurrentId = theme.Id;
            CurrentPalette = theme.Palettes.Exists(
                p => p.Id == paletteId)
                ? paletteId! : "";
            if (clearManual)
                _host.ClearManualFontChain();
            ApplyFonts(cfg, resolved);
            foreach (var window in OpenWindows())
            {
                try
                {
                    ThemeMaterialRenderer
                        .AttachTexture(window);
                }
                catch
                {
                    // one window must not block
                    // the re-skin
                }
            }
            return theme;
        }

        // body font: manual local pick, else
        // font_lock chain, else theme preferred
        // bundled face.
        private void ApplyFonts(
            ThemesConfigSnapshot cfg,
            ThemesSettings.Resolved resolved)
        {
            if (_host == null || _drained) return;
            var theme = ThemeCatalogue.Find(CurrentId)
                ?? ThemeCatalogue.Default;
            var body = _host.ManualFontChain ??
                ThemeMaterial.BodyFontChain(theme,
                    resolved.FontLock, cfg.UiFont);
            _host.ApplyThemeFonts(body,
                cfg.UiFontEmphasis);
        }

        private List<Window> OpenWindows()
        {
            var windows = new List<Window>();
            if (_host == null) return windows;
            foreach (var obj in _host.GetOpenWindows())
                if (obj is Window window)
                    windows.Add(window);
            return windows;
        }

        // own [ui] keys resolved in-module from
        // raw ini (partial claim, step 6); shell
        // facts ride the snapshot.
        private ThemesSettings.Resolved ResolveOwn() =>
            ThemesSettings.Resolve(key =>
                _host?.GetIniValue("ui", key));

        // ---- picker ----

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.themes");
            // picker is not a default-pinned
            // surface; only an explicit ini pin
            // tops it (compiled-in WindowPin
            // parity)
            return ini != null && ini.Trim() == "1";
        }

        private void OpenPicker(bool restore,
            bool focusPet = false)
        {
            if (_host == null || _drained) return;
            if (_picker != null)
            {
                if (focusPet)
                    _picker.FocusPetSection();
                _host.BringWindowToFront(_picker,
                    "themes");
                return;
            }
            bool pinned = PinnedIntent();
            var picker = new ThemePickerWindow(
                ApplyPickAsync,
                () => CurrentId,
                () => CurrentPalette,
                window =>
                {
                    ThemeMaterialRenderer
                        .AttachTexture(window);
                    _material.PlayEnter(window,
                        ThemeCatalogue.Find(CurrentId)
                        ?? ThemeCatalogue.Default);
                },
                // pet settings live in this window
                // (oz dec 21 2026): every [pet]
                // registry row, raw ini in, validated
                // ini write + config refresh out --
                // the same live-apply the options pet
                // group had, one home now.
                petRaw: key =>
                    _host.GetIniValue("pet", key),
                petBroker: _host.Broker,
                savePet: async (def, value) =>
                {
                    string? write = value;
                    if (value != null && value != "")
                    {
                        if (!OptionsRegistry.TryValidate(
                                def, value,
                                out var normalized,
                                out var error))
                            return error;
                        write = normalized;
                    }
                    else write = null;
                    await _host.SetIniValuesAsync(
                        new[]
                        {
                            new ModuleIniWrite
                            {
                                Section = "pet",
                                Key = def.Key,
                                Value = write,
                            },
                        });
                    _host.RequestConfigRefresh();
                    _host.Log("la.themes pet " +
                        def.Key + " -> " +
                        (write ?? "(default)"));
                    return null;
                });
            if (focusPet)
                picker.FocusPetSection();
            _picker = picker;
            _pickerHandle = _host.RegisterWindow(
                picker,
                new ModuleWindowDescriptor
                {
                    Key = "themes",
                    Title = "themes",
                    DefaultPinned = pinned,
                    // user-summoned surface: stays
                    // over fullscreen like
                    // la.search/la.library;
                    // ceremony drop still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(picker, "themes",
                pinned);
            picker.Closed += (_, _) =>
            {
                if (ReferenceEquals(_picker, picker))
                {
                    _picker = null;
                    _pickerHandle?.Dispose();
                    _pickerHandle = null;
                }
            };
            picker.Show();
            if (restore)
                ApplyRestoreGeometry(picker);
            _host.BringWindowToFront(picker,
                "themes");
        }

        private void ApplyRestoreGeometry(
            ThemePickerWindow picker)
        {
            if (_restoreWidth == null ||
                _restoreHeight == null ||
                _restoreLeft == null ||
                _restoreTop == null)
                return;
            var work = SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth.Value, work.Width);
            double height = Math.Min(
                _restoreHeight.Value, work.Height);
            if (picker.MinWidth > 0)
                width = Math.Max(width,
                    picker.MinWidth);
            if (picker.MinHeight > 0)
                height = Math.Max(height,
                    picker.MinHeight);
            picker.Width = width;
            picker.Height = height;
            picker.Left = Math.Min(
                Math.Max(_restoreLeft.Value,
                    work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            picker.Top = Math.Min(
                Math.Max(_restoreTop.Value,
                    work.Top),
                Math.Max(work.Top,
                    work.Bottom - height));
            _restoreLeft = _restoreTop =
                _restoreWidth = _restoreHeight =
                    null;
        }

        // ---- snapshot handoff ----

        public string? CaptureSnapshot()
        {
            bool open = _picker != null;
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["pinned"] = open && _host != null
                    ? _host.IsWindowPinned(_picker!)
                    : PinnedIntent(),
                ["theme"] = CurrentId,
                ["palette"] = CurrentPalette,
            };
            if (open)
            {
                obj["left"] = _picker!.Left;
                obj["top"] = _picker.Top;
                obj["width"] = _picker.Width;
                obj["height"] = _picker.Height;
            }
            return obj.ToJsonString();
        }

        public void RestoreSnapshot(
            string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(
                    snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(
                    snapshotJson) as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0)
                        != 1)
                {
                    _host?.Log("la.themes snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                _restoreOpen =
                    obj["open"]?.GetValue<bool>() ??
                    false;
                _restorePinned =
                    obj["pinned"]?.GetValue<bool>();
                _restoreLeft =
                    obj["left"]?.GetValue<double>();
                _restoreTop =
                    obj["top"]?.GetValue<double>();
                _restoreWidth =
                    obj["width"]?.GetValue<double>();
                _restoreHeight =
                    obj["height"]?.GetValue<double>();
                _restoreTheme =
                    obj["theme"]?.GetValue<string>();
                _restorePalette =
                    obj["palette"]?.GetValue<string>();
                _host?.Log("la.themes snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", theme=" + _restoreTheme + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.themes snapshot restore", ex);
            }
        }

        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            // drift stops; brushes + texture slot
            // keep the last theme rendering until
            // the next generation (or forever, if
            // the module goes down)
            _material.StopDrift();
            if (_picker != null)
            {
                var picker = _picker;
                _picker = null;
                try { picker.Close(); }
                catch { /* drain continues */ }
            }
            _pickerHandle?.Dispose();
            _pickerHandle = null;
            _petWeightsWant?.Dispose();
            _petWeightsWant = null;
            _catalogueProvide?.Dispose();
            _catalogueProvide = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
