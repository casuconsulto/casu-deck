package daemon

// remote diagnostics (oz dec 16 2026 ~00:28 cst: "query
// errors remotely without describing"). __diagnostics from
// mcp is read-only and oz authorized querying, so it never
// gates behind an approval card -- but it is audited
// (requested + executed) and the payload is redacted before
// it leaves the machine: no token/passcode/bearer/api-key
// values, no url query strings, no C:\Users\<name>. remote
// origin (oz's /remote/ page) is refused: diagnostics carry
// log tails, that surface is mcp/local only. the local
// protocol verb `diagnostics` returns the same payload
// directly. schema casu-deck-diagnostics/v1, marshaled
// payload trimmed to <=80KB (truncated:true when trimmed).
//
// the wpf shell writes cache_dir/casu-deck-shell.json on
// startup, hotkey rebind, and ~15s (throttled status poll);
// the daemon reads it for shell version/build/hotkeys and
// the wpf/update log paths. missing/stale shell is data
// (present:false / stale:true), never an error. the same
// heartbeat arms the shell watchdog (watchdog.go).

import (
	"encoding/json"
	"fmt"
	"io"
	"net/url"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"

	"laplaya/internal/logia"
)

const (
	diagnosticsSchema    = "casu-deck-diagnostics/v1"
	diagnosticsBudget    = 79000 // <=80KB with result envelope room
	shellStateFileName   = "casu-deck-shell.json"
	shellStaleAfterSecs  = 60 // shell writes ~15s; 4 missed = stale
	logTailWindowBytes   = 256 << 10
	logLineCapRunes      = 2000
	recentErrorsCap      = 50
	diagnosticsLogCap    = 200
	diagnosticsAuditCap  = 100
	diagnosticsBootsTail = 5
)

type diagnosticsArgs struct {
	LogLines   *int          `json:"log_lines"`
	AuditLimit *int          `json:"audit_limit"`
	ErrorsOnly bool          `json:"errors_only"`
	LogSince   *logia.Cursor `json:"log_since"`
	logLines   int
	auditLimit int
}

func parseDiagnosticsArgs(raw json.RawMessage) (diagnosticsArgs, error) {
	a := diagnosticsArgs{logLines: 60, auditLimit: 30}
	if len(raw) > 0 && string(raw) != "null" {
		if err := json.Unmarshal(raw, &a); err != nil {
			return a, fmt.Errorf("diagnostics args are not valid json: %w", err)
		}
	}
	if a.LogLines != nil {
		a.logLines = *a.LogLines
	}
	if a.AuditLimit != nil {
		a.auditLimit = *a.AuditLimit
	}
	if a.logLines < 0 {
		a.logLines = 0
	}
	if a.logLines > diagnosticsLogCap {
		a.logLines = diagnosticsLogCap
	}
	if a.auditLimit < 0 {
		a.auditLimit = 0
	}
	if a.auditLimit > diagnosticsAuditCap {
		a.auditLimit = diagnosticsAuditCap
	}
	return a, nil
}

// applyDiagnostics is the __diagnostics / diagnostics gate,
// called from apply. mcp executes at once (no card), remote
// is refused, local uses the plain `diagnostics` verb.
func (rt *runtime) applyDiagnostics(c Cmd) map[string]any {
	if c.Cmd == "diagnostics" {
		if c.Origin == "mcp" || c.Origin == "remote" {
			return rt.refuseDiagnostics(c,
				"diagnostics is local-only; mcp uses __diagnostics")
		}
		args, err := parseDiagnosticsArgs(c.Args)
		if err != nil {
			return map[string]any{"ok": false, "error": err.Error()}
		}
		return map[string]any{"ok": true,
			"diagnostics": rt.buildDiagnostics(args)}
	}
	// __diagnostics
	switch c.Origin {
	case "mcp":
		args, err := parseDiagnosticsArgs(c.Args)
		if err != nil {
			return rt.refuseDiagnostics(c, err.Error())
		}
		id := rt.dialogueID(c)
		rt.audit("requested", id, c.Origin, "diagnostics",
			"__diagnostics", "mcp request: __diagnostics", nil)
		payload := rt.buildDiagnostics(args)
		rt.audit("executed", id, c.Origin, "diagnostics",
			"__diagnostics", "mcp request: __diagnostics",
			map[string]any{"decision": "yes"})
		result := answerResult(id, "diagnostics", "yes", "", "",
			nil, true, "auto")
		result["diagnostics"] = payload
		rt.postResult(id, c.Origin, result)
		Log(rt.cfg, "mcp diagnostics executed ("+id+")")
		return map[string]any{"ok": true, "diagnostics": payload}
	case "remote":
		return rt.refuseDiagnostics(c,
			"diagnostics is mcp/local only")
	default:
		return map[string]any{"ok": false,
			"error": "__diagnostics is mcp-only; local verb is diagnostics"}
	}
}

func (rt *runtime) refuseDiagnostics(c Cmd, reason string) map[string]any {
	id := rt.dialogueID(c)
	rt.audit("requested", id, c.Origin, "diagnostics", c.Cmd,
		"diagnostics request: "+c.Cmd, nil)
	rt.audit("denied", id, c.Origin, "diagnostics", c.Cmd,
		"diagnostics request: "+c.Cmd,
		map[string]any{"decision": "no", "text": reason})
	// postResult only posts for mcp origin with an id; a
	// remote refusal is audited + logged, nothing waits on it.
	rt.postResult(id, c.Origin,
		answerResult(id, "diagnostics", "no", "", reason, nil, false, "auto"))
	Log(rt.cfg, "diagnostics refused: "+c.Cmd+" origin="+c.Origin+
		" ("+reason+")")
	return map[string]any{"ok": false, "error": reason}
}

// shellStateFile is casu-deck-shell.json as written by wpf
// (Laplaya.Core ShellState). wpf_log_path / update_log_path
// are consumed here to tail those logs; they are never
// echoed into the payload (paths carry the user name).
type shellStateFile struct {
	Version string `json:"version"`
	// Build is the legacy-named feed snapshot; Snapshot is
	// the same number under its honest name.
	// ComponentBuild is the shell's own build counter
	// (per-artifact versioning, docs/module-feed.md).
	Build             int      `json:"build"`
	Snapshot          int      `json:"snapshot"`
	ComponentBuild    int      `json:"component_build"`
	PID               int      `json:"pid"`
	StartedAt         string   `json:"started_at"`
	UpdatedAt         string   `json:"updated_at"`
	HotkeysRegistered int      `json:"hotkeys_registered"`
	HotkeysTotal      int      `json:"hotkeys_total"`
	HotkeyFailures    []string         `json:"hotkey_failures"`
	Binds             []shellBindState `json:"binds"`
	UpdatesEnabled    *bool    `json:"updates_enabled"`
	// State: running|exiting (clean-exit marker; watchdog
	// never resurrects exiting). ExePath is the watchdog
	// relaunch target, never echoed (user name in path).
	State         string `json:"state"`
	// ExitReason: quit|kill|handoff (supervisor slice
	// 1); "" on pre-supervisor builds.
	ExitReason    string `json:"exit_reason"`
	ExePath       string `json:"exe_path"`
	WpfLogPath    string `json:"wpf_log_path"`
	UpdateLogPath string `json:"update_log_path"`
	// passkey provider diagnostics (oz dec 18 2026):
	// windows build+ubr, webauthn api, plugin
	// authenticators registered/enabled. names only.
	WindowsBuild   string   `json:"windows_build"`
	WindowsUBR     int      `json:"windows_ubr"`
	WebAuthnAPI    int      `json:"webauthn_api"`
	PasskeyPlugins []string `json:"passkey_plugins"`
	// Modules: hot-swap tier 2 generations (oz go dec 19
	// 2026). id/version/generation/state/source label +
	// zombie generations + last error; never paths.
	Modules []shellModuleState `json:"modules"`
}

type shellModuleState struct {
	ID      string `json:"id"`
	Version string `json:"version"`
	// module's own build counter + history pointer
	Build             int    `json:"build"`
	HistoryURL        string `json:"history_url"`
	Generation        int    `json:"generation"`
	State             string `json:"state"`
	Source            string `json:"source"`
	LastError         string `json:"last_error"`
	ZombieGenerations []int  `json:"zombie_generations"`
	// OverlayElements + Dependencies: shell writes both
	// (contract v17/v16) but diagnostics dropped them, so
	// "is a tenant registered / is the brain up" was
	// unanswerable remotely (oz dec 27 2026 la.lay).
	OverlayElements []string               `json:"overlay_elements"`
	Dependencies    []shellDependencyState `json:"dependencies"`
}

type shellDependencyState struct {
	ID           string `json:"id"`
	State        string `json:"state"`
	Pid          int    `json:"pid"`
	Restarts     int    `json:"restarts"`
	LastExitCode *int   `json:"last_exit_code"`
	LastError    string `json:"last_error"`
}

// shellBindState: one resolved keybind (slug/action/
// display) as written by the shell. counts alone cannot
// answer "what chord is sem-lay on after ini overrides".
type shellBindState struct {
	Slug    string `json:"slug"`
	Action  string `json:"action"`
	Display string `json:"display"`
}

// readShellStateFile: raw shell heartbeat for diagnostics
// and the shell watchdog. present=false + err=nil =
// missing; present=false + err = unparseable.
func (rt *runtime) readShellStateFile() (shellStateFile, bool, error) {
	var sf shellStateFile
	b, err := os.ReadFile(filepath.Join(rt.cfg.CacheDir,
		shellStateFileName))
	if err != nil {
		return sf, false, nil
	}
	if err := json.Unmarshal(b, &sf); err != nil {
		return sf, false, err
	}
	return sf, true, nil
}

// readShellState: payload shell section + the log paths.
// missing/unparseable/stale are all reported, never errors.
func (rt *runtime) readShellState(now time.Time) (
	shell map[string]any, wpfLogPath, updateLogPath string) {
	shell = map[string]any{
		"present": false, "stale": false, "age_secs": nil,
		"version": "", "snapshot": 0, "component_build": 0,
		"pid": 0, "started_at": "",
		"updated_at":         "",
		"hotkeys_registered": 0, "hotkeys_total": 0,
		"hotkey_failures": []string{},
		"binds":           []map[string]any{},
		"updates_enabled": true,
		"state":           "",
		"exit_reason":     "",
		"watchdog":        rt.shellWatchdogStatus(),
		"crash_dumps":     []string{},
		"modules":         []map[string]any{},
	}
	sf, ok, parseErr := rt.readShellStateFile()
	if !ok {
		if parseErr != nil {
			shell["stale"] = true
			shell["note"] = "shell state file unparseable: " +
				parseErr.Error()
		} else {
			shell["note"] = "shell state file missing (" +
				shellStateFileName + "); shell not running or pre-diagnostics build"
		}
		return shell, "", ""
	}
	failures := sf.HotkeyFailures
	if failures == nil {
		failures = []string{}
	}
	shell["present"] = true
	shell["version"] = sf.Version
	// snapshot, never "build": the global number is the
	// feed snapshot id, not the shell's version.
	snapshot := sf.Snapshot
	if snapshot == 0 {
		snapshot = sf.Build
	}
	shell["snapshot"] = snapshot
	componentBuild := sf.ComponentBuild
	if componentBuild == 0 {
		componentBuild = componentBuildOf(sf.Version)
	}
	shell["component_build"] = componentBuild
	shell["pid"] = sf.PID
	shell["started_at"] = sf.StartedAt
	shell["updated_at"] = sf.UpdatedAt
	shell["hotkeys_registered"] = sf.HotkeysRegistered
	shell["hotkeys_total"] = sf.HotkeysTotal
	shell["hotkey_failures"] = failures
	binds := make([]map[string]any, 0, len(sf.Binds))
	for _, b := range sf.Binds {
		binds = append(binds, map[string]any{
			"slug": b.Slug, "action": b.Action,
			"display": b.Display,
		})
	}
	shell["binds"] = binds
	if sf.UpdatesEnabled != nil {
		shell["updates_enabled"] = *sf.UpdatesEnabled
	}
	shell["state"] = sf.State
	shell["exit_reason"] = sf.ExitReason
	if shell["state"] == "" {
		shell["state"] = "running" // pre-watchdog build
	}
	// crash dump names only (never paths): newest first,
	// beside the wpf log + WER's CrashDumps folder. a
	// native crash leaves one of these and no log line
	// beyond the CrashHook fault line.
	shell["crash_dumps"] = crashDumpNames(sf.WpfLogPath)
	modules := make([]map[string]any, 0, len(sf.Modules))
	for _, m := range sf.Modules {
		zombies := m.ZombieGenerations
		if zombies == nil {
			zombies = []int{}
		}
		modBuild := m.Build
		if modBuild == 0 {
			modBuild = componentBuildOf(m.Version)
		}
		overlay := m.OverlayElements
		if overlay == nil {
			overlay = []string{}
		}
		deps := make([]map[string]any, 0, len(m.Dependencies))
		for _, d := range m.Dependencies {
			deps = append(deps, map[string]any{
				"id": d.ID, "state": d.State,
				"pid": d.Pid, "restarts": d.Restarts,
				"last_exit_code": d.LastExitCode,
				"last_error":     d.LastError,
			})
		}
		modules = append(modules, map[string]any{
			"id": m.ID, "version": m.Version,
			"build": modBuild, "history_url": m.HistoryURL,
			"generation": m.Generation, "state": m.State,
			"source": m.Source, "last_error": m.LastError,
			"zombie_generations": zombies,
			"overlay_elements":   overlay,
			"dependencies":       deps,
		})
	}
	shell["modules"] = modules
	plugins := sf.PasskeyPlugins
	if plugins == nil {
		plugins = []string{}
	}
	shell["passkey"] = map[string]any{
		"windows_build": sf.WindowsBuild,
		"windows_ubr":   sf.WindowsUBR,
		"webauthn_api":  sf.WebAuthnAPI,
		"plugins":       plugins,
		// plugin passkey managers need 26100.6725+ (24h2)
		// or 26200.6725+ (25h2); below that bitwarden can
		// never appear in the picker, attachment or not.
		"plugin_min_ubr": 6725,
	}
	if updated, err := time.Parse(time.RFC3339, sf.UpdatedAt); err == nil {
		age := int64(now.Sub(updated).Seconds())
		if age < 0 {
			age = 0 // clock skew; a future stamp is not stale
		}
		shell["age_secs"] = age
		shell["stale"] = age > shellStaleAfterSecs
	} else {
		shell["stale"] = true
		shell["note"] = "shell updated_at unparseable: " + sf.UpdatedAt
	}
	return shell, sf.WpfLogPath, sf.UpdateLogPath
}

// tailLogWindow reads the last ~256KB of a log file and
// returns its lines (oldest first, per-line capped). a
// missing/unreadable file is an empty list + a note, never
// an error: diagnostics must answer precisely when things
// are broken. capped reports a line hit the per-line cap.
func tailLogWindow(path string) (lines []string, note string, capped bool) {
	lines = []string{}
	if path == "" {
		return lines, "log path unknown (no shell state)", false
	}
	f, err := os.Open(path)
	if err != nil {
		return lines, "missing: " + filepath.Base(path), false
	}
	defer f.Close()
	fi, err := f.Stat()
	if err != nil {
		return lines, "unreadable: " + filepath.Base(path), false
	}
	start := fi.Size() - logTailWindowBytes
	if start < 0 {
		start = 0
	}
	if _, err := f.Seek(start, io.SeekStart); err != nil {
		return lines, "unreadable: " + filepath.Base(path), false
	}
	b, err := io.ReadAll(io.LimitReader(f, logTailWindowBytes))
	if err != nil {
		return lines, "unreadable: " + filepath.Base(path), false
	}
	text := string(b)
	if start > 0 {
		// first line is a fragment of a line that started
		// before the window; drop it rather than present a
		// torn line as a whole one.
		if i := strings.IndexByte(text, '\n'); i >= 0 {
			text = text[i+1:]
		} else {
			return lines, "", false
		}
	}
	for _, line := range strings.Split(text, "\n") {
		line = strings.TrimRight(line, "\r")
		if line == "" {
			continue
		}
		if r := []rune(line); len(r) > logLineCapRunes {
			line = string(r[:logLineCapRunes]) + "…[line truncated]"
			capped = true
		}
		lines = append(lines, line)
	}
	return lines, "", capped
}

var diagErrorRe = regexp.MustCompile(
	`(?i)error|fail|exception|\b401\b|timeout|timed\s*out|refused|\bnre\b|nullreference`)

func isDiagErrorLine(line string) bool { return diagErrorRe.MatchString(line) }

// recentErrorsFrom extracts error lines across the log
// windows, cap 50. round-robin from each source's tail so
// one spammy source cannot evict every other source's most
// recent error; result is oldest-first within that merged
// recency order.
func recentErrorsFrom(windows map[string][]string,
	order []string) []map[string]any {
	perSource := map[string][]string{}
	for _, src := range order {
		for _, line := range windows[src] {
			if isDiagErrorLine(line) {
				perSource[src] = append(perSource[src], line)
			}
		}
	}
	picked := []map[string]any{} // newest-first while picking
	for len(picked) < recentErrorsCap {
		progressed := false
		for _, src := range order {
			errs := perSource[src]
			if len(errs) == 0 {
				continue
			}
			progressed = true
			picked = append(picked, map[string]any{
				"source": src, "line": errs[len(errs)-1]})
			perSource[src] = errs[:len(errs)-1]
			if len(picked) >= recentErrorsCap {
				break
			}
		}
		if !progressed {
			break
		}
	}
	out := make([]map[string]any, 0, len(picked))
	for i := len(picked) - 1; i >= 0; i-- {
		out = append(out, picked[i])
	}
	return out
}

func lastLines(lines []string, n int) []string {
	if n <= 0 {
		return []string{}
	}
	if len(lines) > n {
		lines = lines[len(lines)-n:]
	}
	out := make([]string, len(lines))
	copy(out, lines)
	return out
}

func apiHostOf(api string) string {
	if u, err := url.Parse(api); err == nil && u.Host != "" {
		return u.Host
	}
	// unparseable / schemeless: strip scheme, path, query by
	// hand so a query string can never ride along.
	s := api
	if i := strings.Index(s, "://"); i >= 0 {
		s = s[i+3:]
	}
	if i := strings.IndexAny(s, "/?#"); i >= 0 {
		s = s[:i]
	}
	return s
}

func (rt *runtime) buildDiagnostics(args diagnosticsArgs) map[string]any {
	cfg, st := rt.cfg, rt.st
	now := time.Now()
	if st.bootID == "" {
		st.bootID = fmt.Sprintf("%d-%d", now.UnixMilli(), os.Getpid())
	}
	started := st.bootStartedAt
	if started.IsZero() {
		started = rt.t0
	}
	playState := "empty"
	switch {
	case st.current() != nil && st.playing:
		playState = "playing"
	case st.current() != nil && st.stopped:
		playState = "stopped"
	case st.current() != nil:
		playState = "paused"
	}
	pendingItems := []map[string]any{}
	for _, p := range st.pendingDialogues {
		pendingItems = append(pendingItems, map[string]any{
			"id": p.ID, "kind": p.Kind, "cmd": p.Cmd,
			"title": p.Title, "expires_at": p.ExpiresAt,
		})
	}
	hubItems := []map[string]any{}
	for _, h := range st.hubActions {
		hubItems = append(hubItems, map[string]any{
			"id": h.ID, "action": h.Action,
			"expires_at": h.ExpiresAt,
		})
	}
	daemon := map[string]any{
		// daemon's own per-artifact version + build +
		// history (version.go); never the feed snapshot.
		"version": Version, "build": componentBuildOf(Version),
		"history_url": HistoryURL,
		"pid":         os.Getpid(), "boot_id": st.bootID,
		"boot_reason": st.bootReason,
		"started_at":  started.UTC().Format("2006-01-02T15:04:05.000Z"),
		"uptime_secs": int64(now.Sub(started).Seconds()),
		"phase":       st.phase, "health": st.health,
		"auth_state":      authStateOf(cfg, st),
		"has_token":       cfg.Token != "",
		"api_host":        apiHostOf(cfg.API),
		"library_tracks":  len(st.library),
		"library_loading": st.libraryLoading,
		"library_synced_at": func() string {
			if st.librarySyncedAt.IsZero() {
				return ""
			}
			return st.librarySyncedAt.UTC().Format(
				"2006-01-02T15:04:05.000Z")
		}(),
		"audio_error": st.audioError, "api_error": st.apiError,
		"playback_state": playState,
		"queue_total":    len(st.queue), "queue_index": st.index,
		"buffering": st.loading || (st.playing && st.buffering),
		"pending_dialogues": map[string]any{
			"count": len(pendingItems), "items": pendingItems},
		"pending_dialogues_count": len(pendingItems),
		"hub_actions": map[string]any{
			"pending": len(hubItems), "items": hubItems},
		"hub_actions_pending": len(hubItems),
	}

	shell, wpfLogPath, updateLogPath := rt.readShellState(now)

	autoApprove := cfg.ApprovalAutoApprove
	if autoApprove == nil {
		autoApprove = []string{}
	}
	approval := map[string]any{
		"mode_effective": cfg.ApprovalModeEffective(),
		"phone_push":     cfg.ApprovalPhonePushEffective(),
		"auto_approve":   append([]string{}, autoApprove...),
		// effective approval policy (oz dec 16): configured
		// policy.* entries + resolved policy per key command
		"policy":     rt.effectivePolicies(),
		"audit_tail": auditSnapshot(st, args.auditLimit),
	}

	// boots: last 5 jsonl events, parsed; an unparseable
	// line rides as {raw} rather than vanishing.
	boots := []any{}
	bootLines, bootNote, bootCapped := tailLogWindow(bootHistoryPath(cfg))
	for _, line := range lastLines(bootLines, diagnosticsBootsTail) {
		var entry map[string]any
		if json.Unmarshal([]byte(line), &entry) == nil && entry != nil {
			boots = append(boots, entry)
		} else {
			boots = append(boots, map[string]any{"raw": line})
		}
	}

	order := []string{"daemon", "wpf", "daemon_stderr", "update"}
	paths := map[string]string{
		"daemon":        filepath.Join(cfg.CacheDir, "laplaya-daemon.log"),
		"wpf":           wpfLogPath,
		"daemon_stderr": filepath.Join(cfg.CacheDir, "laplaya-daemon-stderr.log"),
		"update":        updateLogPath,
	}
	windows := map[string][]string{}
	logNotes := map[string]any{}
	truncated := bootCapped
	for _, src := range order {
		lines, note, capped := tailLogWindow(paths[src])
		windows[src] = lines
		if note != "" {
			logNotes[src] = note
		}
		truncated = truncated || capped
	}
	if bootNote != "" {
		logNotes["boots"] = bootNote
	}
	logs := map[string]any{}
	for _, src := range order {
		lines := windows[src]
		if args.ErrorsOnly {
			errs := []string{}
			for _, line := range lines {
				if isDiagErrorLine(line) {
					errs = append(errs, line)
				}
			}
			lines = errs
		}
		logs[src] = lastLines(lines, args.logLines)
	}

	// la.logia slice 4: daemon + shell are structured
	// producers (daemon puts directly, shell spools entry
	// json), so legacy tailing is retired for daemon,
	// daemon_stderr and wpf. only the staged updater still
	// writes a plain log file; its tail ingests legacy
	// until it moves. founding test still holds: a toast
	// shown on screen returns via log_since, now from the
	// shell's structured spool entry.
	logiaSection := map[string]any{"available": false}
	if store := sink(cfg, st.bootID); store != nil {
		store.IngestSpoolFile(filepath.Join(
			cfg.CacheDir, "logia", "spool-shell.jsonl"))
		for _, line := range windows["update"] {
			store.IngestLine("update", line)
		}
		entries, next, resync, ltrunc := store.Query(
			args.LogSince, args.ErrorsOnly, 25)
		// generic maps so payload redaction walks entries
		raw, _ := json.Marshal(entries)
		var generic []any
		_ = json.Unmarshal(raw, &generic)
		if generic == nil {
			generic = []any{}
		}
		logiaSection = map[string]any{
			"available": true, "entries": generic,
			"next_cursor": map[string]any{
				"boot_id": next.BootID, "seq": next.Seq},
			"resync": resync, "truncated": ltrunc,
		}
	} else {
		logiaSection["note"] = "sink unavailable"
	}

	payload := map[string]any{
		"schema":        diagnosticsSchema,
		"generated_at":  now.UTC().Format("2006-01-02T15:04:05.000Z"),
		"truncated":     truncated,
		"errors_only":   args.ErrorsOnly,
		"daemon":        daemon,
		"shell":         shell,
		"approval":      approval,
		"boots":         boots,
		"logs":          logs,
		"log_notes":     logNotes,
		"recent_errors": recentErrorsFrom(windows, order),
		"logia":         logiaSection,
	}
	// redaction is mandatory and total: walk every string in
	// the payload (log lines, audit text, titles, errors)
	// before anything is posted or returned.
	payload = redactValue(payload, cfg.Token).(map[string]any)
	trimDiagnosticsToBudget(payload)
	return payload
}

// trimDiagnosticsToBudget marshals and trims progressively
// to <=80KB: oldest log lines first (halving each source),
// then recent_errors, audit_tail, boots. truncated:true
// records that anything was dropped for size.
func trimDiagnosticsToBudget(payload map[string]any) {
	size := func() int {
		b, _ := json.Marshal(payload)
		return len(b)
	}
	if size() <= diagnosticsBudget {
		return
	}
	payload["truncated"] = true
	halve := func(get func() int, set func(n int)) {
		for size() > diagnosticsBudget && get() > 0 {
			set(get() / 2)
		}
	}
	if lg, ok := payload["logia"].(map[string]any); ok {
		if ents, ok := lg["entries"].([]any); ok {
			halve(func() int { return len(ents) },
				func(n int) {
					ents = append([]any{}, ents[len(ents)-n:]...)
					lg["entries"] = ents
					lg["truncated"] = true
				})
		}
	}
	logs, _ := payload["logs"].(map[string]any)
	for size() > diagnosticsBudget {
		trimmed := false
		for src, v := range logs {
			lines, _ := v.([]string)
			if len(lines) == 0 {
				continue
			}
			drop := (len(lines) + 1) / 2
			logs[src] = append([]string{}, lines[drop:]...)
			trimmed = true
		}
		if !trimmed {
			break
		}
	}
	// non-log sections alone over budget (huge audit text):
	// shed oldest entries until it fits. the payload must
	// never exceed the budget -- a result the api rejects
	// for size is worse than a trimmed one.
	if re, ok := payload["recent_errors"].([]map[string]any); ok {
		halve(func() int { return len(re) },
			func(n int) {
				re = append([]map[string]any{}, re[len(re)-n:]...)
				payload["recent_errors"] = re
			})
	}
	if approval, ok := payload["approval"].(map[string]any); ok {
		if tail, ok := approval["audit_tail"].([]map[string]any); ok {
			halve(func() int { return len(tail) },
				func(n int) {
					tail = append([]map[string]any{}, tail[len(tail)-n:]...)
					approval["audit_tail"] = tail
				})
		}
	}
	if boots, ok := payload["boots"].([]any); ok {
		halve(func() int { return len(boots) },
			func(n int) {
				boots = append([]any{}, boots[len(boots)-n:]...)
				payload["boots"] = boots
			})
	}
}

// --- redaction ---

var (
	// bearer/basic credentials, before the kv pattern (which
	// would otherwise eat the word Bearer and leave the token)
	diagBearerRe = regexp.MustCompile(
		`(?i)\b(bearer|basic)\s+[A-Za-z0-9._~+/=-]+`)
	// token/passcode/password/api-key/secret/authorization
	// key=value, key: value, and json "key":"value" forms
	diagSecretKVRe = regexp.MustCompile(
		`(?i)\b(oztoken|access[_-]?token|refresh[_-]?token|id[_-]?token|token|passcode|password|passwd|api[_-]?key|apikey|client[_-]?secret|secret|authorization)\b(\s*["']?\s*[:=]\s*["']?)([^\s"',;}&]+)`)
	// url query/fragment: keep scheme+host+path only
	diagURLQueryRe = regexp.MustCompile(
		`(?i)\b((?:https?|wss?|ftp)://[^\s"'<>?#]+)[?#][^\s"'<>]*`)
	// C:\Users\<name> and C:/Users/<name> -> ~
	diagWinUserRe = regexp.MustCompile(
		`(?i)[A-Z]:[\\/]+Users[\\/]+[^\\/\s"'<>]+`)
	// UNC \\host\Users\<name> -> ~
	diagUNCUserRe = regexp.MustCompile(
		`(?i)\\\\+[^\\\s"'<>]+\\+Users\\+[^\\\s"'<>]+`)
)

// redactDiagString scrubs one string. token is cfg.Token:
// any exact occurrence goes, wherever it appears.
func redactDiagString(s, token string) string {
	if s == "" {
		return s
	}
	if token != "" {
		s = strings.ReplaceAll(s, token, "<redacted>")
	}
	// url query first: kv redaction inside a query would
	// leave "<redacted>&sid=..." behind for the url pattern
	// to trip over (its charset excludes <).
	s = diagURLQueryRe.ReplaceAllString(s, "$1?<redacted>")
	s = diagBearerRe.ReplaceAllString(s, "$1 <redacted>")
	s = diagSecretKVRe.ReplaceAllString(s, "$1$2<redacted>")
	s = diagWinUserRe.ReplaceAllString(s, "~")
	s = diagUNCUserRe.ReplaceAllString(s, "~")
	if token != "" {
		// a pattern replacement cannot reintroduce the token,
		// but the token could span a replaced boundary in
		// pathological input; second pass is free.
		s = strings.ReplaceAll(s, token, "<redacted>")
	}
	return s
}

// redactValue deep-copies maps/slices redacting every
// string value, so shared state (audit tail entries) is
// never mutated by redaction.
func redactValue(v any, token string) any {
	switch t := v.(type) {
	case string:
		return redactDiagString(t, token)
	case []string:
		out := make([]string, len(t))
		for i, s := range t {
			out[i] = redactDiagString(s, token)
		}
		return out
	case []map[string]any:
		out := make([]map[string]any, len(t))
		for i, m := range t {
			out[i] = redactValue(m, token).(map[string]any)
		}
		return out
	case []any:
		out := make([]any, len(t))
		for i, e := range t {
			out[i] = redactValue(e, token)
		}
		return out
	case map[string]any:
		out := make(map[string]any, len(t))
		for k, e := range t {
			out[k] = redactValue(e, token)
		}
		return out
	default:
		return v
	}
}
