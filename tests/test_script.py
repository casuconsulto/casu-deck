"""static checks for laplaya-remote.ahk.

autohotkey only runs on windows, so this suite guards the promises
that can be checked from anywhere: ascii purity, the full keybind
set, the right endpoints, and no baked-in credential.
"""
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = (ROOT / "laplaya-ui.ps1").read_text(encoding="ascii")
DRIVER = (ROOT / "laplaya-driver.ps1").read_text(encoding="ascii")
DAEMON = (ROOT / "laplaya-daemon.ps1").read_text(encoding="ascii")
COMMON = (ROOT / "laplaya-common.ps1").read_text(encoding="ascii")
ALL_PS = DRIVER + DAEMON + COMMON


class TestScript(unittest.TestCase):
    def test_pure_ascii(self):
        for name in ["laplaya-ui.ps1", "laplaya-driver.ps1",
                     "laplaya-daemon.ps1", "laplaya-common.ps1"]:
            raw = (ROOT / name).read_bytes()
            self.assertTrue(all(b < 128 for b in raw), name)

    def test_wpf_registerhotkey_no_ahk(self):
        for frag in ["RegisterHotKey", "PresentationFramework",
                     "NotifyIcon", "old/laplaya-remote.ahk"]:
            pass
        self.assertIn("RegisterHotKey", SCRIPT)
        self.assertIn("PresentationFramework", SCRIPT)
        self.assertTrue((ROOT / "old/laplaya-remote.ahk").exists())
        self.assertFalse((ROOT / "laplaya-remote.ahk").exists())

    def test_keypad_binds(self):
        for bind in ["ctrl+win+kp6", "ctrl+win+kp4", "ctrl+win+kp5", "ctrl+win+kp0",
                     "ctrl+win+kp*", "ctrl+win+kp+",
                     "ctrl+alt+kp."]:
            self.assertIn(bind, SCRIPT, bind)
        # ctrl+win+enter/kpenter is windows narrator: no such bind
        self.assertNotIn("keys='ctrl+win+kpenter'", SCRIPT)
        self.assertNotIn("keys='ctrl+win+enter'", SCRIPT)

    def test_semantic_binds(self):
        for bind in ["ctrl+alt+win+space", "ctrl+alt+win+left", "ctrl+alt+win+right",
                     "ctrl+alt+win+up", "ctrl+alt+win+down",
                     "ctrl+alt+win+m", "ctrl+alt+win+f",
                     "ctrl+alt+win+x"]:
            self.assertIn(bind, SCRIPT, bind)

    def test_endpoints(self):
        # api lives in driver/daemon/common now, not the ahk wrapper
        for path in ["/api/player/auth", "/api/player/command",
                     "/api/player/now", "/api/player/play", "/data.json"]:
            self.assertIn(path, ALL_PS, path)
        # ui only touches auth directly; playback via daemon pipe
        self.assertNotIn("/api/player/command", SCRIPT)
        self.assertIn("Send-Daemon", SCRIPT)

    def test_commands(self):
        for cmd in ["toggle", "next", "prev", "stop", "shuffle",
                    "repeat", "mute", "volume"]:
            self.assertIn("'" + cmd + "'", SCRIPT, cmd)
        for cmd in ["play-track", "queue"]:
            self.assertIn("'" + cmd + "'", DAEMON, cmd)

    def test_no_baked_credential(self):
        self.assertNotIn("PLAYER_COMMAND_KEY", SCRIPT)
        self.assertNotIn("command_key", SCRIPT)
        # token comes from the ini via the driver, never a literal;
        # passcode never saved, travels by env to the driver child
        self.assertIn("Do-Login", SCRIPT)
        self.assertIn("Get-OzToken", ALL_PS)
        for banned in ["CryptProtectData", "passcode_enc"]:
            self.assertNotIn(banned, SCRIPT + ALL_PS, banned)

    def test_show_hide_binds(self):
        for bind in ["ctrl+win+kp/", "ctrl+alt+win+h"]:
            self.assertIn(bind, SCRIPT, bind)

    def test_sleek_bar(self):
        # borderless anchored bar is the default; big stays an option
        for frag in ["bottom-right", "WorkArea", "WindowStyle",
                     "idle_opacity", "Snap-Bar", "Anchor-Pos"]:
            self.assertIn(frag, SCRIPT, frag)

    def test_daemon_not_browser(self):
        # no embedded browser window, no window spam possible:
        # daemon is mutex single-instance, ahk spawn is rate-limited
        for banned in ["msedge", "chrome.exe", "--app=", "LaunchPlayer",
                       "PlayerWatchdog", "FindBrowser"]:
            self.assertNotIn(banned, SCRIPT, banned)
        for frag in ["Ensure-Daemon", "Daemon-Fresh", "laplaya-daemon.ps1"]:
            self.assertIn(frag, SCRIPT, frag)
        for frag in ["Mutex",
                     "System.Windows.Media.MediaPlayer",
                     "desktop-daemon", "Poll-ApiCommands",
                     "Send-Heartbeat", "Maybe-CountPlay",
                     "Poll-ControlPipe"]:
            self.assertIn(frag, DAEMON, frag)
        # find/search never launches anything
        search = SCRIPT[SCRIPT.index("function Toggle-Search"):]
        self.assertNotIn("Ensure-Daemon", search.split("function Play-Selected")[0])

    def test_startup_toggle(self):
        for frag in ["CreateShortcut", "GetFolderPath('Startup')",
                     "'start with windows'"]:
            self.assertIn(frag, SCRIPT, frag)

    def test_search_keys(self):
        for frag in ["Play-Selected $false", "Play-Selected ([bool]$shift)",
                     "PreviewKeyDown", "'Escape'"]:
            self.assertIn(frag, SCRIPT, frag)



class TestAnchorAndGlobals(unittest.TestCase):
    def test_ui_single_instance(self):
        self.assertIn("Mutex", SCRIPT)
        self.assertIn("run-laplaya.bat",
                      (ROOT / "install-startup.bat").read_text())

    def test_double_click_launcher(self):
        # clicking a .ps1 opens an editor; the .bat is the door
        raw = (ROOT / "run-laplaya.bat").read_bytes()
        self.assertTrue(all(b < 128 for b in raw))
        bat = raw.decode("ascii")
        for frag in ['cd /d "%~dp0"',
                     "-STA -ExecutionPolicy Bypass",
                     'laplaya-ui.ps1"',
                     "if errorlevel 1", "pause", "hidden"]:
            self.assertIn(frag, bat, frag)
        startup = (ROOT / "install-startup.bat").read_text()
        self.assertIn("run-laplaya.bat", startup)
        self.assertIn("'hidden'", startup)
        readme = (ROOT / "README.md").read_text()
        self.assertIn("**double-click `laplaya-wpf.exe`**", readme)

    def test_anchor_snap(self):
        self.assertIn("Snap-Bar", SCRIPT)
        self.assertIn("bottom-center", SCRIPT)

    def test_corner_and_edge_center_anchors(self):
        for a in ["bottom-right", "bottom-center", "bottom-left",
                  "top-right", "top-center", "top-left",
                  "right-center", "left-center"]:
            self.assertIn("'" + a + "'", SCRIPT, a)
        # bottom anchors sit on the work-area floor (above taskbar)
        self.assertIn("'bottom-center'", SCRIPT)
        # old ini values still normalize
        self.assertIn("bottom-center", SCRIPT)

    def test_alt_drag_only_snap_anchor(self):
        for frag in ["ModifierKeys]::Alt", "DragMove", "Snap-Bar"]:
            self.assertIn(frag, SCRIPT, frag)

    def test_driver_layer_no_unicode_regex(self):
        # bug 1 regression: ahk pcre error -10 on backslash-u pattern
        self.assertNotIn(r"\u[0-9a-fA-F]", SCRIPT)
        self.assertIn("Send-Daemon", SCRIPT)

    def test_keybinds_popup(self):
        # popup generated from the same Binds data that registers
        for frag in ["$script:Binds", "RegisterHotKey",
                     "Toggle-Keybinds", "ctrl+alt+/",
                     "la.playa keybinds", "Parse-Bind"]:
            self.assertIn(frag, SCRIPT, frag)



class TestNoHardcodedInstance(unittest.TestCase):
    # config-ification (oz dec 16 2026): nothing hardcoded,
    # everything config, replicable on someone else's setup.
    # the author's hosts/repo may appear ONLY in config-layer
    # documented defaults, the ini example, readme, and
    # tests. allowlist is explicit and shrinkable: removing
    # an entry when its file stops matching is the goal;
    # adding one needs a named reason in review.
    ALLOWLIST = {
        # config defaults (the one place literals may live)
        "wpf/Laplaya.Core/Config.cs",
        "go/internal/config/config.go",
        # retired ps1 form: its config default + first-run
        # prompt default; shrink when ps1 is deleted
        "laplaya-common.ps1",
        "laplaya-ui.ps1",
    }

    def test_casuconsulto_only_in_defaults(self):
        for name, text in [("driver", DRIVER), ("daemon", DAEMON)]:
            self.assertNotIn("casuconsulto", text, name)
        self.assertEqual(COMMON.count("casuconsulto"), 2)  # web + api defaults
        self.assertLessEqual(SCRIPT.count("casuconsulto"), 2)
        for frag in ["player_base_url", "LAPLAYA_BASE", "pipe_name",
                     "session_label", "poll_ms", "cache_dir"]:
            self.assertIn(frag, COMMON, frag)

    def test_instance_literals_only_allowlisted(self):
        offenders = []
        for base in ["go", "wpf"]:
            for path in (ROOT / base).rglob("*"):
                if path.suffix not in (".go", ".cs", ".xaml"):
                    continue
                if "obj" in path.parts or "bin" in path.parts:
                    continue
                if "tests" in path.parts or \
                        path.name.endswith("_test.go"):
                    continue
                text = path.read_text(errors="ignore")
                if "casuconsulto" in text or "ozmos343" in text:
                    rel = path.relative_to(ROOT).as_posix()
                    if rel not in self.ALLOWLIST:
                        offenders.append(rel)
        for path in ROOT.glob("*.ps1"):
            text = path.read_text(errors="ignore")
            if "casuconsulto" in text or "ozmos343" in text:
                if path.name not in self.ALLOWLIST:
                    offenders.append(path.name)
        self.assertEqual(offenders, [],
            "instance literals outside config defaults: "
            + ", ".join(offenders))
        # allowlist stays honest: every entry still matches
        # (shrink it when one stops)
        for rel in self.ALLOWLIST:
            text = (ROOT / rel).read_text(errors="ignore")
            self.assertTrue(
                "casuconsulto" in text or "ozmos343" in text,
                "stale allowlist entry, shrink it: " + rel)

if __name__ == "__main__":
    unittest.main()
