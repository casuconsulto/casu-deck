package daemon

// daemon lifecycle evidence (oz dec 14 2026: "why did the
// daemon restart so many times" -- nobody could answer,
// because a restart left almost no trace: boot had no reason,
// exit had no uptime, a panic went to a stderr nobody was
// capturing, and a duplicate spawn looked exactly like a
// restart). now every boot/exit/duplicate is one greppable
// log line + one jsonl event, and the previous boot record
// says whether the last daemon exited cleanly or vanished
// (crash / kill / power), which is the restart-frequency
// answer at a glance. laplaya-daemon-boots.jsonl in cache_dir
// is the history; laplaya-daemon-boot.json is the latest boot.

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"runtime/debug"
	"strings"
	"time"

	"laplaya/internal/config"
)

type bootRecord struct {
	BootID     string `json:"boot_id"`
	PID        int    `json:"pid"`
	Reason     string `json:"reason"`     // why this boot: wpf-autolaunch | wpf-restart | manual | tui | ...
	SpawnedBy  string `json:"spawned_by"` // wpf | tui | manual
	StartedAt  string `json:"started_at"` // rfc3339 utc
	LastSeenAt string `json:"last_seen_at"`
	EndedAt    string `json:"ended_at,omitempty"`    // empty = still running, or died uncleanly
	ExitReason string `json:"exit_reason,omitempty"` // protocol-shutdown:* | signal:* | panic:*
	UptimeSecs int64  `json:"uptime_secs,omitempty"`
}

func bootRecordPath(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "laplaya-daemon-boot.json")
}

func bootHistoryPath(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "laplaya-daemon-boots.jsonl")
}

// bootReason: spawner names itself via env so "who restarted
// the daemon" is data, not archaeology. bare double-click /
// terminal = manual.
func bootReason() (reason, spawnedBy string) {
	reason = strings.TrimSpace(os.Getenv("LAPLAYA_BOOT_REASON"))
	spawnedBy = strings.TrimSpace(os.Getenv("LAPLAYA_SPAWNED_BY"))
	if reason == "" {
		reason = "manual"
	}
	if spawnedBy == "" {
		spawnedBy = "manual"
	}
	return reason, spawnedBy
}

func readBootRecord(cfg *config.Config) *bootRecord {
	b, err := os.ReadFile(bootRecordPath(cfg))
	if err != nil {
		return nil
	}
	var rec bootRecord
	if json.Unmarshal(b, &rec) != nil || rec.BootID == "" {
		return nil
	}
	return &rec
}

func writeBootRecord(cfg *config.Config, rec *bootRecord) {
	b, _ := json.Marshal(rec)
	_ = writeFileAtomic(bootRecordPath(cfg), b)
}

// appendBootEvent: one json object per line, boot/exit/
// duplicate/unclean-previous. the wpf log viewer renders
// these as prominent markers; grep answers restart counts.
func appendBootEvent(cfg *config.Config, event string, rec *bootRecord, extra map[string]any) {
	m := map[string]any{
		"event": event, "at": time.Now().UTC().Format("2006-01-02T15:04:05.000Z"),
		"boot_id": rec.BootID, "pid": rec.PID, "reason": rec.Reason,
		"spawned_by": rec.SpawnedBy, "started_at": rec.StartedAt,
	}
	if rec.EndedAt != "" {
		m["ended_at"] = rec.EndedAt
		m["exit_reason"] = rec.ExitReason
		m["uptime_secs"] = rec.UptimeSecs
	}
	for k, v := range extra {
		m[k] = v
	}
	b, _ := json.Marshal(m)
	f, err := os.OpenFile(bootHistoryPath(cfg),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err == nil {
		f.Write(append(b, '\n'))
		f.Close()
	}
}

// previousBootVerdict: what the last boot record proves.
// clean = it wrote its own exit. unclean = record left open:
// crash, process kill, or power loss -- never a graceful
// restart, because graceful paths mark the record.
func previousBootVerdict(prev *bootRecord) string {
	if prev == nil {
		return "none"
	}
	if prev.EndedAt != "" {
		return "clean"
	}
	return "unclean"
}

func (rt *runtime) recordBoot() {
	cfg, st := rt.cfg, rt.st
	reason, spawnedBy := bootReason()
	st.bootReason = reason
	now := time.Now().UTC()
	rec := &bootRecord{
		BootID: st.bootID, PID: os.Getpid(), Reason: reason,
		SpawnedBy: spawnedBy, StartedAt: now.Format("2006-01-02T15:04:05.000Z"),
		LastSeenAt: now.Format("2006-01-02T15:04:05.000Z"),
	}
	prev := readBootRecord(cfg)
	switch previousBootVerdict(prev) {
	case "clean":
		Log(cfg, fmt.Sprintf("boot: previous daemon boot_id=%s exited cleanly (%s, uptime %ds)",
			prev.BootID, prev.ExitReason, prev.UptimeSecs))
	case "unclean":
		// the smoking gun for real restarts: last daemon never
		// wrote an exit. last_seen bounds when it vanished.
		Log(cfg, fmt.Sprintf("boot: WARNING previous daemon boot_id=%s pid=%d reason=%s started %s last seen %s and never exited cleanly -- crash, process kill, or power loss",
			prev.BootID, prev.PID, prev.Reason, prev.StartedAt, prev.LastSeenAt))
		appendBootEvent(cfg, "previous-unclean", prev, nil)
	}
	rt.boot = rec
	writeBootRecord(cfg, rec)
	appendBootEvent(cfg, "boot", rec, nil)
	Log(cfg, fmt.Sprintf("boot: daemon boot_id=%s pid=%d reason=%s spawned_by=%s",
		rec.BootID, rec.PID, rec.Reason, rec.SpawnedBy))
}

// recordDuplicateSpawn: port already bound = a daemon is
// already running and this spawn was redundant. logged as
// its own event and deliberately does NOT overwrite the boot
// record -- the running daemon's epoch stays authoritative.
// (pre-fix, a wedged-but-alive daemon + probe timeout made
// wpf spawn duplicates that exited instantly, which read as
// "the daemon keeps restarting" in the log.)
func recordDuplicateSpawn(cfg *config.Config, bootID string, port int, err error) {
	reason, spawnedBy := bootReason()
	rec := &bootRecord{BootID: bootID, PID: os.Getpid(),
		Reason: reason, SpawnedBy: spawnedBy,
		StartedAt: time.Now().UTC().Format("2006-01-02T15:04:05.000Z")}
	Log(cfg, fmt.Sprintf("boot: duplicate spawn refused: control port %d already bound (daemon already running), this pid=%d reason=%s spawned_by=%s exiting without touching the running daemon: %v",
		port, rec.PID, reason, spawnedBy, err))
	appendBootEvent(cfg, "duplicate-spawn", rec,
		map[string]any{"port": port})
}

// recordExit: every graceful exit path lands here exactly
// once, with reason + uptime. if this line is missing after
// a boot line, the daemon died uncleanly -- that asymmetry
// is the whole diagnostic.
func (rt *runtime) recordExit(reason string) {
	if rt.boot == nil || rt.boot.EndedAt != "" {
		return
	}
	now := time.Now().UTC()
	rt.boot.EndedAt = now.Format("2006-01-02T15:04:05.000Z")
	rt.boot.ExitReason = reason
	rt.boot.UptimeSecs = int64(time.Since(rt.t0).Seconds())
	writeBootRecord(rt.cfg, rt.boot)
	appendBootEvent(rt.cfg, "exit", rt.boot, nil)
	Log(rt.cfg, fmt.Sprintf("exit: daemon boot_id=%s pid=%d reason=%s uptime=%ds",
		rt.boot.BootID, rt.boot.PID, reason, rt.boot.UptimeSecs))
}

// touchBootRecord: last_seen heartbeat (throttled by caller)
// so an unclean death is bounded in time.
func (rt *runtime) touchBootRecord() {
	if rt.boot == nil || rt.boot.EndedAt != "" {
		return
	}
	rt.boot.LastSeenAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
	writeBootRecord(rt.cfg, rt.boot)
}

// guard runs a daemon goroutine with panic capture: pre-fix
// any panic (poll, stream producer plumbing, protocol
// handler) killed the process with the stack going to a
// stderr the wpf spawn discarded -- a silent restart with
// zero evidence. now: stack in the daemon log, exit marked
// panic:<where>, code 2. process still dies (a half-dead
// daemon pretending to work is worse), but it leaves a body.
func (rt *runtime) guard(where string, fn func()) {
	go func() {
		if rt.guardRun(where, fn) {
			os.Exit(2)
		}
	}()
}

// guardRun is guard's synchronous core, split so the
// kill test can panic a guarded boundary in-process
// and read the entry back: true = panicked, entry
// written, exit marked panic:<where>; the caller
// decides the process exit.
func (rt *runtime) guardRun(where string,
	fn func()) (panicked bool) {
	defer func() {
		if r := recover(); r != nil {
			LogPanic(rt.cfg, where, "fatal", r,
				debug.Stack())
			rt.recordExit("panic:" + where)
			panicked = true
		}
	}()
	fn()
	return false
}
