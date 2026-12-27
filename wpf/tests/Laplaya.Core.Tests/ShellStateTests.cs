using System;
using System.Collections.Generic;
using System.IO;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // shell state file (oz dec 16 2026 remote diagnostics):
    // wpf writes cache_dir/casu-deck-shell.json, the go daemon
    // reads it for __diagnostics. these pin the wire shape
    // across that seam (snake_case keys, rfc3339 utc stamps)
    // and the atomic write.
    public class ShellStateTests
    {
        private static ShellState Sample() => new ShellState
        {
            // shell's own stamp; Build = feed snapshot,
            // ComponentBuild = shell's own counter
            Version =
                "0.1.206+build.206.abc1234.snapshot.273",
            Build = 273,
            ComponentBuild = 206,
            Pid = 4242,
            StartedAt = new DateTimeOffset(2026, 12, 16, 5, 0, 0,
                TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 12, 16, 6, 30, 15,
                TimeSpan.FromHours(-6)),
            HotkeysRegistered = 20,
            HotkeysTotal = 21,
            HotkeyFailures = new List<string>
            {
                "ctrl+alt+win+p (palette) could not register, " +
                "win32 error 1409",
            },
            Binds = new List<ShellState.BindEntry>
            {
                new ShellState.BindEntry
                {
                    Slug = "sem-lay",
                    Action = "lay-toggle",
                    Display = "ctrl+alt+win+t",
                },
            },
            WpfLogPath = @"C:\Users\oz\laplaya\laplaya-wpf.log",
            UpdateLogPath = @"C:\Users\oz\laplaya\laplaya-update.log",
            WindowsBuild = "26100",
            WindowsUbr = 6725,
            WebAuthnApi = 7,
            PasskeyPlugins = new List<string>
            {
                "Bitwarden enabled=1",
            },
            Modules = new List<ShellState.ModuleStateEntry>
            {
                new ShellState.ModuleStateEntry
                {
                    Id = "la.pet",
                    Version = "0.3.8+build.8.abc1234",
                    Build = 8,
                    HistoryUrl =
                        "https://example/commits/main/modules/la.pet",
                    Generation = 3,
                    State = "active",
                    Source = "bundled",
                },
            },
        };

        [Fact]
        public void SerializesDaemonContractShape()
        {
            var json = Sample().ToJson();
            Assert.Contains(
                "\"version\":\"0.1.206+build.206.abc1234.snapshot.273\"",
                json);
            Assert.Contains("\"build\":273", json);
            Assert.Contains("\"snapshot\":273", json);
            Assert.Contains("\"component_build\":206", json);
            Assert.Contains("\"pid\":4242", json);
            Assert.Contains("\"started_at\":\"2026-12-16T05:00:00.000Z\"",
                json);
            // updated_at converts to utc, daemon-parseable rfc3339
            Assert.Contains("\"updated_at\":\"2026-12-16T12:30:15.000Z\"",
                json);
            Assert.Contains("\"hotkeys_registered\":20", json);
            Assert.Contains("\"hotkeys_total\":21", json);
            Assert.Contains("\"hotkey_failures\":[", json);
            Assert.Contains("\"wpf_log_path\":", json);
            Assert.Contains("\"update_log_path\":", json);
            Assert.Contains("\"windows_build\":\"26100\"", json);
            Assert.Contains("\"windows_ubr\":6725", json);
            Assert.Contains("\"webauthn_api\":7", json);
            Assert.Contains("Bitwarden enabled=1", json);
        }

        [Fact]
        public void RoundTripsThroughParse()
        {
            var parsed = ShellState.Parse(Sample().ToJson());
            Assert.NotNull(parsed);
            Assert.Equal(273, parsed!.Build);
            Assert.Equal(206, parsed.ComponentBuild);
            Assert.Equal(4242, parsed.Pid);
            Assert.Equal(20, parsed.HotkeysRegistered);
            Assert.Equal(21, parsed.HotkeysTotal);
            Assert.Single(parsed.HotkeyFailures);
            var bind = Assert.Single(parsed.Binds);
            Assert.Equal("sem-lay", bind.Slug);
            Assert.Equal("lay-toggle", bind.Action);
            Assert.Equal("ctrl+alt+win+t", bind.Display);
            Assert.Equal(Sample().WpfLogPath, parsed.WpfLogPath);
            Assert.Equal(Sample().UpdateLogPath, parsed.UpdateLogPath);
            Assert.Equal("26100", parsed.WindowsBuild);
            Assert.Equal(6725, parsed.WindowsUbr);
            Assert.Equal(7, parsed.WebAuthnApi);
            Assert.Equal(new[] { "Bitwarden enabled=1" },
                parsed.PasskeyPlugins);
            var mod = Assert.Single(parsed.Modules);
            Assert.Equal("la.pet", mod.Id);
            Assert.Equal(8, mod.Build);
            Assert.Contains("/commits/main/modules/la.pet",
                mod.HistoryUrl);
            Assert.Equal(
                new DateTimeOffset(2026, 12, 16, 12, 30, 15, TimeSpan.Zero),
                parsed.UpdatedAt);
            Assert.Null(ShellState.Parse("{nope"));
        }

        [Fact]
        public void WriteAtomicLandsCompleteFile()
        {
            var dir = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                "laplaya-shellstate-" + Guid.NewGuid().ToString("N")));
            try
            {
                var path = ShellState.WriteAtomic(dir.FullName, Sample());
                Assert.Equal(
                    Path.Combine(dir.FullName, "casu-deck-shell.json"),
                    path);
                var parsed = ShellState.Parse(File.ReadAllText(path));
                Assert.NotNull(parsed);
                Assert.Equal(273, parsed!.Build);
                // no tmp litter left behind
                Assert.Empty(Directory.GetFiles(dir.FullName, "*.tmp"));
                // overwrite in place (the ~60s refresh) works
                var next = Sample();
                next.Build = 274;
                ShellState.WriteAtomic(dir.FullName, next);
                Assert.Equal(274,
                    ShellState.Parse(File.ReadAllText(path))!.Build);
            }
            finally
            {
                dir.Delete(recursive: true);
            }
        }
    }
}
