"""retention fixtures for deck-edge-sync.sh prune_retention.

manifest-driven keep set: current whole/shell/daemon,
current artifact per module (snapshot + channel names),
current channel manifest per module. everything else
casu-deck*.zip / module-*.json pruned, every run.
"""
import json
import os
import subprocess
import tempfile
import unittest

SCRIPT = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                      "deck-edge-sync.sh")
BASE = "https://up.casuconsulto.click/deck"


def write(d, name, data=b"x" * 100):
    with open(os.path.join(d, name), "wb") as f:
        f.write(data)


def manifest(d, build=392):
    v = {
        "build": build,
        "zip_url": "https://github.com/casuconsulto/"
                   "casu-deck/releases/download/edge/"
                   "casu-deck.zip",
        "zip_urls": ["https://github.com/casuconsulto/"
                     "casu-deck/releases/download/edge/"
                     "casu-deck.zip",
                     f"{BASE}/casu-deck-{build}.zip"],
        "components": [
            {"id": "daemon", "artifact_urls":
             ["https://github.com/x/casu-deck-daemon.zip",
              f"{BASE}/casu-deck-daemon-{build}.zip"]},
            {"id": "shell", "artifact_urls":
             ["https://github.com/x/casu-deck-shell.zip",
              f"{BASE}/casu-deck-shell-{build}.zip"]},
            {"id": "module:la.pet", "artifact_urls":
             ["https://github.com/x/m.zip",
              f"{BASE}/casu-deck-module-la.pet-{build}.zip"]},
        ],
        "module_channels": [{"id": "la.pet"}, {"id": "la.irc"}],
    }
    with open(os.path.join(d, "version.json"), "w") as f:
        json.dump(v, f)
    for mid, mb in (("la.pet", 78), ("la.irc", 48)):
        c = {"component": {"build": mb, "artifact_urls":
             ["https://github.com/x/m.zip",
              f"{BASE}/casu-deck-module-{mid}-{mb}.zip"]}}
        with open(os.path.join(d, f"module-{mid}.json"), "w") as f:
            json.dump(c, f)


def prune(d):
    env = dict(os.environ, DECK_EDGE_DIR=d, DECK_EDGE_SYNC_LIB="1")
    r = subprocess.run(
        ["bash", "-c", f'source "{SCRIPT}"; prune_retention'],
        env=env, capture_output=True, text=True, timeout=60)
    assert r.returncode == 0, r.stderr
    return r.stdout


class Retention(unittest.TestCase):
    def test_keeps_current_prunes_superseded(self):
        with tempfile.TemporaryDirectory() as d:
            manifest(d)
            keep = ["casu-deck-392.zip", "casu-deck-daemon-392.zip",
                    "casu-deck-shell-392.zip",
                    "casu-deck-module-la.pet-392.zip",
                    "casu-deck-module-la.pet-78.zip",
                    "casu-deck-module-la.irc-48.zip",
                    "module-la.pet.json", "module-la.irc.json",
                    "version.json", "sync.sh", "sync.log"]
            gone = ["casu-deck-391.zip", "casu-deck-390.zip",
                    "casu-deck-daemon-391.zip",
                    "casu-deck-shell-388.zip",
                    "casu-deck-module-la.pet-77.zip",
                    "casu-deck-module-la.pet-391.zip",
                    "casu-deck-module-la.irc-47.zip",
                    "casu-deck-module-la.gone-9.zip",
                    "module-la.gone.json", "version.json.tmp"]
            for n in keep + gone:
                if n not in ("version.json", "module-la.pet.json",
                             "module-la.irc.json"):
                    write(d, n)
            write(d, "casu-deck.zip", b"y" * 100)  # stale copy
            out = prune(d)
            for n in keep:
                self.assertTrue(os.path.exists(os.path.join(d, n)), n)
            for n in gone:
                self.assertFalse(os.path.exists(os.path.join(d, n)), n)
            # alias hardlinked to current whole zip, not a copy
            self.assertEqual(
                os.stat(os.path.join(d, "casu-deck.zip")).st_ino,
                os.stat(os.path.join(d, "casu-deck-392.zip")).st_ino)
            self.assertIn("pruned 10 files", out)

    def test_idempotent_second_run_prunes_nothing(self):
        with tempfile.TemporaryDirectory() as d:
            manifest(d)
            for n in ["casu-deck-392.zip", "casu-deck-daemon-392.zip",
                      "casu-deck-shell-392.zip",
                      "casu-deck-module-la.pet-392.zip",
                      "casu-deck-module-la.pet-78.zip",
                      "casu-deck-module-la.irc-48.zip"]:
                write(d, n)
            prune(d)
            self.assertIn("pruned 0 files", prune(d))

    def test_unparseable_manifest_prunes_nothing(self):
        with tempfile.TemporaryDirectory() as d:
            write(d, "version.json", b"not json")
            write(d, "casu-deck-391.zip")
            write(d, "module-la.gone.json", b"{}")
            out = prune(d)
            self.assertIn("retention skipped", out)
            self.assertTrue(os.path.exists(
                os.path.join(d, "casu-deck-391.zip")))
            self.assertTrue(os.path.exists(
                os.path.join(d, "module-la.gone.json")))


if __name__ == "__main__":
    unittest.main()
