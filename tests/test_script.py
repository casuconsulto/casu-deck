"""static checks for laplaya-remote.ahk.

autohotkey only runs on windows, so this suite guards the promises
that can be checked from anywhere: ascii purity, the full keybind
set, the right endpoints, and no baked-in credential.
"""
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parent.parent
SCRIPT = (ROOT / "laplaya-remote.ahk").read_text(encoding="ascii")


class TestScript(unittest.TestCase):
    def test_pure_ascii(self):
        raw = (ROOT / "laplaya-remote.ahk").read_bytes()
        self.assertTrue(all(b < 128 for b in raw))

    def test_requires_ahk_v2(self):
        self.assertIn("#Requires AutoHotkey v2.0", SCRIPT)

    def test_keypad_binds(self):
        for bind in ["^#Numpad6", "^#Numpad4", "^#Numpad5", "^#Numpad0",
                     "^#NumpadMult", "^#NumpadAdd", "^#NumpadEnter",
                     "^!NumpadDot"]:
            self.assertIn(bind + "::", SCRIPT, bind)

    def test_semantic_binds(self):
        for bind in ["^!#Space", "^!#Left", "^!#Right", "^!#Up",
                     "^!#Down", "^!#m", "^!#f"]:
            self.assertIn(bind + "::", SCRIPT, bind)

    def test_endpoints(self):
        for path in ["/api/player/auth", "/api/player/command",
                     "/api/player/now", "/data.json"]:
            self.assertIn(path, SCRIPT, path)

    def test_commands(self):
        for cmd in ["toggle", "next", "prev", "stop", "shuffle",
                    "repeat", "mute", "volume", "play-track", "queue"]:
            self.assertIn('"' + cmd + '"', SCRIPT, cmd)

    def test_no_baked_credential(self):
        self.assertNotIn("PLAYER_COMMAND_KEY", SCRIPT)
        self.assertNotIn("command_key", SCRIPT)
        # token comes from the ini / login, never a literal
        self.assertIn('IniRead(INI, "auth", "token"', SCRIPT)

    def test_show_hide_binds(self):
        for bind in ["^#NumpadDiv", "^!#h"]:
            self.assertIn(bind + "::ToggleBar()", SCRIPT, bind)

    def test_sleek_bar(self):
        # borderless anchored bar is the default; big stays an option
        for frag in ['"layout", "sleek"', '"anchor", "bottom-right"',
                     "-Caption +ToolWindow", "MonitorGetWorkArea",
                     "WinSetTransparent", "idle_opacity",
                     "0x0232", "BuildBig()", "BuildSleek()"]:
            self.assertIn(frag, SCRIPT, frag)

    def test_embedded_player(self):
        for bind in ["^#NumpadSub", "^!#p"]:
            self.assertIn(bind + "::TogglePlayer()", SCRIPT, bind)
        for frag in ["--app=", "--user-data-dir=", "msedge.exe",
                     "chrome.exe", '"autolaunch", "1"',
                     "WinHide(PlayerHwnd)", "PlayerWatchdog"]:
            self.assertIn(frag, SCRIPT, frag)

    def test_startup_toggle(self):
        for frag in ["FileCreateShortcut", "A_Startup",
                     '"start with windows"']:
            self.assertIn(frag, SCRIPT, frag)

    def test_search_keys(self):
        for frag in ["PlaySelected(false)", "PlaySelected(true)",
                     "MoveSelection(-1)", "MoveSelection(1)"]:
            self.assertIn(frag, SCRIPT, frag)



class TestAnchorAndGlobals(unittest.TestCase):
    def test_globals_assigned_before_first_show(self):
        # oz first-launch crash: PlaceBar -> AnchorBar ->
        # RefreshAnchorChecks read AnchorMenu before it was built.
        # every top-level global assignment must precede Win.Show().
        show = SCRIPT.index('Win.Show("AutoSize NoActivate")')
        for m in re.finditer(r"^global (\w+) :=", SCRIPT, re.M):
            self.assertLess(m.start(), show, m.group(1))

    def test_anchor_menu_built_before_placebar(self):
        self.assertLess(SCRIPT.index("global AnchorMenu :="),
                        SCRIPT.index("PlaceBar()"))
        self.assertIn("IsSet(AnchorMenu)", SCRIPT)

    def test_corner_and_edge_center_anchors(self):
        for a in ["bottom-right", "bottom-center", "bottom-left",
                  "top-right", "top-center", "top-left",
                  "right-center", "left-center"]:
            self.assertIn('"' + a + '"', SCRIPT, a)
        # bottom anchors sit on the work-area floor (above taskbar)
        self.assertIn('"bottom-center": x := l + (r - l - w) // 2, y := b - h',
                      SCRIPT)
        # old ini values still normalize
        self.assertIn('case "bottom": return "bottom-center"', SCRIPT)

    def test_alt_drag_only_snap_anchor(self):
        for frag in ['GetKeyState("Alt", "P")', "NearestAnchor",
                     "GhostTick", "AnchorBar(NearestAnchor(w, h, x, y))"]:
            self.assertIn(frag, SCRIPT, frag)


if __name__ == "__main__":
    unittest.main()
