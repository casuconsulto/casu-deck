#!/usr/bin/env python3
"""tests for deploy/select_components.py selective ci."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from select_components import select

MODS = ["la.pet"]


def check(name, changed, build, carry):
    got = select(changed, MODS)
    assert got["build"] == build, (name, got)
    assert got["carry"] == carry, (name, got)
    print("ok", name)


check("pet only", ["modules/la.pet/PetWindow.cs"],
      ["module:la.pet"], ["daemon", "shell"])
check("daemon only", ["go/internal/daemon/policy.go"],
      ["daemon"], ["shell", "module:la.pet"])
check("shell only", ["wpf/Hub/OptionsWindow.cs"],
      ["shell"], ["daemon", "module:la.pet"])
check("contracts rebuild shell+modules",
      ["wpf/CasuDeck.Contracts/ModuleHost.cs"],
      ["shell", "module:la.pet"], ["daemon"])
check("core rebuild shell+modules",
      ["wpf/Laplaya.Core/Pet/PetForms.cs"],
      ["shell", "module:la.pet"], ["daemon"])
check("docs repack only", ["docs/module-feed.md", "README.md"],
      [], ["daemon", "shell", "module:la.pet"])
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
check("wpf test only repack", ["wpf/tests/Laplaya.Core.Tests/PetTests.cs"],
      [], ["daemon", "shell", "module:la.pet"])
check("pet+daemon", ["modules/la.pet/PetModule.cs", "go/main.go"],
      ["daemon", "module:la.pet"], ["shell"])
check("empty repack", [], [], ["daemon", "shell", "module:la.pet"])
print("select_components: all ok")
