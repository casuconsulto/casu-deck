#!/usr/bin/env python3
"""tests for deploy/component_versions.py (run in ci before publish)."""

import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import component_versions as cv


class VersionMath(unittest.TestCase):
    def test_semver_patch_is_build_counter(self):
        semver, info = cv.component_version("0.3", 8, "abc1234")
        self.assertEqual(semver, "0.3.8")
        self.assertEqual(info, "0.3.8+build.8.abc1234")

    def test_history_url_is_path_filtered_commits(self):
        self.assertEqual(
            cv.history_url("casuconsulto/casu-deck",
                           "modules/la.pet"),
            "https://github.com/casuconsulto/casu-deck"
            "/commits/main/modules/la.pet")

    def test_pathspec_excludes(self):
        self.assertEqual(
            cv.pathspec(["wpf"], ["wpf/tests/**"]),
            ["wpf", ":(exclude)wpf/tests/**"])


class Compute(unittest.TestCase):
    def setUp(self):
        self.orig_count = cv.input_count
        self.orig_sha = cv.input_sha
        counts = {"go": 71, "wpf": 206, "modules/la.pet": 8,
                  "modules/la.new": 2}
        cv.input_count = lambda inputs, excludes: counts[
            inputs[0]]
        cv.input_sha = lambda inputs, excludes: "deadbee"

    def tearDown(self):
        cv.input_count = self.orig_count
        cv.input_sha = self.orig_sha

    def config(self):
        return {
            "components": {
                "daemon": {"base": "0.1", "inputs": ["go"],
                           "excludes": [],
                           "history_path": "go"},
                "shell": {"base": "0.1", "inputs": ["wpf"],
                          "excludes": ["wpf/tests/**"],
                          "history_path": "wpf"},
                "module:la.pet": {
                    "base": "0.3",
                    "inputs": ["modules/la.pet", "wpf/Pet"],
                    "excludes": [],
                    "history_path": "modules/la.pet"},
            },
            "module_default": {"base": "0.1", "excludes": []},
        }

    def test_each_artifact_own_counter(self):
        out = cv.compute(self.config(), "o/r", 273,
                         ["la.pet", "la.new"])
        self.assertEqual(out["daemon"]["semver"], "0.1.71")
        self.assertEqual(out["shell"]["semver"], "0.1.206")
        self.assertEqual(
            out["module:la.pet"]["version"],
            "0.3.8+build.8.deadbee")
        # undiscovered-in-config module gets the default epoch
        self.assertEqual(
            out["module:la.new"]["semver"], "0.1.2")
        self.assertEqual(
            out["module:la.new"]["inputs"],
            ["modules/la.new"])

    def test_snapshot_rides_shell_stamp_only(self):
        out = cv.compute(self.config(), "o/r", 273, ["la.pet"])
        self.assertEqual(
            out["shell"]["stamp"],
            "0.1.206+build.206.deadbee.snapshot.273")
        self.assertNotIn("snapshot",
                         out["module:la.pet"]["stamp"])
        self.assertNotIn("snapshot", out["daemon"]["stamp"])
        # displayed version never carries the snapshot
        self.assertNotIn("273", out["shell"]["version"])

    def test_declared_artifact_own_counter(self):
        cfg = self.config()
        cfg["components"]["artifact:deck-auth"] = {
            "base": "0.1",
            "inputs": ["go/cmd/deck-auth",
                       "go/internal/authclient"],
            "excludes": [],
            "history_path": "go/cmd/deck-auth",
            "build": {"argv": ["go", "build"]},
            "outputs": [{"src": "deck-auth.exe",
                         "dest": "deck-auth.exe"}],
            "restart": "none",
        }
        counts = {"go": 71, "wpf": 206,
                  "modules/la.pet": 8,
                  "go/cmd/deck-auth": 3}
        cv.input_count = lambda inputs, excludes: counts[
            inputs[0]]
        out = cv.compute(cfg, "o/r", 273, ["la.pet"])
        art = out["artifact:deck-auth"]
        self.assertEqual(art["semver"], "0.1.3")
        self.assertEqual(art["restart"], "none")
        self.assertNotIn("snapshot", art["stamp"])
        # artifact inputs leave the daemon/shell counters:
        # an artifact-only commit moves only its counter.
        self.assertIn("go/cmd/deck-auth/**",
                      out["daemon"]["excludes"])
        self.assertIn("go/internal/authclient/**",
                      out["daemon"]["excludes"])
        self.assertIn("go/cmd/deck-auth/**",
                      out["shell"]["excludes"])

    def test_history_pointer_per_artifact(self):
        out = cv.compute(self.config(), "o/r", 0, ["la.pet"])
        pet = out["module:la.pet"]
        self.assertTrue(pet["history_url"].endswith(
            "/commits/main/modules/la.pet"))
        self.assertIn("wpf/Pet", pet["history_command"])


if __name__ == "__main__":
    unittest.main()
