using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CasuDeck.Contracts;
using CasuDeck.LaLay;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.lay slice 1 (oz dec 25 2026 spec,
    // docs/la-lay.md): entry contract, summon /
    // dismiss / switch state transitions,
    // last-tenant persistence, per-element
    // geometry persistence, tenant drain removing
    // its surface, and the extension test kept:
    // a fake second tenant registers, appears in
    // the switcher, summons, and drains with
    // zero la.lay changes.
    public sealed class LayModuleTests
    {
        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.lay";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir =>
                System.IO.Path.GetTempPath();
            public List<string> Logs { get; } =
                new List<string>();
            public List<OverlayElementSnapshot>
                Elements { get; } =
                new List<OverlayElementSnapshot>();
            public Dictionary<string, string> Ini
                { get; } =
                new Dictionary<string, string>();
            public Action<IReadOnlyList<
                OverlayElementSnapshot>>? Subscriber
                { get; private set; }
            public bool Unsubscribed { get; private set; }
            public ModuleWindowDescriptor?
                WindowDescriptor { get; private set; }
            public List<ModuleWindowDescriptor>
                WindowDescriptors { get; } =
                new List<ModuleWindowDescriptor>();

            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + " " +
                    error?.Message);
            public string? GetIniValue(
                string section, string key) =>
                Ini.TryGetValue(
                    section + "/" + key,
                    out var v)
                    ? v
                    : null;
            public IReadOnlyDictionary<string,
                    string>
                GetIniSection(string section) =>
                new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite>
                    writes)
            {
                foreach (var w in writes)
                {
                    if (w.Value == null)
                        Ini.Remove(w.Section + "/" +
                            w.Key);
                    else
                        Ini[w.Section + "/" +
                            w.Key] = w.Value;
                }
                return Task.CompletedTask;
            }
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>?
                    onFullscreenChanged = null)
            {
                WindowDescriptor ??= descriptor;
                WindowDescriptors.Add(descriptor);
                return new FakeWindowHandle(
                    descriptor.Key);
            }
            public void RequestOptions(
                string focusGroup) { }
            public void RequestPalette(string mode)
                { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> onFrame) =>
                new Noop();
            public bool CeremonyActive { get; set; }
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> onKeycap,
                Action<bool> onCeremonyChanged) =>
                new Noop();
            public IReadOnlyList<OverlayElementSnapshot>
                GetOverlayElements() => Elements;
            public IDisposable SubscribeOverlayElements(
                Action<IReadOnlyList<
                    OverlayElementSnapshot>>
                    onChanged)
            {
                Subscriber = onChanged;
                return new Unsub(this);
            }
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }

            private sealed class Noop : IDisposable
            {
                public void Dispose() { }
            }
            private sealed class Unsub : IDisposable
            {
                private readonly FakeHost _host;
                public Unsub(FakeHost host) =>
                    _host = host;
                public void Dispose() =>
                    _host.Unsubscribed = true;
            }
            private sealed class FakeWindowHandle :
                IModuleWindowHandle
            {
                public FakeWindowHandle(string key) =>
                    Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden =>
                    false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        // one fake tenant element with lifecycle
        // counters; surface is a plain border so
        // hosting is observable
        private sealed class FakeTenant
        {
            public int Summoned;
            public int Dismissed;
            public int Focused;
            public int Created;
            public int Pinned;
            public int Unpinned;
            public OverlayElementSnapshot Entry(
                string tenant, string id,
                int generation = 1) =>
                new OverlayElementSnapshot
                {
                    TenantModuleId = tenant,
                    Generation = generation,
                    Element =
                        new OverlayElementDescriptor
                        {
                            Id = id,
                            Title = tenant,
                            PreferredWidth = 640,
                            PreferredHeight = 420,
                            Anchor = "center-right",
                            Pinnable = true,
                            CreateSurface = () =>
                            {
                                Created++;
                                return new Border
                                {
                                    Child =
                                        new TextBlock
                                        {
                                            Text = id,
                                        },
                                };
                            },
                            Focus = () => Focused++,
                            OnSummoned = () =>
                                Summoned++,
                            OnDismissed = () =>
                                Dismissed++,
                            OnPinned = () =>
                                Pinned++,
                            OnUnpinned = () =>
                                Unpinned++,
                        },
                };
        }

        private static LayModule Start(
            FakeHost host)
        {
            var module = new LayModule
            {
                // no real foreground in tests;
                // focus return recorded by caller
                ForegroundProbe = () =>
                    new IntPtr(1234),
                FocusReturn = _ => { },
                NotificationStateProbe = () => 5,
                IsWindowProbe = _ => true,
            };
            module.Initialize(host);
            module.Activate();
            return module;
        }

        [Fact]
        public void EntryContract()
        {
            using var module = new LayModule();
            Assert.Equal("la.lay", module.Id);
            Assert.Equal(17, module.ContractVersion);
            // host Current moved to 18 (conditional
            // enter); la.lay needs only v17
            Assert.Equal(18, ContractVersion.Current);
            Assert.Equal(
                new[]
                {
                    "lay.toggle", "lay.next-tenant",
                    "lay.prev-tenant",
                    "lay.pin-toggle",
                    "lay.unpin-all",
                },
                module.Commands.Select(c => c.Id)
                    .ToArray());
            Assert.All(module.Commands, c =>
                Assert.Equal("lay", c.Module));
            Assert.Contains(module.SettingsRows,
                r => r.Section == "lay" &&
                    r.Key == "default_opacity");
            Assert.Contains(module.SettingsRows,
                r => r.Section == "lay" &&
                    r.Key == "dim_opacity");
        }

        [Fact]
        public void SummonDismissAndEsc()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var irc = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                var returned = new List<IntPtr>();
                using var module = Start(host);
                module.FocusReturn =
                    hwnd => returned.Add(hwnd);

                // registration: topmost intent,
                // shell fullscreen-hide off (the
                // probe cannot tell borderless
                // from exclusive)
                Assert.NotNull(
                    host.WindowDescriptor);
                Assert.True(host.WindowDescriptor!
                    .DefaultPinned);
                Assert.False(host.WindowDescriptor
                    .HideOnFullscreen);
                Assert.False(
                    host.WindowDescriptor
                        .ClickThrough);
                Assert.False(module.Summoned);
                Assert.False(
                    module.Window!.IsVisible);

                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                Assert.True(module.Window.IsVisible);
                Assert.Equal("la.irc",
                    module.CurrentTenant);
                Assert.Equal(1, irc.Summoned);
                Assert.True(irc.Focused >= 1);
                Assert.NotNull(
                    module.Window.HostedSurface);
                Assert.Equal(1,
                    module.Window.TabCount);
                Assert.True(module.Window
                    .ToolWindowStyleApplied);
                Assert.False(
                    module.Window.ShowInTaskbar);

                // hotkey toggles anywhere: dismiss
                // returns focus to the pre-summon
                // window
                module.ExecuteCommand("lay-toggle");
                Assert.False(module.Summoned);
                Assert.False(
                    module.Window.IsVisible);
                Assert.Equal(1, irc.Dismissed);
                Assert.Contains(new IntPtr(1234),
                    returned);

                // esc while focused dismisses;
                // tenant-local esc layers mark
                // handled before this bubble
                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                var source = PresentationSource
                    .FromVisual(module.Window);
                module.Window.RaiseEvent(
                    new KeyEventArgs(
                        Keyboard.PrimaryDevice,
                        source, 0, Key.Escape)
                    {
                        RoutedEvent =
                            Keyboard.KeyDownEvent,
                    });
                Assert.False(module.Summoned);

                module.Drain();
                Assert.True(host.Unsubscribed);
                Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "lay-toggle"));
            });
        }

        // oz dec 25 2026 device feedback:
        // clicking outside exits overlay mode,
        // click reaches the game (focus loss is
        // the signal, nothing swallowed), focus
        // is not yanked back. tenant child focus
        // (owned dialog, same-process window) and
        // passkey ceremony do not dismiss.
        [Fact]
        public void FocusLossDismisses()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var irc = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                var returned = new List<IntPtr>();
                using var module = Start(host);
                module.FocusReturn =
                    hwnd => returned.Add(hwnd);
                // foreground classification seams:
                // default foreground is the game
                // (other process, unowned)
                module.ForegroundProbe = () =>
                    new IntPtr(7777);
                module.OwnerProbe = _ => IntPtr.Zero;
                module.SameProcessProbe = _ => false;

                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);

                // tenant child window, same
                // process (ansi viewer shape): stay
                module.SameProcessProbe = _ => true;
                module.CheckFocusLoss();
                Assert.True(module.Summoned);
                Assert.True(
                    module.Window!.IsVisible);

                // tenant dialog owned by the pane
                // (file dialog shape): stay. owner
                // chain foreground -> pane handle
                module.SameProcessProbe = _ => false;
                var pane = new System.Windows
                    .Interop.WindowInteropHelper(
                        module.Window).Handle;
                module.OwnerProbe = hwnd =>
                    hwnd == new IntPtr(7777)
                        ? pane
                        : IntPtr.Zero;
                module.CheckFocusLoss();
                Assert.True(module.Summoned);

                // passkey ceremony foreground from
                // another process: stay
                module.OwnerProbe = _ => IntPtr.Zero;
                host.CeremonyActive = true;
                module.CheckFocusLoss();
                Assert.True(module.Summoned);
                host.CeremonyActive = false;

                // no foreground (alt-tab transient):
                // stay, next activation decides
                module.ForegroundProbe = () =>
                    IntPtr.Zero;
                module.CheckFocusLoss();
                Assert.True(module.Summoned);

                // click outside: foreground is the
                // game, dismiss, focus NOT returned
                // (it is already where oz clicked)
                module.ForegroundProbe = () =>
                    new IntPtr(7777);
                module.CheckFocusLoss();
                Assert.False(module.Summoned);
                Assert.False(
                    module.Window.IsVisible);
                Assert.Equal(1, irc.Dismissed);
                Assert.Empty(returned);

                // esc dismiss still returns focus
                module.ForegroundProbe = () =>
                    new IntPtr(1234);
                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                var source = PresentationSource
                    .FromVisual(module.Window);
                module.Window.RaiseEvent(
                    new KeyEventArgs(
                        Keyboard.PrimaryDevice,
                        source, 0, Key.Escape)
                    {
                        RoutedEvent =
                            Keyboard.KeyDownEvent,
                    });
                Assert.False(module.Summoned);
                Assert.Contains(new IntPtr(1234),
                    returned);
                module.Drain();
            });
        }

        [Fact]
        public void FakeSecondTenantExtension()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var irc = new FakeTenant();
                var fake = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                using var module = Start(host);

                // fake tenant registers after
                // la.lay is already running: it
                // appears in the switcher with zero
                // la.lay changes
                host.Subscriber!(new[]
                {
                    irc.Entry("la.irc", "irc.full"),
                    fake.Entry("la.fake",
                        "fake.full"),
                });
                module.ExecuteCommand(
                    "lay-tenant:la.fake");
                Assert.True(module.Summoned);
                Assert.Equal("la.fake",
                    module.CurrentTenant);
                Assert.Equal(2,
                    module.Window!.TabCount);
                Assert.Equal(1, fake.Summoned);
                Assert.Equal("la.fake",
                    host.Ini["lay/last_tenant"]);

                // cycle wraps through both tenants
                module.ExecuteCommand(
                    "lay-next-tenant");
                Assert.Equal("la.irc",
                    module.CurrentTenant);
                Assert.Equal(1, fake.Dismissed);
                module.ExecuteCommand(
                    "lay-prev-tenant");
                Assert.Equal("la.fake",
                    module.CurrentTenant);

                // fake drains while shown: surface
                // removed, pane falls back, no
                // lifecycle call into the dead
                // generation
                int dismissedBefore =
                    fake.Dismissed;
                host.Subscriber!(new[]
                {
                    irc.Entry("la.irc", "irc.full"),
                });
                Assert.Equal("la.irc",
                    module.CurrentTenant);
                Assert.Equal(dismissedBefore,
                    fake.Dismissed);
                Assert.Equal(1,
                    module.Window.TabCount);

                // unknown tenant named
                var ex = Assert.Throws<
                    InvalidOperationException>(() =>
                    module.ExecuteCommand(
                        "lay-tenant:la.nope"));
                Assert.Contains("no registered",
                    ex.Message);
                module.Drain();
            });
        }

        [Fact]
        public void LastTenantAndGeometryPersist()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var irc = new FakeTenant();
                var fake = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                host.Elements.Add(fake.Entry(
                    "la.fake", "fake.full"));
                using (var module = Start(host))
                {
                    module.ExecuteCommand(
                        "lay-tenant:la.fake");
                    // drag/resize while summoned
                    module.Window!.Left -= 120;
                    module.Window.Top += 40;
                    module.Window.Width = 700;
                    module.PersistGeometry();
                    Assert.Equal("center-right",
                        host.Ini[
                            "lay.fake.full/anchor"]);
                    Assert.Equal("700",
                        host.Ini[
                            "lay.fake.full/width"]);
                    module.ExecuteCommand(
                        "lay-toggle");
                }

                // restart: ini last_tenant lands
                // the summon, geometry reapplies
                using var next = Start(host);
                next.ExecuteCommand("lay-toggle");
                Assert.Equal("la.fake",
                    next.CurrentTenant);
                Assert.Equal(700,
                    next.Window!.Width);
                next.Drain();

                // swap snapshot carries last
                // tenant + summoned state
                using var third = Start(host);
                third.RestoreSnapshot(
                    "{\"last_tenant\":\"la.irc\"," +
                    "\"current_tenant\":\"la.irc\"," +
                    "\"summoned\":false}");
                Assert.Equal("la.irc",
                    third.LastTenant);
                third.Drain();
            });
        }

        [Fact]
        public void EmptyStateAndExclusiveHide()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                using var module = Start(host);
                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                Assert.Equal("",
                    module.CurrentTenant);
                Assert.Null(
                    module.Window!.HostedSurface);
                Assert.True(
                    module.Window.IsVisible);

                // exclusive fullscreen hides
                // without dismissing; borderless
                // (busy) never does
                module.NotificationStateProbe =
                    () => 2;
                module.TickExclusiveProbe();
                Assert.True(
                    module.Window.IsVisible);
                module.NotificationStateProbe =
                    () => 3;
                module.TickExclusiveProbe();
                Assert.True(
                    module.HiddenForExclusive);
                Assert.False(
                    module.Window.IsVisible);
                Assert.True(module.Summoned);
                module.NotificationStateProbe =
                    () => 5;
                module.TickExclusiveProbe();
                Assert.False(
                    module.HiddenForExclusive);
                Assert.True(
                    module.Window.IsVisible);
                module.Drain();
            });
        }

        // oz dec 26 2026 device feedback: pinning
        // had no obvious surface, overlay mode
        // should darken the screen under it.
        // pinned elements stay click-through
        // after every dismiss path; dim shows
        // only while overlay mode is on.
        [Fact]
        public void PinningAndDim()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var irc = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                using var module = Start(host);
                module.ForegroundProbe = () =>
                    new IntPtr(7777);
                module.OwnerProbe = _ => IntPtr.Zero;
                module.SameProcessProbe = _ => false;

                // dim registered click-through,
                // hidden while closed
                Assert.Contains(
                    host.WindowDescriptors, d =>
                        d.Key == "lay.dim" &&
                        d.ClickThrough);
                Assert.False(
                    module.DimWindow!.IsVisible);
                Assert.Null(
                    module.PinWindowFor("irc.full"));

                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                // dim on while overlay mode is on,
                // click-through style applied
                Assert.True(
                    module.DimWindow.IsVisible);
                Assert.True(module.DimWindow
                    .ClickThroughStyleApplied);
                Assert.False(
                    module.DimWindow.ShowInTaskbar);
                Assert.Equal(0.45,
                    module.DimWindow.Opacity, 3);
                // pin button obvious in header
                Assert.True(module.Window!
                    .PinButtonVisible);
                Assert.Equal("pin: off",
                    module.Window.PinButtonText);

                // pin via command: persisted,
                // callback fired, pin window exists
                // but hides while overlay mode owns
                // the screen
                module.ExecuteCommand(
                    "lay-pin-toggle");
                Assert.Equal(1, irc.Pinned);
                Assert.Equal("1", host.Ini[
                    "lay.irc.full/pinned"]);
                Assert.Equal("pin: on",
                    module.Window.PinButtonText);
                var pin = module.PinWindowFor(
                    "irc.full");
                Assert.NotNull(pin);
                Assert.False(pin!.IsVisible);
                Assert.Contains(
                    host.WindowDescriptors, d =>
                        d.Key ==
                            "lay.pin.irc.full" &&
                        d.ClickThrough);
                // separate surface instance from
                // the pane's, never reparented
                Assert.NotSame(
                    module.Window.HostedSurface,
                    pin.HostedSurface);
                Assert.Equal(2, irc.Created);

                // dismiss: dim down, pin stays
                // visible click-through
                module.ExecuteCommand("lay-toggle");
                Assert.False(module.Summoned);
                Assert.False(
                    module.DimWindow.IsVisible);
                Assert.True(pin.IsVisible);
                Assert.True(
                    pin.ClickThroughStyleApplied);
                Assert.False(pin.ShowInTaskbar);
                Assert.False(pin.Focusable);

                // summon hides pin, focus-loss
                // dismiss brings it back
                module.ExecuteCommand("lay-toggle");
                Assert.False(pin.IsVisible);
                Assert.True(
                    module.DimWindow.IsVisible);
                module.CheckFocusLoss();
                Assert.False(module.Summoned);
                Assert.False(
                    module.DimWindow.IsVisible);
                Assert.True(pin.IsVisible);

                // dim_opacity 0 disables the layer
                host.Ini["lay/dim_opacity"] = "0";
                module.ExecuteCommand("lay-toggle");
                Assert.True(module.Summoned);
                Assert.False(
                    module.DimWindow.IsVisible);
                host.Ini["lay/dim_opacity"] =
                    "0.6";
                module.OnConfigChanged();
                Assert.True(
                    module.DimWindow.IsVisible);
                Assert.Equal(0.6,
                    module.DimWindow.Opacity, 3);
                module.ExecuteCommand("lay-toggle");
                Assert.True(pin.IsVisible);

                // tenant drains: pinned surface
                // removed cleanly, pin survives in
                // ini, no dead-generation callback
                int unpinnedBefore = irc.Unpinned;
                host.Subscriber!(
                    Array.Empty<
                        OverlayElementSnapshot>());
                Assert.Null(
                    module.PinWindowFor(
                        "irc.full"));
                Assert.Equal(unpinnedBefore,
                    irc.Unpinned);
                Assert.Equal("1", host.Ini[
                    "lay.irc.full/pinned"]);

                // tenant returns: pin restores
                host.Subscriber!(new[]
                {
                    irc.Entry("la.irc",
                        "irc.full"),
                });
                pin = module.PinWindowFor(
                    "irc.full");
                Assert.NotNull(pin);
                Assert.True(pin!.IsVisible);

                // unpin-all: window gone, ini
                // cleared, callback fired
                module.ExecuteCommand(
                    "lay-unpin-all");
                Assert.Null(
                    module.PinWindowFor(
                        "irc.full"));
                Assert.Equal("0", host.Ini[
                    "lay.irc.full/pinned"]);
                Assert.True(
                    irc.Unpinned > unpinnedBefore);
                Assert.Empty(
                    module.PinnedElementIds);
                module.Drain();
            });
        }

        // pinned state restores from ini at
        // activate, before any summon
        [Fact]
        public void PinRestoresFromIni()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.Ini["lay.irc.full/pinned"] =
                    "1";
                var irc = new FakeTenant();
                host.Elements.Add(irc.Entry(
                    "la.irc", "irc.full"));
                using var module = Start(host);
                var pin = module.PinWindowFor(
                    "irc.full");
                Assert.NotNull(pin);
                Assert.True(pin!.IsVisible);
                Assert.Equal(1, irc.Pinned);
                Assert.False(module.Summoned);
                module.Drain();
                Assert.Equal(1, irc.Unpinned);
            });
        }

        [Fact]
        public void GeometryMath()
        {
            // center-right in a 1920x1040 work
            // area, preferred size, offset applied
            var g = new LayGeometry
            {
                Anchor = "center-right",
                Width = 980,
                Height = 720,
                OffsetX = -16,
                OffsetY = 10,
            };
            var (left, top, w, h) = g.Place(
                0, 0, 1920, 1040);
            Assert.Equal(1920 - 980 - 16, left);
            Assert.Equal((1040 - 720) / 2 + 10,
                top);
            Assert.Equal(980, w);
            Assert.Equal(720, h);

            // capture is the inverse
            var g2 = new LayGeometry
            {
                Anchor = "center-right",
            };
            g2.CaptureRect(left, top, w, h,
                0, 0, 1920, 1040);
            Assert.Equal(-16, g2.OffsetX);
            Assert.Equal(10, g2.OffsetY);

            // oversize clamps to the work area
            var big = new LayGeometry
            {
                Anchor = "center",
                Width = 4000,
                Height = 3000,
            };
            var placed = big.Place(0, 0, 1280, 720);
            Assert.Equal(1280, placed.Width);
            Assert.Equal(720, placed.Height);
            Assert.Equal(0, placed.Left);

            // ini resolution: stored values win,
            // garbage falls back, opacity clamps
            var descriptor =
                new OverlayElementDescriptor
                {
                    Id = "irc.full",
                    PreferredWidth = 980,
                    PreferredHeight = 720,
                    Anchor = "center-right",
                };
            var ini = new Dictionary<string,
                string>
            {
                ["width"] = "700",
                ["height"] = "junk",
                ["opacity"] = "5",
            };
            var resolved = LayGeometry.Resolve(
                descriptor,
                key => ini.TryGetValue(key,
                    out var v) ? v : null);
            Assert.Equal(700, resolved.Width);
            Assert.Equal(720, resolved.Height);
            Assert.Equal(1.0, resolved.Opacity);
            Assert.Equal("lay.irc.full",
                LayGeometry.SectionFor(
                    "irc.full"));

            // tenant resolution + cycling
            var fake = new FakeTenant();
            var elements = new[]
            {
                fake.Entry("la.irc", "irc.full"),
                fake.Entry("la.fake",
                    "fake.full"),
            };
            Assert.Equal("la.fake",
                LayState.ResolveTenant(elements,
                    null, "la.fake"));
            Assert.Equal("la.fake",
                LayState.ResolveTenant(elements,
                    "la.gone", "la.fake"));
            Assert.Equal("la.fake",
                LayState.CycleTenant(elements,
                    "la.irc", 1));
            Assert.Equal("la.fake",
                LayState.CycleTenant(elements,
                    "la.irc", -1));
            Assert.False(
                LayState.HideForExclusive(2));
            Assert.True(
                LayState.HideForExclusive(3));
            Assert.False(
                LayState.HideForExclusive(0));

            // focus-loss verdict matrix
            Assert.True(LayState
                .FocusLossDismisses(true, false,
                    false, true, false, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(false, false,
                    false, true, false, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, true,
                    false, true, false, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, false,
                    true, true, false, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, false,
                    false, false, false, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, false,
                    false, true, true, false,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, false,
                    false, true, false, true,
                    false));
            Assert.False(LayState
                .FocusLossDismisses(true, false,
                    false, true, false, false,
                    true));

            // pinned ini parse: explicit only
            Assert.True(LayState.ParsePinned("1"));
            Assert.True(
                LayState.ParsePinned(" true "));
            Assert.False(LayState.ParsePinned("0"));
            Assert.False(
                LayState.ParsePinned("junk"));
            Assert.False(LayState.ParsePinned(null));

            // dim opacity clamp: 0 disables
            Assert.Equal(0.0,
                LayState.ClampDimOpacity(0));
            Assert.Equal(0.45,
                LayState.ClampDimOpacity(0.45));
            Assert.Equal(0.9,
                LayState.ClampDimOpacity(5));
            Assert.Equal(0.45, LayState
                .ClampDimOpacity(double.NaN));
        }
    }
}
