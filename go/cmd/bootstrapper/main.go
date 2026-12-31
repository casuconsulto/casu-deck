// casu-deck.exe bootstrapper (oz dec 26 2026: "use the
// runtime as a dependency and have casu-deck attempt to
// find it, and, if it fails, simply install it locally").
//
// the shell (casu-deck-shell.exe) publishes
// framework-dependent single-file: app dlls only, no
// bundled .net runtime. self-contained re-shipped ~60mb
// of runtime inside every 68mb shell download, many
// times a day, over metered mirror egress and slow wifi.
// now the shell component is this tiny launcher + the
// fx-dependent shell + the laplaya-wpf alias stub.
//
// launch contract, unchanged from outside: everything
// that ever launched casu-deck.exe (run key, watchdog,
// shortcuts, staged updater, shell handoff) still does.
// this process:
//  1. finds a .net 8 windowsdesktop runtime: DOTNET_ROOT,
//     the local install beside this exe (dotnet\), then
//     the usual machine/per-user roots.
//  2. none found: downloads the pinned official
//     windowsdesktop runtime zip from microsoft,
//     sha512-verifies it, extracts it locally beside
//     this exe as dotnet\ (no admin, no system change).
//     one time, ~70mb; every shell update after is
//     app-only.
//  3. launches casu-deck-shell.exe beside it with the
//     same args, DOTNET_ROOT set when the local install
//     is the one in use, waits, exits with its code.
//     waiting matters: the overlap shell handoff and
//     the staged updater both watch this pid for
//     "new shell died instantly" -- exiting early would
//     read as a dead shell and roll back a good update.
//
// supervisor cutover (dec 28 2026): with [hub]
// supervisor_enabled=true an ordinary launch delegates
// to casu-supervisor.exe first (supervisor.go): the
// supervisor starts if needed, owns shell+daemon
// lifecycle (shell keeps its tray; supervisor tray is
// rescue-only), and launching flips desired to
// running: launch is explicit user intent and
// resurrects a quit deck (oz dec 30 2026).
// handoff successors and the staged updater still
// launch the shell here, supervised when the
// supervisor owns lifecycle.
//
// failure is named, never silent: casu-deck-bootstrapper
// .log beside the exe + a message box (this is a gui
// subsystem binary; there is no console to print to).
package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"time"
)

const shellExeName = "casu-deck-shell.exe"
const localRuntimeDirName = "dotnet"
const logName = "casu-deck-bootstrapper.log"

func main() { os.Exit(run(os.Args[1:])) }

func run(args []string) int {
	self, err := os.Executable()
	if err != nil {
		return fail("", "cannot locate own exe: "+err.Error())
	}
	dir := filepath.Dir(self)
	shell := filepath.Join(dir, shellExeName)
	if _, err := os.Stat(shell); err != nil {
		return fail(dir, shellExeName+" not found beside "+
			"the bootstrapper in "+dir+
			" (incomplete install/update; nothing launched)")
	}

	action := delegateToSupervisor(dir, args)
	if action == actionDelegated {
		return 0
	}

	root, source, err := ensureRuntime(dir)
	if err != nil {
		return fail(dir, "could not find or install the "+
			".net 8 desktop runtime: "+err.Error())
	}
	logLine(dir, fmt.Sprintf("runtime %s (%s); launching %s %v",
		root, source, shellExeName, args))

	cmd := exec.Command(shell, args...)
	cmd.Dir = dir
	cmd.Stdin, cmd.Stdout, cmd.Stderr =
		os.Stdin, os.Stdout, os.Stderr
	cmd.Env = childEnv(os.Environ(), root, source)
	if action == actionLaunchShellSupervised {
		cmd.Env = supervisedEnv(cmd.Env)
	}
	if err := cmd.Run(); err != nil {
		if ee, ok := err.(*exec.ExitError); ok {
			return ee.ExitCode()
		}
		return fail(dir, "launching "+shellExeName+
			" failed: "+err.Error())
	}
	return 0
}

// childEnv: DOTNET_ROOT only when the runtime in use is
// our local install (or an inherited DOTNET_ROOT we
// validated). a system runtime needs no env -- the
// apphost finds it the standard way, and pinning
// DOTNET_ROOT at it would shadow a future system
// upgrade for every child process.
func childEnv(env []string, root, source string) []string {
	// source carries the version ("local install 8.0.34")
	if !strings.HasPrefix(source, sourceLocal) &&
		!strings.HasPrefix(source, sourceEnv) {
		return env
	}
	out := make([]string, 0, len(env)+1)
	for _, kv := range env {
		if len(kv) >= 12 && kv[:12] == "DOTNET_ROOT=" {
			continue
		}
		out = append(out, kv)
	}
	return append(out, "DOTNET_ROOT="+root)
}

func fail(dir, msg string) int {
	if dir != "" {
		logLine(dir, "FAILED: "+msg)
	}
	messageBox("casu-deck", msg+"\n\nlog: "+
		filepath.Join(dir, logName))
	return 2
}

func logLine(dir, msg string) {
	f, err := os.OpenFile(filepath.Join(dir, logName),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err != nil {
		return
	}
	defer f.Close()
	fmt.Fprintf(f, "[%s] %s\n",
		time.Now().Format("2006-01-02 15:04:05"), msg)
}
