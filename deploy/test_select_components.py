#!/usr/bin/env python3
"""tests for deploy/select_components.py selective ci."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from select_components import select

MODS = ["la.pet"]


def check(name, changed, build, carry, mode=None):
    got = select(changed, MODS)
    assert got["build"] == build, (name, got)
    assert got["carry"] == carry, (name, got)
    if mode is None:
        mode = ("module-channel" if build and all(
            c.startswith("module:") for c in build)
            else "snapshot")
    assert got["publish_mode"] == mode, (name, got)
    print("ok", name)


check("pet only", ["modules/la.pet/PetWindow.cs"],
      ["module:la.pet"], ["daemon", "shell"])
check("daemon only", ["go/internal/daemon/policy.go"],
      ["daemon"], ["shell", "module:la.pet"])
check("shell only", ["wpf/Hub/OptionsWindow.cs"],
      ["shell"], ["daemon", "module:la.pet"])
check("bootstrapper is shell, not daemon",
      ["go/cmd/bootstrapper/main.go"],
      ["shell"], ["daemon", "module:la.pet"])
check("alias stub is shell, not daemon",
      ["go/cmd/alias/main.go"],
      ["shell"], ["daemon", "module:la.pet"])
check("supervisor is shell, not daemon",
      ["go/cmd/supervisor/main.go",
       "go/internal/supervisor/runtime.go"],
      ["shell"], ["daemon", "module:la.pet"])
check("supervisor test only",
      ["go/internal/supervisor/supervisor_test.go"],
      [], ["daemon", "shell", "module:la.pet"])
check("bootstrapper test only",
      ["go/cmd/bootstrapper/runtime_test.go"],
      [], ["daemon", "shell", "module:la.pet"])
check("contracts rebuild shell+modules",
      ["wpf/CasuDeck.Contracts/ModuleHost.cs"],
      ["shell", "module:la.pet"], ["daemon"])
check("core rebuild shell+modules",
      ["wpf/Laplaya.Core/Hub/CommandRegistry.cs"],
      ["shell", "module:la.pet"], ["daemon"])
# core-extraction step 2 publish proof: the pet brain
# (formerly wpf/Laplaya.Core/Pet/*) is module-owned, so
# a pet-domain tweak selects module-channel, no snapshot
check("pet brain tweak module channel",
      ["modules/la.pet/PetForms.cs"],
      ["module:la.pet"], ["daemon", "shell"],
      mode="module-channel")
check("docs repack only", ["docs/module-feed.md", "README.md"],
      [], ["daemon", "shell", "module:la.pet"])
check("module readme rebuilds module",
      ["modules/la.pet/README.md"],
      ["module:la.pet"], ["daemon", "shell"])
check("wpf readme rebuilds shell", ["wpf/README.md"],
      ["shell"], ["daemon", "module:la.pet"])
check("workflow change builds all",
      [".github/workflows/build-wpf.yml"],
      ["daemon", "shell", "module:la.pet"], [])
check("version config builds all",
      ["deploy/component-versions.json"],
      ["daemon", "shell", "module:la.pet"], [])
check("unknown path builds all", ["ahk/launcher.ahk"],
      ["daemon", "shell", "module:la.pet"], [])
check("unknown module builds all", ["modules/la.new/X.cs"],
      ["daemon", "shell", "module:la.pet"], [])
check("go test only repack", ["go/internal/daemon/policy_test.go"],
      [], ["daemon", "shell", "module:la.pet"])
check("wpf test only repack", ["wpf/tests/Laplaya.Wpf.Tests/PetTests.cs"],
      [], ["daemon", "shell", "module:la.pet"])
check("pet+daemon", ["modules/la.pet/PetModule.cs", "go/main.go"],
      ["daemon", "module:la.pet"], ["shell"])
check("empty repack", [], [], ["daemon", "shell", "module:la.pet"])
# publish mode: module-only never bumps the snapshot;
# anything touching daemon/shell (or nothing) does.
check("pet+docs still module channel",
      ["modules/la.pet/PetWindow.cs", "docs/la-pet.md"],
      ["module:la.pet"], ["daemon", "shell"],
      mode="module-channel")
check("pet+shell snapshot",
      ["modules/la.pet/PetWindow.cs", "wpf/Hub/X.cs"],
      ["shell", "module:la.pet"], ["daemon"],
      mode="snapshot")
check("docs only snapshot", ["docs/module-feed.md"],
      [], ["daemon", "shell", "module:la.pet"],
      mode="snapshot")
# core-extraction step 3 publish proof: per-module
# *Commands definitions are module-owned now, so a
# commands-only tweak in one module selects
# module-channel, no snapshot
got = select(["modules/la.trackist/TrackistCommands.cs"],
             ["la.pet", "la.trackist"])
assert got["build"] == ["module:la.trackist"], got
assert got["publish_mode"] == "module-channel", got
print("ok commands tweak module channel")
# core-extraction step 4 publish proof: irc domain
# is module-owned now, so an irc-domain-only tweak
# selects module-channel, no snapshot
got = select(["modules/la.irc/IrcFormat.cs"],
             ["la.pet", "la.irc"])
assert got["build"] == ["module:la.irc"], got
assert got["publish_mode"] == "module-channel", got
print("ok irc domain tweak module channel")
# core-extraction step 5 publish proof: midi
# domain is module-owned now, so a midi-domain
# tweak selects module-channel, no snapshot
got = select(["modules/la.midi/MidiScales.cs"],
             ["la.pet", "la.midi"])
assert got["build"] == ["module:la.midi"], got
assert got["publish_mode"] == "module-channel", got
print("ok midi domain tweak module channel")
print("select_components: all ok")
