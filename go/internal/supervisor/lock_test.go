package supervisor

import (
	"os"
	"strconv"
	"testing"
)

// cross-session single instance (dec 30 2026): the
// lock file is the truth every session can see; a
// second acquire refuses, release frees, a stale lock
// (dead pid) clears instead of blocking forever.
func TestSingleInstanceLockFile(t *testing.T) {
	dir := t.TempDir()
	if supervisorRunning(dir) {
		t.Fatal("empty dir reads running")
	}
	if !acquireSingleInstance(dir) {
		t.Fatal("first acquire refused")
	}
	if !supervisorRunning(dir) {
		t.Fatal("held lock does not read running")
	}
	if acquireSingleInstance(dir) {
		t.Fatal("second acquire succeeded")
	}
	releaseSingleInstance(dir)
	if supervisorRunning(dir) {
		t.Fatal("released lock still reads running")
	}
	// stale lock from a dead pid clears.
	if err := os.WriteFile(lockPath(dir),
		[]byte(strconv.Itoa(1<<30)), 0o644); err != nil {
		t.Fatal(err)
	}
	if supervisorRunning(dir) {
		t.Fatal("dead-pid lock reads running")
	}
	if !acquireSingleInstance(dir) {
		t.Fatal("acquire past stale lock refused")
	}
	releaseSingleInstance(dir)
}
