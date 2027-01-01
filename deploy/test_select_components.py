#!/usr/bin/env python3
"""tests for deploy/select_components.py selective ci."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from select_components import select

MODS = ["la.pet"]


def check(name, changed, build, carry, mode=None,
          artifacts=None):
    got = select(changed, MODS,
                 {} if artifacts is None else artifacts)
    assert got["build"] == build, (name, got)
    assert got["carry"] == carry, (name, got)
    if mode is None:
        mode = ("component-channel" if build and all(
            c.startswith(("module:", "artifact:"))
            for c in build)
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
# a pet-domain tweak selects component-channel, no snapshot
check("pet brain tweak component channel",
      ["modules/la.pet/PetForms.cs"],
      ["module:la.pet"], ["daemon", "shell"],
      mode="component-channel")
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
check("pet+docs still component channel",
      ["modules/la.pet/PetWindow.cs", "docs/la-pet.md"],
      ["module:la.pet"], ["daemon", "shell"],
      mode="component-channel")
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
# component-channel, no snapshot
got = select(["modules/la.trackist/TrackistCommands.cs"],
             ["la.pet", "la.trackist"], {})
assert got["build"] == ["module:la.trackist"], got
assert got["publish_mode"] == "component-channel", got
print("ok commands tweak component channel")
# core-extraction step 4 publish proof: irc domain
# is module-owned now, so an irc-domain-only tweak
# selects component-channel, no snapshot
got = select(["modules/la.irc/IrcFormat.cs"],
             ["la.pet", "la.irc"], {})
assert got["build"] == ["module:la.irc"], got
assert got["publish_mode"] == "component-channel", got
print("ok irc domain tweak component channel")
# core-extraction step 5 publish proof: midi
# domain is module-owned now, so a midi-domain
# tweak selects component-channel, no snapshot
got = select(["modules/la.midi/MidiScales.cs"],
             ["la.pet", "la.midi"], {})
assert got["build"] == ["module:la.midi"], got
assert got["publish_mode"] == "component-channel", got
print("ok midi domain tweak component channel")
# declared artifacts (docs/module-feed.md): artifact
# inputs own their paths -- precedence over the daemon
# go/** generic rule, component-channel publish when
# only artifacts/modules changed, carry otherwise.
import artifact_decls

ARTS = artifact_decls.declarations({"components": {
    "artifact:deck-auth": {
        "base": "0.1",
        "inputs": ["go/cmd/deck-auth",
                   "go/internal/authclient"],
        "excludes": ["go/cmd/deck-auth/**/*_test.go",
                     "go/internal/authclient/**/*_test.go"],
        "build": {"argv": ["go", "build"]},
        "outputs": [{"src": "deck-auth.exe",
                     "dest": "deck-auth.exe"}],
    }}})
check("artifact input is not daemon",
      ["go/internal/authclient/authclient.go"],
      ["artifact:deck-auth"],
      ["daemon", "shell", "module:la.pet"],
      mode="component-channel", artifacts=ARTS)
check("artifact cmd input",
      ["go/cmd/deck-auth/main.go"],
      ["artifact:deck-auth"],
      ["daemon", "shell", "module:la.pet"],
      mode="component-channel", artifacts=ARTS)
check("artifact test only repack",
      ["go/internal/authclient/authclient_test.go"],
      [], ["daemon", "shell", "module:la.pet",
           "artifact:deck-auth"],
      artifacts=ARTS)
check("artifact+module channel",
      ["go/cmd/deck-auth/main.go",
       "modules/la.pet/PetWindow.cs"],
      ["module:la.pet", "artifact:deck-auth"],
      ["daemon", "shell"],
      mode="component-channel", artifacts=ARTS)
check("artifact+daemon snapshot",
      ["go/cmd/deck-auth/main.go", "go/main.go"],
      ["daemon", "artifact:deck-auth"],
      ["shell", "module:la.pet"],
      mode="snapshot", artifacts=ARTS)
check("workflow builds artifacts too",
      [".github/workflows/build-wpf.yml"],
      ["daemon", "shell", "module:la.pet",
       "artifact:deck-auth"], [],
      artifacts=ARTS)
check("artifact helper builds all",
      ["deploy/build_artifacts.py"],
      ["daemon", "shell", "module:la.pet",
       "artifact:deck-auth"], [],
      artifacts=ARTS)
# the real declaration file loads and selects deck-auth
real = select(["go/internal/authclient/authclient.go"],
              MODS)
assert real["build"] == ["artifact:deck-auth"], real
assert real["publish_mode"] == "component-channel", real
print("ok real declaration selects artifact only")
# declared module inputs: legacy pre-extraction shell
# paths count in the module's version counter, so
# they rebuild the module as well as the shell --
# carrying it fails the publish gate on the moved
# stamp (main run 633, logos toast route).
got = select(["wpf/MainWindow.Toasts.cs"],
             ["la.toasts"], {})
assert got["build"] == ["shell", "module:la.toasts"], got
assert got["publish_mode"] == "snapshot", got
print("ok legacy toasts input rebuilds shell+la.toasts")
got = select(["wpf/MainWindow.Cast.cs",
              "wpf/MainWindow.Screenshots.cs"],
             ["la.cast", "la.screenshots"], {})
assert got["build"] == ["shell", "module:la.cast",
                        "module:la.screenshots"], got
print("ok legacy cast/screenshots inputs rebuild modules")
print("select_components: all ok")
