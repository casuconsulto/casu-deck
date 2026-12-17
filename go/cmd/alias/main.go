// laplaya-wpf.exe transition alias (oz dec 16 22:38 cst
// rename; dec 16 22:45 stub): pre-rename updaters hardcode
// the staged-exe name laplaya-wpf.exe and old shortcuts
// point at it. shipping a second identical 164mb shell
// doubled the update zip to 144mb and downloads started
// dying mid-body (builds 114/115, identical truncation),
// so the alias is this tiny forwarder instead: exec
// casu-deck.exe beside it with the same args (including
// --apply-update, which the staged casu-deck.exe beside
// it handles), wait, exit with its code. no casu-deck.exe
// beside it = honest nonzero exit, nothing launched.
package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
)

func main() {
	self, err := os.Executable()
	if err != nil {
		fmt.Fprintln(os.Stderr, "laplaya-wpf alias:", err)
		os.Exit(2)
	}
	dir := filepath.Dir(self)
	deck := filepath.Join(dir, "casu-deck.exe")
	if _, err := os.Stat(deck); err != nil {
		fmt.Fprintln(os.Stderr,
			"laplaya-wpf alias: casu-deck.exe not found beside it in", dir)
		os.Exit(2)
	}
	cmd := exec.Command(deck, os.Args[1:]...)
	cmd.Dir = dir
	cmd.Stdin, cmd.Stdout, cmd.Stderr = os.Stdin, os.Stdout, os.Stderr
	if err := cmd.Run(); err != nil {
		if ee, ok := err.(*exec.ExitError); ok {
			os.Exit(ee.ExitCode())
		}
		fmt.Fprintln(os.Stderr, "laplaya-wpf alias:", err)
		os.Exit(2)
	}
}
