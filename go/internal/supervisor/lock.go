package supervisor

// Single-instance lock, cross-session (dec 30 2026).
//
// The windows build used a Local\ mutex, which is
// per-session: a launch verb run from another session
// (ssh services session, a scheduled task, a second
// logon) could not see the console supervisor, spawned
// a second supervisor in its own session, and the two
// fought over desired state -- the session-0 instance
// translated a stale quit heartbeat over a launch
// flip and stopped the daemon. A lock file in the
// cache dir is visible from every session; the pid
// inside plus exe identity says whether it is live.
//
// Identity: pid alive and, when the image path is
// known, its base name contains "supervisor"
// (casu-supervisor.exe; test binaries too). A lock
// naming a dead pid or a reused pid running something
// else is stale and the next start clears it -- a
// crashed supervisor must not block its replacement.

import (
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

func lockPath(cacheDir string) string {
	return filepath.Join(cacheDir,
		"casu-supervisor.lock")
}

func lockPid(cacheDir string) (int, bool) {
	b, err := os.ReadFile(lockPath(cacheDir))
	if err != nil {
		return 0, false
	}
	pid, err := strconv.Atoi(strings.TrimSpace(string(b)))
	if err != nil || pid <= 0 {
		return 0, false
	}
	return pid, true
}

// supervisorRunning: a live supervisor holds the lock,
// in any session. the legacy per-session mutex probe
// covers a pre-lock-file supervisor still running in
// this session during the transition.
func supervisorRunning(cacheDir string) bool {
	if supervisorRunningLegacy() {
		return true
	}
	pid, ok := lockPid(cacheDir)
	if !ok {
		return false
	}
	if pid == os.Getpid() {
		return true
	}
	path, alive := processExe(pid)
	if !alive {
		return false
	}
	if path != "" && !strings.Contains(
		strings.ToLower(filepath.Base(path)),
		"supervisor") {
		return false // pid reused by something else
	}
	return true
}

func acquireSingleInstance(cacheDir string) bool {
	_ = os.MkdirAll(cacheDir, 0o755)
	if supervisorRunning(cacheDir) {
		return false
	}
	// clear a stale lock by renaming it aside: only
	// one racer wins the rename, so nobody deletes a
	// lock another starter just created.
	if _, ok := lockPid(cacheDir); ok {
		stale := lockPath(cacheDir) + ".stale." +
			strconv.Itoa(os.Getpid())
		if err := os.Rename(lockPath(cacheDir),
			stale); err != nil {
			// another starter cleared/claimed it;
			// the exclusive create below decides.
		} else {
			_ = os.Remove(stale)
		}
	} else {
		// unreadable/garbage lock file: same rename
		// discipline, ignore absence.
		stale := lockPath(cacheDir) + ".stale." +
			strconv.Itoa(os.Getpid())
		if err := os.Rename(lockPath(cacheDir),
			stale); err == nil {
			_ = os.Remove(stale)
		}
	}
	f, err := os.OpenFile(lockPath(cacheDir),
		os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o644)
	if err != nil {
		return false
	}
	_, _ = f.WriteString(strconv.Itoa(os.Getpid()))
	_ = f.Close()
	return true
}

func releaseSingleInstance(cacheDir string) {
	// only our own lock: a successor may already hold
	// a fresh one if we were declared stale.
	if pid, ok := lockPid(cacheDir); ok &&
		pid == os.Getpid() {
		_ = os.Remove(lockPath(cacheDir))
	}
}
