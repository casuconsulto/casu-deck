#!/usr/bin/env python3
"""tests for deploy/artifact_decls.py +
deploy/build_artifacts.py (declared artifacts)."""

import hashlib
import json
import os
import sys
import tempfile
import unittest
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import artifact_decls
import build_artifacts


def decl(**over):
    spec = {
        "base": "0.1",
        "inputs": ["go/cmd/deck-auth",
                   "go/internal/authclient"],
        "excludes": ["go/internal/authclient/**/*_test.go"],
        "build": {"argv": ["go", "build"]},
        "outputs": [{"src": "deck-auth.exe",
                     "dest": "deck-auth.exe"}],
    }
    spec.update(over)
    return {"components": {"artifact:deck-auth": spec}}


class Declarations(unittest.TestCase):
    def test_valid_defaults_restart_none(self):
        d = artifact_decls.declarations(decl())
        self.assertEqual(
            d["artifact:deck-auth"]["restart"], "none")

    def test_refusals(self):
        cases = [
            decl(outputs=[{"src": "x", "dest": "../x"}]),
            decl(outputs=[{"src": "x",
                           "dest": "modules/la.pet/x.dll"}]),
            decl(outputs=[{"src": "x",
                           "dest": "casu-daemon.exe"}]),
            decl(outputs=[{"src": "x",
                           "dest": "sub/casu-deck.exe"}]),
            decl(build={"argv": "go build"}),
            decl(build={"argv": []}),
            decl(restart="everything"),
            decl(inputs=[]),
            decl(base="1"),
        ]
        for cfg in cases:
            with self.assertRaises(ValueError):
                artifact_decls.declarations(cfg)

    def test_dest_collision_across_artifacts(self):
        cfg = decl()
        cfg["components"]["artifact:other"] = {
            "base": "0.1", "inputs": ["go/cmd/other"],
            "build": {"argv": ["go", "build"]},
            "outputs": [{"src": "o.exe",
                         "dest": "Deck-Auth.exe"}],
        }
        with self.assertRaises(ValueError):
            artifact_decls.declarations(cfg)

    def test_input_ownership_excludes(self):
        d = artifact_decls.declarations(decl())
        self.assertEqual(
            artifact_decls.owners(
                "go/internal/authclient/a.go", d),
            ["artifact:deck-auth"])
        self.assertEqual(
            artifact_decls.owners(
                "go/internal/authclient/a_test.go", d), [])
        self.assertEqual(
            artifact_decls.owners("go/main.go", d), [])


class BuildPackage(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.cwd = os.getcwd()
        os.chdir(self.tmp.name)
        self.addCleanup(os.chdir, self.cwd)
        # fake build argv: writes the declared output
        # into {staging} with known bytes.
        cfg = decl(build={"argv": [
            sys.executable, "-c",
            "import sys; open(sys.argv[1], 'wb')"
            ".write(b'fake-exe')",
            "{staging}/deck-auth.exe"]})
        self.config = os.path.join(self.tmp.name, "cfg.json")
        with open(self.config, "w") as f:
            json.dump(cfg, f)
        self.versions = os.path.join(
            self.tmp.name, "versions.json")
        with open(self.versions, "w") as f:
            json.dump({"components": {
                "artifact:deck-auth": {
                    "version": "0.1.3+build.3.abc1234",
                    "build": 3,
                    "history_url": "https://example.invalid",
                    "inputs": ["go/cmd/deck-auth"],
                }}}, f)

    def run_helper(self, *argv):
        return build_artifacts.main(
            ["--config", self.config] + list(argv))

    def test_build_package_snapshot_and_channel(self):
        self.assertEqual(self.run_helper(
            "build", "--ids", "deck-auth"), 0)
        dest = os.path.join("dist-wpf", "deck-auth.exe")
        with open(dest, "rb") as f:
            self.assertEqual(f.read(), b"fake-exe")
        with open("selection.json", "w") as f:
            json.dump({"build": ["artifact:deck-auth"],
                       "carry": []}, f)
        self.assertEqual(self.run_helper(
            "package-snapshot",
            "--selection", "selection.json",
            "--versions", self.versions,
            "--gh-base", "https://gh.invalid/edge",
            "--mirror", "https://mirror.invalid/deck",
            "--snapshot", "42",
            "--out", "artifacts-components.json"), 0)
        out = json.load(open("artifacts-components.json"))
        self.assertEqual(out["assets"],
                         ["casu-deck-artifact-deck-auth.zip"])
        entry = out["components"][0]
        self.assertEqual(entry["kind"], "artifact")
        self.assertEqual(entry["id"], "artifact:deck-auth")
        self.assertEqual(entry["restart"], "none")
        self.assertEqual(entry["build"], 3)
        expect = hashlib.sha256(b"fake-exe").hexdigest()
        self.assertEqual(entry["files"], [{
            "path": "deck-auth.exe",
            "artifact_path": "deck-auth.exe",
            "sha256": expect, "size": 8}])
        with zipfile.ZipFile(out["assets"][0]) as z:
            self.assertEqual(z.namelist(), ["deck-auth.exe"])
            self.assertEqual(z.read("deck-auth.exe"),
                             b"fake-exe")
        self.assertEqual(
            entry["artifact_sha256"],
            hashlib.sha256(open(out["assets"][0], "rb")
                           .read()).hexdigest())
        # channel packaging: own manifest + zip
        self.assertEqual(self.run_helper(
            "package-channel", "--ids", "artifact:deck-auth",
            "--versions", self.versions,
            "--repo", "o/r",
            "--mirror", "https://mirror.invalid/deck",
            "--base-snapshot", "42", "--sha", "abc1234"), 0)
        channel = json.load(open("artifact-deck-auth.json"))
        self.assertEqual(channel["component_id"],
                         "artifact:deck-auth")
        self.assertEqual(channel["base_snapshot"], 42)
        self.assertIn(
            "releases/download/artifact-deck-auth/",
            channel["component"]["artifact_urls"][0])
        self.assertTrue(channel["component"]
                        ["artifact_urls"][1]
                        .endswith("-3.zip"))

    def test_carry_reuses_prev_zip_hash_verified(self):
        self.run_helper("build", "--ids", "deck-auth")
        with open("selection.json", "w") as f:
            json.dump({"build": [], "carry": [
                "artifact:deck-auth"]}, f)
        os.makedirs("prev-release")
        # previous artifact zip with older bytes
        with zipfile.ZipFile(
                "prev-release/casu-deck-artifact-"
                "deck-auth.zip", "w") as z:
            z.writestr("deck-auth.exe", b"old-exe")
        prev_zip = ("prev-release/casu-deck-artifact-"
                    "deck-auth.zip")
        prev_entry = {
            "id": "artifact:deck-auth", "kind": "artifact",
            "version": "0.1.2+build.2.def5678", "build": 2,
            "history_url": "", "history_paths": [],
            "restart": "none",
            "artifact_name":
                "casu-deck-artifact-deck-auth.zip",
            "artifact_urls": ["https://gh.invalid/old"],
            "artifact_sha256": hashlib.sha256(
                open(prev_zip, "rb").read()).hexdigest(),
            "artifact_size": os.path.getsize(prev_zip),
            "files": [{"path": "deck-auth.exe",
                       "artifact_path": "deck-auth.exe",
                       "sha256": hashlib.sha256(
                           b"old-exe").hexdigest(),
                       "size": 7}],
        }
        with open("prev-release/version.json", "w") as f:
            json.dump({"components": [prev_entry]}, f)
        self.assertEqual(self.run_helper(
            "package-snapshot",
            "--selection", "selection.json",
            "--versions", self.versions,
            "--gh-base", "https://gh.invalid/edge",
            "--mirror", "https://mirror.invalid/deck",
            "--snapshot", "43",
            "--out", "artifacts-components.json"), 0)
        out = json.load(open("artifacts-components.json"))
        entry = out["components"][0]
        self.assertEqual(entry["build"], 2)
        self.assertEqual(entry["artifact_sha256"],
                         prev_entry["artifact_sha256"])
        self.assertEqual(
            entry["artifact_urls"][0],
            "https://gh.invalid/edge/"
            "casu-deck-artifact-deck-auth.zip")


if __name__ == "__main__":
    unittest.main()
