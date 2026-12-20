using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.pet keyboard transform (oz dec 19 14:01 cst
    // idea, built 16:18 cst): state machine, layout
    // keycap mapping, opt-in default off, ceremony /
    // fullscreen auto-off, indicator, and the privacy
    // audit -- no key data in transitions, audit
    // description, settings, or the observer/consumer
    // source shapes. shell raw-input wiring is in
    // KeycapObserver; everything decidable pure is
    // here.
    public class PetKeyboardTests
    {
        private static PetKeyboardConfig Cfg(
            double probability = 100,
            double cooldown = 75, double idle = 4,
            double max = 60, int burstKeys = 6,
            double burstWindow = 2500,
            double morph = 450, double press = 350) =>
            new(probability, cooldown, idle, max,
                burstKeys, burstWindow, morph, press);

        private static PetKeyboardTransform Machine(
            bool optIn = true)
        {
            var m = new PetKeyboardTransform
            {
                OptIn = optIn,
                Batt = new BatteryParams(),
            };
            return m;
        }

        // feed n fresh key-downs 100ms apart starting
        // at t0; returns last transition
        private static string? Burst(
            PetKeyboardTransform m, long t0, int n,
            PetKeyboardConfig cfg, double roll = 0)
        {
            string? transition = null;
            for (var i = 0; i < n; i++)
                transition = m.FeedKeycap(0x1E + i,
                    false, true, t0 + i * 100, cfg,
                    () => roll) ?? transition;
            return transition;
        }

        [Fact]
        public void NkroHeldChordStaysLit()
        {
            // oz dec 20 nkro: 12 keys held past
            // press tail all stay pressed; tail
            // starts at key-up
            var m = Machine();
            var cfg = Cfg(press: 2000);
            Burst(m, 0, 6, cfg);
            m.Tick(2000, cfg);
            for (var i = 0; i < 12; i++)
                m.FeedKeycap(0x10 + i, false, true,
                    3000 + i * 10, cfg, () => 0);
            // activity refreshes held chord
            m.FeedKeycap(0x30, false, true, 4900,
                cfg, () => 0);
            m.Tick(5000, cfg);
            Assert.Equal(13, m.PressedCount(5000));
            for (var i = 0; i < 12; i++)
                m.FeedKeycap(0x10 + i, false, false,
                    5100, cfg, () => 0);
            for (var i = 0; i < 6; i++)
                m.FeedKeycap(0x1E + i, false, false,
                    5100, cfg, () => 0);
            m.FeedKeycap(0x30, false, false, 5100,
                cfg, () => 0);
            m.Tick(6000, cfg);
            Assert.Equal(0, m.PressedCount(6000));
        }

        [Fact]
        public void OptInDefaultOffEverywhere()
        {
            // settings default, resolver default,
            // registry row default: off, off, off
            Assert.False(new PetSettings()
                .KeyboardTransform);
            var resolved = PetSettingsResolver.Resolve(
                new Dictionary<string, string>());
            Assert.False(resolved.KeyboardTransform);
            Assert.Equal("qwerty",
                resolved.KeyboardLayout);
            var row = OptionsRegistry.Find("pet",
                "keyboard_transform");
            Assert.NotNull(row);
            Assert.Equal(OptionKind.Bool, row!.Kind);
            Assert.Equal("false", row.Default);
            // machine refuses while opt-in is off,
            // however hard the burst
            var m = Machine(optIn: false);
            Assert.Null(Burst(m, 0, 20, Cfg()));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            Assert.False(m.IndicatorVisible);
        }

        [Fact]
        public void BurstTransformsThenTypingIdleReturns()
        {
            var m = Machine();
            var cfg = Cfg();
            // 5 keys: not a burst yet
            Assert.Null(Burst(m, 0, 5, cfg));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            // 6th inside the window: transform
            var on = m.FeedKeycap(0x23, false, true,
                500, cfg, () => 0);
            Assert.Equal("keyboard transform on", on);
            Assert.True(m.Active);
            // morph completes
            m.Tick(500 + 450, cfg);
            Assert.Equal(PetKeyboardPhase.Keyboard,
                m.Phase);
            Assert.Equal(1, m.Envelope);
            // pressed cap lights, key-up clears it
            m.FeedKeycap(0x10, false, true, 2000, cfg,
                () => 0);
            Assert.True(m.IsPressed(0x10, false, 2000));
            m.FeedKeycap(0x10, false, false, 2100,
                cfg, () => 0);
            Assert.False(m.IsPressed(0x10, false,
                2100));
            // typing keeps him formed past idle
            m.FeedKeycap(0x11, false, true, 5000, cfg,
                () => 0);
            Assert.Null(m.Tick(8000, cfg));
            Assert.True(m.Active);
            // typing idle: back to cat, cooldown arms
            var off = m.Tick(5000 + 4000, cfg);
            Assert.Contains("typing idle", off);
            Assert.False(m.Active);
            m.Tick(9000 + 450, cfg);
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            Assert.Equal(0, m.Envelope);
            // cooldown blocks an immediate re-transform
            Assert.Null(Burst(m, 10000, 6, cfg));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            // after cooldown a fresh burst works
            Assert.Equal("keyboard transform on",
                Burst(m, 9000 + 75000, 6, cfg));
        }

        [Fact]
        public void FailedRollNeedsFreshBurstNotReroll()
        {
            var m = Machine();
            var cfg = Cfg(probability: 50);
            // roll 0.99 vs chance ~0.5: no transform
            Assert.Null(Burst(m, 0, 6, cfg, roll: 0.99));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            // more keys immediately: still no, the
            // failed burst does not re-roll per key
            Assert.Null(Burst(m, 600, 6, cfg, roll: 0));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            // after the retry gap a fresh burst rolls
            Assert.Equal("keyboard transform on",
                Burst(m, 500 + 2500, 6, cfg, roll: 0));
        }

        [Fact]
        public void ChanceBoundsEditorZeroBatteryTilt()
        {
            var neutral = new BatteryParams();
            Assert.Equal(0, PetKeyboardTransform
                .TransformChance(50, 0, neutral));
            Assert.Equal(0, PetKeyboardTransform
                .TransformChance(0, 100, neutral));
            var mid = PetKeyboardTransform
                .TransformChance(50, 100, neutral);
            Assert.InRange(mid, 0.4, 0.6);
            var lively = new BatteryParams
            {
                Energy = 1, Pace = 1, Droop = 0,
            };
            var droopy = new BatteryParams
            {
                Energy = 0, Pace = 0, Droop = 1,
            };
            Assert.True(PetKeyboardTransform
                .TransformChance(50, 100, lively) > mid);
            Assert.True(PetKeyboardTransform
                .TransformChance(50, 100, droopy) < mid);
            Assert.InRange(PetKeyboardTransform
                .TransformChance(100, 300, lively),
                0, 1);
            Assert.InRange(PetKeyboardTransform
                .TransformChance(100, 300, droopy),
                0, 1);
        }

        [Fact]
        public void CeremonyAndFullscreenAutoOff()
        {
            var cfg = Cfg();
            foreach (var gate in new[] { "ceremony",
                         "fullscreen" })
            {
                var m = Machine();
                Assert.Equal("keyboard transform on",
                    Burst(m, 0, 6, cfg));
                m.Tick(1000, cfg);
                Assert.True(m.Active);
                Assert.True(m.IndicatorVisible);
                if (gate == "ceremony")
                    m.Ceremony = true;
                else
                    m.Fullscreen = true;
                // indicator dies with the gate, form
                // ends on tick, pressed identity gone
                Assert.False(m.IndicatorVisible);
                var off = m.Tick(1100, cfg);
                Assert.Contains("gate", off);
                Assert.False(m.Active);
                Assert.Equal(0, m.PressedCount(1100));
                // keys during the gate do nothing
                Assert.Null(Burst(m, 2000, 10, cfg));
                Assert.Equal(0, m.PressedCount(3000));
            }
        }

        [Fact]
        public void IndicatorShape()
        {
            var m = Machine();
            Assert.True(m.IndicatorVisible);
            m.Ceremony = true;
            Assert.False(m.IndicatorVisible);
            m.Ceremony = false;
            m.Fullscreen = true;
            Assert.False(m.IndicatorVisible);
            m.Fullscreen = false;
            m.OptIn = false;
            Assert.False(m.IndicatorVisible);
        }

        [Fact]
        public void ReducedMotionInstantFormNoMorph()
        {
            var m = Machine();
            m.ReducedMotion = true;
            var cfg = Cfg();
            Assert.Equal("keyboard transform on",
                Burst(m, 0, 6, cfg));
            Assert.Equal(PetKeyboardPhase.Keyboard,
                m.Phase);
            Assert.Equal(1, m.Envelope);
            var off = m.Tick(500 + 4000, cfg);
            Assert.Contains("typing idle", off);
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            Assert.Equal(0, m.Envelope);
        }

        [Fact]
        public void MaxDurationCapsLongTyping()
        {
            var m = Machine();
            var cfg = Cfg(max: 10, idle: 4);
            Burst(m, 0, 6, cfg);
            // keep typing every 2s; max still ends it
            string? off = null;
            for (var t = 2000; t <= 12000; t += 2000)
            {
                m.FeedKeycap(0x10, false, true, t, cfg,
                    () => 0);
                m.FeedKeycap(0x10, false, false, t + 50,
                    cfg, () => 0);
                off = m.Tick(t + 100, cfg) ?? off;
            }
            Assert.Contains("max duration", off);
            Assert.False(m.Active);
        }

        [Fact]
        public void PressTailExpiresIdentity()
        {
            var m = Machine();
            var cfg = Cfg(press: 350);
            Burst(m, 0, 6, cfg);
            m.Tick(1000, cfg);
            // key-down with no key-up (focus change):
            // lit for the tail, then identity is gone
            m.FeedKeycap(0x2C, false, true, 2000, cfg,
                () => 0);
            Assert.True(m.IsPressed(0x2C, false, 2300));
            m.Tick(2400, cfg);
            Assert.False(m.IsPressed(0x2C, false,
                2400));
            Assert.Equal(0, m.PressedCount(2400));
        }

        [Fact]
        public void ExclusiveGateBlocksAndResetClears()
        {
            var m = Machine();
            var cfg = Cfg();
            m.ExclusiveAct = true;
            Assert.Null(Burst(m, 0, 10, cfg));
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            m.ExclusiveAct = false;
            Assert.Equal("keyboard transform on",
                Burst(m, 20000, 6, cfg));
            m.Reset();
            Assert.Equal(PetKeyboardPhase.Cat, m.Phase);
            Assert.Equal(0, m.Envelope);
            Assert.Equal(0, m.PressedCount(21000));
            // reset does not arm cooldown (user toggle
            // off/on is not punished)
            Assert.Equal("keyboard transform on",
                Burst(m, 22000, 6, cfg));
        }

        [Fact]
        public void PreviewForcesFormWithoutOptIn()
        {
            // palette pet.preview.keyboard-transform:
            // board by explicit trigger, no key
            // observation; ceremony still refuses
            var m = Machine(optIn: false);
            var cfg = Cfg();
            Assert.Equal(
                "keyboard transform on (preview)",
                m.ForcePreview(0, cfg, 10000));
            Assert.True(m.Active);
            m.Tick(1000, cfg);
            Assert.Equal(PetKeyboardPhase.Keyboard,
                m.Phase);
            // keys still ignored without opt-in...
            // (no subscription exists to feed them;
            // machine gate agrees)
            var off = m.Tick(10000, cfg);
            Assert.Contains("typing idle", off);
            m.Ceremony = true;
            Assert.Null(m.ForcePreview(20000, cfg,
                10000));
            Assert.False(m.Active);
        }

        [Fact]
        public void LayoutsMapCapsPerLayout()
        {
            foreach (var layout in PetKeyboardLayouts
                         .Choices)
            {
                var caps = PetKeyboardLayouts.Caps(
                    layout);
                Assert.Equal(61, caps.Count);
                // every row spans the 15-unit board
                foreach (var row in caps.GroupBy(
                             c => c.Row))
                    Assert.Equal(15,
                        row.Sum(c => c.Width), 3);
                // identities unique per layout
                Assert.Equal(caps.Count, caps
                    .Select(c => (c.Scan, c.Extended))
                    .Distinct().Count());
            }
            // same physical position, layout labels
            Assert.Equal("q", PetKeyboardLayouts
                .CapFor("qwerty", 0x10, false)!.Label);
            Assert.Equal("a", PetKeyboardLayouts
                .CapFor("azerty", 0x10, false)!.Label);
            Assert.Equal("'", PetKeyboardLayouts
                .CapFor("dvorak", 0x10, false)!.Label);
            Assert.Equal("z", PetKeyboardLayouts
                .CapFor("qwertz", 0x15, false)!.Label);
            Assert.Equal("y", PetKeyboardLayouts
                .CapFor("qwerty", 0x15, false)!.Label);
            Assert.Equal("g", PetKeyboardLayouts
                .CapFor("colemak", 0x14, false)!.Label);
            // space / enter / modifiers
            Assert.Equal("space", PetKeyboardLayouts
                .CapFor("qwerty", 0x39, false)!.Label);
            Assert.Equal("enter", PetKeyboardLayouts
                .CapFor("qwerty", 0x1C, false)!.Label);
            Assert.NotNull(PetKeyboardLayouts
                .CapFor("qwerty", 0x1D, true));
            // off-board keys light nothing, honestly
            Assert.Null(PetKeyboardLayouts
                .CapFor("qwerty", 0x3B, false)); // f1
            Assert.Equal("qwerty",
                PetKeyboardLayouts.Normalize("bogus"));
            Assert.Equal("dvorak",
                PetKeyboardLayouts.Normalize(" DVORAK "));
            // vk fallback positions
            Assert.Equal((0x10, false),
                PetKeyboardLayouts
                    .ScanForVirtualKey(0x51)); // q
            Assert.Equal((0x39, false),
                PetKeyboardLayouts
                    .ScanForVirtualKey(0x20));
            Assert.Null(PetKeyboardLayouts
                .ScanForVirtualKey(0x70)); // f1
        }

        [Fact]
        public void RegistryEntryEditorOnlyNeverSampled()
        {
            var entry = PetBehaviors.ById(
                "keyboard-transform");
            Assert.NotNull(entry);
            Assert.True(entry!.Invented);
            Assert.Equal("keyboard", entry.Kind);
            foreach (var trigger in new[]
                { "idle", "click", "page", "outclick",
                  "tap", "scroll", "audio" })
            {
                var ctx = new PetSampleContext
                {
                    Trigger = trigger,
                    Clicks = 100,
                    Page = "hub",
                    NowMs = 1_000_000,
                    IgnoreMinClicks = true,
                };
                for (var i = 0; i < 20; i++)
                {
                    var act = PetBehaviors.Sample(ctx,
                        () => i / 20.0);
                    Assert.NotEqual(
                        "keyboard-transform", act?.Id);
                }
            }
            // editor weight round-trips through ini
            var weights = PetSettingsResolver
                .ParseActionWeights(
                    "keyboard-transform=0");
            Assert.Equal(0,
                weights["keyboard-transform"]);
        }

        [Fact]
        public void SettingsDefaultsRangesAndRows()
        {
            var s = PetSettingsResolver.Resolve(
                new Dictionary<string, string>
                {
                    ["keyboard_transform"] = "true",
                    ["keyboard_layout"] = "dvorak",
                    ["keyboard_probability"] = "500",
                    ["keyboard_cooldown_sec"] = "-5",
                    ["keyboard_burst_keys"] = "1",
                });
            Assert.True(s.KeyboardTransform);
            Assert.Equal("dvorak", s.KeyboardLayout);
            Assert.Equal(100, s.KeyboardProbability);
            Assert.Equal(0, s.KeyboardCooldownSec);
            Assert.Equal(2, s.KeyboardBurstKeys);
            var d = new PetSettings();
            Assert.Equal(50, d.KeyboardProbability);
            Assert.Equal(75, d.KeyboardCooldownSec);
            Assert.Equal(4, d.KeyboardIdleSec);
            Assert.Equal(60, d.KeyboardMaxSec);
            Assert.Equal(6, d.KeyboardBurstKeys);
            Assert.Equal(2500, d.KeyboardBurstWindowMs);
            // every numeric row: range + step + the
            // default the resolver actually uses
            foreach (var (key, def) in new[]
                {
                    ("keyboard_probability", "50"),
                    ("keyboard_cooldown_sec", "75"),
                    ("keyboard_idle_sec", "4"),
                    ("keyboard_max_sec", "60"),
                    ("keyboard_burst_keys", "6"),
                    ("keyboard_burst_window_ms",
                        "2500"),
                    ("keyboard_morph_ms", "450"),
                    ("keyboard_press_ms", "350"),
                })
            {
                var row = OptionsRegistry.Find("pet",
                    key);
                Assert.NotNull(row);
                Assert.Equal(def, row!.Default);
                Assert.NotNull(row.Min);
                Assert.NotNull(row.Max);
                Assert.NotNull(row.Step);
                Assert.True(row.Step > 0);
            }
            var layout = OptionsRegistry.Find("pet",
                "keyboard_layout");
            Assert.Equal("qwerty", layout!.Default);
            Assert.Equal(
                PetKeyboardLayouts.Choices,
                layout.Choices);
            // help names the imperfect exclusion
            var optIn = OptionsRegistry.Find("pet",
                "keyboard_transform");
            Assert.Contains("imperfect",
                optIn!.Help);
            Assert.Contains("no key",
                optIn.Help);
        }

        // privacy audit: feed a known sequence, then
        // prove none of it survives anywhere the
        // machine speaks -- transitions, audit
        // description, pressed state after end.
        [Fact]
        public void NoKeyDataInLogsStateOrAudit()
        {
            var m = Machine();
            var cfg = Cfg();
            var transitions = new List<string>();
            // "hunter2" positions + enter, qwerty scans
            var seq = new[]
                { 0x23, 0x16, 0x31, 0x14, 0x12, 0x13,
                  0x03, 0x1C };
            long t = 0;
            foreach (var scan in seq)
            {
                var tr = m.FeedKeycap(scan, false, true,
                    t, cfg, () => 0);
                if (tr != null) transitions.Add(tr);
                t += 90;
            }
            Assert.True(m.Active);
            var auditDuring = m.DescribeForAudit();
            // end it; identity must be gone at once,
            // not at morph completion
            var off = m.Tick(t + 10000, cfg);
            if (off != null) transitions.Add(off);
            Assert.Equal(0, m.PressedCount(t + 10000));
            var auditAfter = m.DescribeForAudit();
            foreach (var text in transitions
                         .Append(auditDuring)
                         .Append(auditAfter))
            {
                Assert.DoesNotContain("hunter", text);
                foreach (var scan in seq)
                {
                    Assert.DoesNotContain(
                        scan.ToString(), text);
                    Assert.DoesNotContain(
                        "0x" + scan.ToString("x2"),
                        text.ToLowerInvariant());
                }
            }
            // audit vocabulary is fixed + content-free
            Assert.StartsWith("keyboard phase=",
                auditAfter);
            Assert.Contains("pressed=0", auditAfter);
            Assert.Contains("burst=0", auditAfter);
        }

        // source audit: the observer + consumer +
        // machine contain no shape that logs, stores,
        // or transmits key identity. walks up to the
        // repo root like OptionsRegistryTests.
        [Fact]
        public void SourceAuditNoKeyDataSinks()
        {
            var root = RepoRoot();
            var files = new[]
            {
                "wpf/Services/Hub/KeycapObserver.cs",
                "wpf/Laplaya.Core/Pet/PetKeyboard.cs",
                "modules/la.pet/PetWindow.cs",
                "modules/la.pet/PetModule.cs",
            };
            // forbidden: key identity reaching a log,
            // ini write, file, or network call
            var forbidden = new[]
            {
                "Log.Write(ev", "Log(ev", "DebugLog(ev",
                "SetIniValuesAsync(new[]\n                {\n                    new ModuleIniWrite\n                    {\n                        Section = \"pet\", Key = \"keyboard",
                "File.WriteAllText", "File.AppendAll",
                "HttpClient", "GetStringAsync",
            };
            foreach (var rel in files)
            {
                var path = Path.Combine(root, rel);
                Assert.True(File.Exists(path),
                    "missing " + rel);
                var src = File.ReadAllText(path);
                foreach (var bad in forbidden)
                {
                    // petwindow legitimately has http
                    // (battery) + ini writes (clicks);
                    // scope those two to the keyboard
                    // files that must never have them
                    if ((bad == "HttpClient" ||
                         bad == "GetStringAsync") &&
                        rel.Contains("PetWindow"))
                        continue;
                    Assert.DoesNotContain(bad, src);
                }
                // no line both mentions a keycap event
                // field and a log/write sink
                foreach (var line in src.Split('\n'))
                {
                    var mentionsKey =
                        line.Contains("ScanCode") ||
                        line.Contains("VirtualKey") ||
                        line.Contains("MakeCode");
                    var sink = line.Contains("Log") ||
                        line.Contains("Write") ||
                        line.Contains("Ini");
                    Assert.False(mentionsKey && sink,
                        rel + ": key identity on a " +
                        "sink line: " + line.Trim());
                }
            }
            // snapshot schema carries no keyboard state
            var module = File.ReadAllText(Path.Combine(
                root, "modules/la.pet/PetModule.cs"));
            Assert.DoesNotContain("keyboard",
                module.ToLowerInvariant()
                    .Split("capturesnapshot")[1]
                    .Split("restoresnapshot")[0]);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(
                AppContext.BaseDirectory);
            for (var i = 0; i < 10 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName,
                        "laplaya-remote.ini.example")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new FileNotFoundException(
                "repo root not found walking up from " +
                AppContext.BaseDirectory);
        }
    }
}
