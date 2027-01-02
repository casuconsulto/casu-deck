using System;
using System.Linq;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // module entry pin (oz dec 19 2026 snapshot 275):
    // module.json entry_type must resolve in the built
    // la.pet assembly, and the assembly's references to
    // the shared contracts/core must record the pinned
    // identity -- per-artifact -p:Version stamps leaked
    // into those refs (0.3.9 vs shell-loaded 0.1.208),
    // resolution refused, and the host reported a
    // present PetModule as "entry type not found".
    public sealed class PetModuleEntryTests
    {
        [Fact]
        public void ManifestEntryTypeResolves()
        {
            var assembly = typeof(PetModule).Assembly;
            Assert.Equal("CasuDeck.LaPet",
                assembly.GetName().Name);
            var entry = assembly.GetType(
                "CasuDeck.LaPet.PetModule",
                throwOnError: true);
            Assert.NotNull(entry);
            Assert.True(typeof(ICasuModule)
                .IsAssignableFrom(entry));
            Assert.False(entry!.IsAbstract);
        }

        [Fact]
        public void SharedReferencesPinned()
        {
            var refs = typeof(PetModule).Assembly
                .GetReferencedAssemblies()
                .Where(r => r.Name ==
                        "CasuDeck.Contracts" ||
                    r.Name == "Laplaya.Core")
                .ToList();
            Assert.Equal(2, refs.Count);
            foreach (var r in refs)
                Assert.Equal(new Version(0, 1, 0, 0),
                    r.Version);
        }
    }
}

namespace Laplaya.Wpf.Tests
{
    // la.keys extraction (oz dec 20 2026): entry
    // resolves, registration lifecycle order, double-alt.
    public sealed class KeysModuleTests
    {
        private sealed class FakeRegistrar :
            CasuDeck.LaKeys.IHotkeyRegistrar
        {
            public System.Collections.Generic.List<string>
                Calls = new System.Collections.Generic.List<string>();
            public System.Collections.Generic.HashSet<uint>
                RefuseVk = new System.Collections.Generic.HashSet<uint>();
            public bool Register(IntPtr hwnd, int id,
                uint modifiers, uint vk, out int err)
            {
                Calls.Add("register:" + id + ":" + vk);
                err = RefuseVk.Contains(vk) ? 1409 : 0;
                return err == 0;
            }
            public void Unregister(IntPtr hwnd, int id) =>
                Calls.Add("unregister:" + id);
            public IntPtr InstallHook(
                Func<int, IntPtr, IntPtr, IntPtr> proc,
                out int err)
            {
                Calls.Add("hook:install");
                err = 0;
                return new IntPtr(42);
            }
            public void RemoveHook(IntPtr hook) =>
                Calls.Add("hook:remove");
            public IntPtr CallNextHook(IntPtr hook, int code,
                IntPtr w, IntPtr l) => IntPtr.Zero;
        }

        private static HotkeyBindDescriptor Bind(
            string slug, string action, int mods, int vk,
            bool doubleTap = false) =>
            new HotkeyBindDescriptor
            {
                Slug = slug, Action = action,
                Label = slug, Display = slug,
                Modifiers = mods, VirtualKey = vk,
                DoubleTap = doubleTap,
            };

        [Fact]
        public void EntryResolvesContractV26()
        {
            var module = new CasuDeck.LaKeys.KeysModule();
            Assert.Equal("la.keys", module.Id);
            Assert.Equal(26, module.ContractVersion);
            Assert.Empty(module.SettingsRows);
            // contracts v6 since la.palette
            // extraction; v3 generations stay
            // loadable (last-good), v7 refused by name
            Assert.Equal(26, ContractVersion.Current);
            Assert.True(ContractVersion.IsCompatible(3,
                out _));
            Assert.False(ContractVersion.IsCompatible(27,
                out var error));
            Assert.Contains("26", error);
        }

        [Fact]
        public void ReregisterUnregistersOldBeforeNew()
        {
            var fake = new FakeRegistrar();
            using var engine =
                new CasuDeck.LaKeys.HotkeyEngine(fake,
                    _ => { }, _ => { }, (_, _) => { });
            var binds = new[]
            {
                Bind("a", "act-a", 0x1, 0x41),
                Bind("b", "act-b", 0x1, 0x42),
            };
            var first = engine.RegisterAll(binds);
            Assert.Equal(2, first.Registered);
            int mark = fake.Calls.Count;
            var second = engine.RegisterAll(binds);
            Assert.Equal(2, second.Registered);
            var tail = fake.Calls.Skip(mark).ToList();
            // every unregister precedes every register:
            // a generation never 1409s against itself
            int lastUnregister = tail.FindLastIndex(
                c => c.StartsWith("unregister"));
            int firstRegister = tail.FindIndex(
                c => c.StartsWith("register"));
            Assert.True(lastUnregister < firstRegister,
                string.Join(",", tail));
        }

        [Fact]
        public void RefusedChordNamed1409OthersRegister()
        {
            var fake = new FakeRegistrar();
            fake.RefuseVk.Add(0x41);
            using var engine =
                new CasuDeck.LaKeys.HotkeyEngine(fake,
                    _ => { }, _ => { }, (_, _) => { });
            var report = engine.RegisterAll(new[]
            {
                Bind("a", "act-a", 0x1, 0x41),
                Bind("b", "act-b", 0x1, 0x42),
            });
            Assert.Equal(1, report.Registered);
            Assert.Single(report.Failures);
            Assert.Contains("1409", report.Failures[0]);
        }

        [Fact]
        public void DoubleAltDispatchesAndDisposeRemovesHook()
        {
            var fake = new FakeRegistrar();
            var dispatched =
                new System.Collections.Generic.List<string>();
            var engine =
                new CasuDeck.LaKeys.HotkeyEngine(fake,
                    dispatched.Add, _ => { }, (_, _) => { });
            // double-alt: VK_MENU 0x12, no held modifiers
            var report = engine.RegisterAll(new[]
            {
                Bind("prompt", "prompt", 0, 0x12,
                    doubleTap: true),
            }, doubleTapMs: 350);
            Assert.Equal(1, report.Registered);
            Assert.Contains("hook:install", fake.Calls);
            engine.FeedHookForTest(0x0104, 0x12, 1000);
            engine.FeedHookForTest(0x0105, 0x12, 1100);
            engine.FeedHookForTest(0x0104, 0x12, 1300);
            Assert.Equal(new[] { "prompt" }, dispatched);
            engine.Dispose();
            Assert.Contains("hook:remove", fake.Calls);
        }

        [Fact]
        public void HoldCapsEdgesSwallowAndSuspendReleases()
        {
            var fake = new FakeRegistrar();
            var dispatched =
                new System.Collections.Generic.List<string>();
            var engine =
                new CasuDeck.LaKeys.HotkeyEngine(fake,
                    dispatched.Add, _ => { }, (_, _) => { });
            var bind = Bind("logos.dictate",
                "logos-dictate", 0, 0x14);
            bind.Hold = true;
            var report = engine.RegisterAll(
                new[] { bind });
            Assert.Equal(1, report.Registered);
            Assert.Contains("hook:install", fake.Calls);
            // press swallowed + dispatched, repeat silent
            Assert.Equal((IntPtr)1,
                engine.FeedHookForTest(0x0100, 0x14, 1000));
            Assert.Equal((IntPtr)1,
                engine.FeedHookForTest(0x0100, 0x14, 1100));
            Assert.Equal(new[] { "logos-dictate" },
                dispatched);
            // capture suspend unregister mid-hold:
            // synthetic release, hook removed
            engine.UnregisterAll();
            Assert.Equal(new[]
            {
                "logos-dictate", "logos-dictate-release",
            }, dispatched);
            Assert.Contains("hook:remove", fake.Calls);
            engine.Dispose();
        }

        [Fact]
        public void ModalChordsArmDispatchAndDisarm()
        {
            var fake = new FakeRegistrar();
            var dispatched =
                new System.Collections.Generic.List<string>();
            var indicators =
                new System.Collections.Generic.List<string?>();
            var engine =
                new CasuDeck.LaKeys.HotkeyEngine(fake,
                    dispatched.Add, _ => { },
                    (_, _) => { }, indicators.Add);
            HotkeyBindDescriptor Modal(string slug,
                string kind, string display,
                string action = "") =>
                new HotkeyBindDescriptor
                {
                    Slug = slug, Action = action,
                    Label = slug, Display = display,
                    Sequence = display, Kind = kind,
                    Modifiers = 0x8, VirtualKey = 0xBF,
                };
            var report = engine.RegisterAll(new[]
            {
                Modal("modal-prefix", "modal-prefix",
                    "win+/"),
                Modal("sem-search", "command",
                    "win+/ f", "search"),
                Modal("mode-player", "mode-prefix",
                    "win+/ p"),
                Modal("sem-next", "command",
                    "win+/ p right", "next"),
            });
            Assert.Equal(4, report.Registered);
            Assert.Empty(report.Failures);
            Assert.Contains("hook:install", fake.Calls);
            // win+/ arms (slash swallowed), f fires
            engine.FeedHookForTest(0x0100, 0x5B, 1000);
            Assert.Equal((IntPtr)1,
                engine.FeedHookForTest(0x0100, 0xBF, 1000));
            engine.FeedHookForTest(0x0101, 0xBF, 1000);
            engine.FeedHookForTest(0x0101, 0x5B, 1000);
            Assert.Contains(indicators, i =>
                i != null && i.Contains("win+/"));
            Assert.Equal((IntPtr)1,
                engine.FeedHookForTest(0x0100, 'F', 1100));
            engine.FeedHookForTest(0x0101, 'F', 1100);
            Assert.Equal(new[] { "search" }, dispatched);
            Assert.Null(indicators[indicators.Count - 1]);
            // unregister mid-arm clears indicator
            engine.FeedHookForTest(0x0100, 0x5B, 2000);
            engine.FeedHookForTest(0x0100, 0xBF, 2000);
            engine.UnregisterAll();
            Assert.Null(indicators[indicators.Count - 1]);
            engine.Dispose();
        }
    }
}
