"""static checks for laplaya-remote.ahk.

autohotkey only runs on windows, so this suite guards the promises
that can be checked from anywhere: ascii purity, the full keybind
set, the right endpoints, and no baked-in credential.
"""
import pathlib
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

    def test_search_keys(self):
        for frag in ["PlaySelected(false)", "PlaySelected(true)",
                     "MoveSelection(-1)", "MoveSelection(1)"]:
            self.assertIn(frag, SCRIPT, frag)


if __name__ == "__main__":
    unittest.main()
