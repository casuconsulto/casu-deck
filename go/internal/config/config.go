// Package config: same ini + env keys as ps1/rust forms, so an
// existing laplaya-remote.ini just works. env wins, then ini
// [config], then default. api_base_url primary (base serving the
// la.playa api); player_base_url is web installation, api derived
// as <web>/api/player. documented defaults below are the
// only instance-specific literals; all overridable.
package config

import (
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"strings"
)

type Config struct {
	Dir                string
	Base               string // web base (data.json, links)
	API                string // api root
	Token              string
	CacheDir           string
	SessionID          string
	SessionLabel       string
	SessionClass       string
	PollMS             int
	HeartbeatMS        int
	CacheHours         int
	LibraryRefreshMins int
	ControlPort        int
	// StreamCache: tee streamed tracks to stream-cache/ in the
	// background for later local plays. default off -- playback
	// is pure http streaming (oz dec 14 2026). when on, the
	// cache is bounded: LRU eviction over StreamCacheMaxMB,
	// tracks over StreamCacheTrackMaxMB are never auto-cached,
	// pinned downloads are never evicted and play offline even
	// with StreamCache off (oz dec 22 2026 audio-cache slice).
	StreamCache           bool
	StreamCacheMaxMB      int
	StreamCacheTrackMaxMB int
	// Approval gate for mcp-origin commands (docs/mcp-dialogues.md,
	// oz dec 14 + dec 16 2026): [approval] mode=ask|auto (default
	// ask), auto_approve=csv of cmds that skip the queue entry,
	// timeout_secs (ask expiry = denial, default 180 now that
	// approvals queue instead of only popping a card),
	// dialogue_timeout_secs (default 300), and per-class policy
	// keys policy.<name>=ask[:secs]|veto:<secs>|always where
	// <name> is an exact command or a daemon-assigned class
	// (hub.update, hub.lifecycle, player.transport, ...).
	// env LAPLAYA_APPROVAL_* wins over ini; policy env form is
	// LAPLAYA_APPROVAL_POLICY="hub-update=veto:120;pause=always".
	// phone_push / phone_relay_url / phone_approve_url
	// (docs/phone-approvals.md) live here too.
	// zero values mean defaults (see Approval*Effective) so a
	// Config literal built in tests gates like production.
	ApprovalMode        string
	ApprovalAutoApprove []string
	ApprovalTimeoutSecs int
	DialogueTimeoutSecs int
	// phone approvals (docs/phone-approvals.md, oz dec 16
	// 2026): every parked card also posts to the casu-mcp
	// deck-cards relay for the approve pwa, and a phone
	// answer returns as __phone_answer. phone_push default
	// true (zero value = default, hence the Set flag);
	// off = no live/resolved posts, phone answers refused.
	ApprovalPhonePush       bool
	ApprovalPhonePushSet    bool
	ApprovalPhoneRelayURL   string
	ApprovalPhoneApproveURL string
	// card bus (docs/card-bus.md phases 1-2, dec 16 2026):
	// [approval] bus_url empty = build-91 behavior (daemon
	// parks + phone relay). set (e.g.
	// https://mcp.casuconsulto.click/cards/v1) = daemon is
	// desktop surface + executor on the bus: long-poll
	// stream, presence heartbeat, bus policy resolution.
	// surface_policy.<class>=ask|auto-yes:<secs>|
	// auto-no:<secs>|ignore is the desktop standing answer
	// registered with the bus; absent = translated from
	// legacy policy.* / defaults (hub.lifecycle
	// auto-yes:<default_veto_secs>, default ask).
	// bus_idle_secs: desktop presence idle threshold
	// (default 300; presence stale 180s bus-side).
	ApprovalBusURL string
	// approval history (docs/approval-history.md): api
	// ledger sync url; empty disables sync, local audit
	// history still shows.
	ApprovalHistoryURL      string
	ApprovalBusIdleSecs     int
	ApprovalSurfacePolicies map[string]string
	// ApprovalPolicies: raw policy.<name> values, name and
	// value lowercased. parsing/resolution (incl. fail-closed
	// on invalid values) lives in daemon policy.go.
	ApprovalPolicies map[string]string
	// behavior knobs (config-ification dec 16 2026;
	// defaults = historic values, zero = default)
	ApprovalDefaultVetoSecs int
	// ApprovalPresentationDefault: [approval]
	// presentation_default=queue|toast|card, the tier a
	// parked approval gets when the proposer sets none
	// (oz dec 16 22:37 cst; default toast). daemon floors
	// by class still apply above it. invalid = toast +
	// warning. env LAPLAYA_APPROVAL_PRESENTATION_DEFAULT.
	ApprovalPresentationDefault string
	APITimeoutSecs              int
	StreamTimeoutSecs           int
	Volume                      float64
	VolumeSet                   bool
	CrossfadeOn                 bool
	CrossfadeSecs               float64
	CrossfadeSecsSet            bool
	// RestoreState (oz dec 16 2026): [hub] restore_state,
	// env LAPLAYA_RESTORE_STATE wins. default true (zero
	// value = default, hence the Set flag): daemon snapshots
	// playback state continuously and restores it after a
	// restart/update, playing music included. false = no
	// snapshot writes, no restore, clean start every boot.
	RestoreState    bool
	RestoreStateSet bool
	// Holder (docs/hot-swap.md tier 3, sequencing slice 2):
	// [hub] holder_enabled, env LAPLAYA_HOLDER_ENABLED wins.
	// default OFF: the daemon runs exactly as before, one
	// process owning listener/lock/cards/audit inline. on =
	// the same binary takes both holder and brain roles
	// through the internal/holder seams (holder owns the
	// listening socket, single-writer lock, pending-card
	// store, audit sink, supervisor/handoff coordinator);
	// hub_reload/hub_update paths are unchanged either way
	// until a later slice trusts handoff. invalid value =
	// off + warning (fail back to the proven path, never
	// into a half-holder). handshake/drain timeouts bound
	// the handoff protocol; zero = defaults (5s/10s).
	HolderEnabled              bool
	HolderHandshakeTimeoutSecs int
	HolderDrainTimeoutSecs     int
	// HolderProcessSplit (docs/hot-swap.md slice 3):
	// [hub] holder_process_split, env
	// LAPLAYA_HOLDER_PROCESS_SPLIT wins. default OFF, and
	// only meaningful with holder_enabled: off = slice 2
	// both-roles-in-one-process; on = the holder process
	// owns listener/lock and spawns the brain as a child
	// process (LAPLAYA_BRAIN_CHILD=1) it can hot-swap on
	// __holder-reload, restart path as fallback. invalid
	// value = off + warning, same fail-back as
	// holder_enabled. HolderBrainPath ([hub]
	// holder_brain_path, env LAPLAYA_HOLDER_BRAIN_PATH):
	// staged brain exe to spawn; empty = own exe.
	HolderProcessSplit bool
	HolderBrainPath    string
	// ShellWatchdog (oz dec 16 23:40 cst: shell died, no
	// tray, daemon alive): daemon relaunches the wpf
	// shell when its heartbeat (casu-deck-shell.json,
	// ~15s) goes stale past ShellWatchdogStaleSecs,
	// unless the shell wrote state=exiting (deliberate
	// quit / update handoff). [hub] shell_watchdog /
	// shell_watchdog_stale_secs, env LAPLAYA_SHELL_*
	// wins. default on / 75s (zero value = default,
	// hence the Set flag).
	ShellWatchdog          bool
	ShellWatchdogSet       bool
	ShellWatchdogStaleSecs int
	// Supervisor (spec casu-deck-supervisor, slice 1
	// lifecycle core + rescue tray dec 27 2026, cutover
	// self-start dec 28 2026): [hub]
	// supervisor_enabled, env LAPLAYA_SUPERVISOR_ENABLED
	// wins. default OFF: casu-supervisor.exe refuses to
	// run and nothing about shell/daemon lifecycle
	// changes. on = the supervisor owns shell+daemon
	// spawn/restart, and flipping it on starts it
	// (hub_config_set after the daemon restart, or the
	// next casu-deck.exe launch delegating). the daemon
	// shell-watchdog is off whenever this is on
	// (ShellWatchdogEffective: supervision moves, never
	// doubles) and the shell runs supervised
	// (CASU_SUPERVISOR=1 or adopted in-process:
	// lifecycle + daemon autolaunch owned by the
	// supervisor, shell tray untouched, rescue icon
	// hides once the shell reports tray_present).
	SupervisorEnabled bool
	// Cast (la.cast, docs/la-cast.md slice 1): [cast]
	// enabled / device / ip / media_assistant_id, env
	// LAPLAYA_CAST_* wins. enabled defaults true (zero
	// value = default, hence the Set flag): cast only
	// ever acts on an explicit command, discovery runs
	// on demand, never at boot. device is the persisted
	// ssdp usn/serial pick among several tvs; ip is the
	// manual override that bypasses discovery entirely.
	// media_assistant_id is slice 2's launch target,
	// carried now so the ini shape is stable.
	CastEnabled          bool
	CastEnabledSet       bool
	CastDevice           string
	CastIP               string
	CastMediaAssistantID string
	// VaultIdentityPubkeyB64 (vault fill deck
	// notification, oz dec 31 2026): [vault]
	// identity_pubkey_spki_b64, env
	// LAPLAYA_VAULT_IDENTITY_PUBKEY wins. the pinned
	// vault identity public key signed check-in
	// vault-prompt items verify against. empty =
	// check-in door closed fail-closed (fan-out
	// notification still works); never fetched or
	// trusted from the payload itself.
	VaultIdentityPubkeyB64 string
	// Warnings: invalid values that fell back to defaults;
	// daemon logs them at startup (honest, never silent).
	Warnings []string
	ini      map[[2]string]string
}

// documented defaults (mirrored in wpf ConfigResolver)
const (
	DefaultWeb            = "https://tunes.casuconsulto.click"
	DefaultAPI            = "https://api.casuconsulto.click/player"
	DefaultVolume         = 0.8
	DefaultCrossfadeSecs  = 4.0
	DefaultVetoSecs       = 120
	DefaultAPITimeoutSecs = 15
	// stream header-wait bound; body has no total timeout
	DefaultStreamTimeoutSecs = 10
	// audio cache bounds (shared policy with web la.playa:
	// recent/frequent auto-cache under a total cap, per-track
	// cap, explicit pins exempt). zero value = default.
	DefaultStreamCacheMaxMB      = 2048
	DefaultStreamCacheTrackMaxMB = 25
	// phone approvals relay (casu-mcp deck-cards mailbox)
	// and the approve pwa origin the push deep link opens.
	DefaultPhoneRelayURL   = "https://mcp.casuconsulto.click/deck-cards/v1"
	DefaultPhoneApproveURL = "https://approve.casuconsulto.click"
	DefaultHistoryURL      = "https://mcp.casuconsulto.click/approvals/v1/history"
)

// ApprovalPresentationDefaultEffective: queue|toast|card,
// default toast; anything else (incl. zero value) = toast.
func (c *Config) ApprovalPresentationDefaultEffective() string {
	switch strings.ToLower(strings.TrimSpace(
		c.ApprovalPresentationDefault)) {
	case "queue", "toast", "card":
		return strings.ToLower(strings.TrimSpace(
			c.ApprovalPresentationDefault))
	}
	return "toast"
}

func (c *Config) ApprovalDefaultVetoEffective() int {
	if c.ApprovalDefaultVetoSecs > 0 {
		return c.ApprovalDefaultVetoSecs
	}
	return DefaultVetoSecs
}

func (c *Config) VolumeEffective() float64 {
	if c.VolumeSet {
		return c.Volume
	}
	return DefaultVolume
}

func (c *Config) APITimeoutSecsEffective() int {
	if c.APITimeoutSecs > 0 {
		return c.APITimeoutSecs
	}
	return DefaultAPITimeoutSecs
}

func (c *Config) StreamTimeoutSecsEffective() int {
	if c.StreamTimeoutSecs > 0 {
		return c.StreamTimeoutSecs
	}
	return DefaultStreamTimeoutSecs
}

func (c *Config) StreamCacheMaxBytes() int64 {
	if c.StreamCacheMaxMB > 0 {
		return int64(c.StreamCacheMaxMB) << 20
	}
	return int64(DefaultStreamCacheMaxMB) << 20
}

func (c *Config) StreamCacheTrackMaxBytes() int64 {
	if c.StreamCacheTrackMaxMB > 0 {
		return int64(c.StreamCacheTrackMaxMB) << 20
	}
	return int64(DefaultStreamCacheTrackMaxMB) << 20
}

func (c *Config) CrossfadeSecsEffective() float64 {
	if c.CrossfadeSecsSet {
		return c.CrossfadeSecs
	}
	return DefaultCrossfadeSecs
}

// RestoreStateEffective: default true; only an explicit
// [hub] restore_state=false (ini/env) turns state restore
// off. zero-value Config restores like production.
func (c *Config) RestoreStateEffective() bool {
	if c.RestoreStateSet {
		return c.RestoreState
	}
	return true
}

// HolderEnabledEffective: default off; only an explicit
// [hub] holder_enabled=true (ini/env) turns the holder/brain
// seams on. zero-value Config runs the pre-holder daemon.
func (c *Config) HolderEnabledEffective() bool {
	return c.HolderEnabled
}

func (c *Config) HolderHandshakeTimeoutEffective() int {
	if c.HolderHandshakeTimeoutSecs > 0 {
		return c.HolderHandshakeTimeoutSecs
	}
	return 5
}

func (c *Config) HolderDrainTimeoutEffective() int {
	if c.HolderDrainTimeoutSecs > 0 {
		return c.HolderDrainTimeoutSecs
	}
	return 10
}

// HolderProcessSplitEffective: default off; only an
// explicit [hub] holder_process_split=true (ini/env)
// splits holder and brain across processes, and only
// alongside holder_enabled (daemon.Run checks both).
func (c *Config) HolderProcessSplitEffective() bool {
	return c.HolderProcessSplit
}

// HolderBrainPathEffective: staged brain exe path, ""
// meaning the holder spawns its own exe as the brain.
func (c *Config) HolderBrainPathEffective() string {
	return strings.TrimSpace(c.HolderBrainPath)
}

// SupervisorEnabledEffective: default off; only an
// explicit [hub] supervisor_enabled=true (ini/env)
// allows casu-supervisor.exe to run. enabling it is
// the cutover: the bootstrapper delegates launches to
// the supervisor and hub_config_set starts it after
// the daemon restart (docs/supervisor.md).
func (c *Config) SupervisorEnabledEffective() bool {
	return c.SupervisorEnabled
}

// ShellWatchdogEffective: default on; an explicit
// [hub] shell_watchdog=false (ini/env) turns shell
// supervision off. zero-value Config supervises like
// production. supervisor_enabled dominates: with the
// supervisor owning shell lifecycle the daemon
// watchdog is off regardless of shell_watchdog, so
// supervision moves and never doubles -- including a
// daemon the shell restarted for the config-set flip
// before the supervisor first ran.
func (c *Config) ShellWatchdogEffective() bool {
	if c.SupervisorEnabled {
		return false
	}
	if c.ShellWatchdogSet {
		return c.ShellWatchdog
	}
	return true
}

// CastEnabledEffective: default true; only an explicit
// [cast] enabled=false (ini/env) turns la.cast off.
func (c *Config) CastEnabledEffective() bool {
	if c.CastEnabledSet {
		return c.CastEnabled
	}
	return true
}

// CastMediaAssistantIDEffective: channel-store default,
// "dev" when sideloaded; empty ini value = default.
func (c *Config) CastMediaAssistantIDEffective() string {
	if id := strings.TrimSpace(c.CastMediaAssistantID); id != "" {
		return id
	}
	return "782875"
}

func (c *Config) ShellWatchdogStaleEffective() int {
	if c.ShellWatchdogStaleSecs >= 30 {
		return c.ShellWatchdogStaleSecs
	}
	return 75
}

// ApprovalModeEffective: "auto" only when explicitly set;
// anything else (incl. zero value / typo) asks. fail closed:
// a misspelled mode must never silently ungate mcp commands.
func (c *Config) ApprovalModeEffective() string {
	if strings.EqualFold(strings.TrimSpace(c.ApprovalMode), "auto") {
		return "auto"
	}
	return "ask"
}

// AutoApproves reports whether cmd is in the auto_approve csv.
func (c *Config) AutoApproves(cmd string) bool {
	for _, a := range c.ApprovalAutoApprove {
		if a == cmd {
			return true
		}
	}
	return false
}

func (c *Config) ApprovalTimeoutEffective() int {
	if c.ApprovalTimeoutSecs > 0 {
		return c.ApprovalTimeoutSecs
	}
	return 180
}

func (c *Config) DialogueTimeoutEffective() int {
	if c.DialogueTimeoutSecs > 0 {
		return c.DialogueTimeoutSecs
	}
	return 300
}

// ApprovalPhonePushEffective: default true; only an
// explicit phone_push=false (ini/env) turns the phone
// surface off. zero-value Config gates like production.
func (c *Config) ApprovalPhonePushEffective() bool {
	if c.ApprovalPhonePushSet {
		return c.ApprovalPhonePush
	}
	return true
}

func (c *Config) ApprovalPhoneRelayURLEffective() string {
	if u := strings.TrimRight(strings.TrimSpace(
		c.ApprovalPhoneRelayURL), "/"); u != "" {
		return u
	}
	return DefaultPhoneRelayURL
}

// ApprovalBusURLEffective: "" = build-91 fallback. No
// default: the bus is opt-in until proven (migration).
func (c *Config) ApprovalBusURLEffective() string {
	return strings.TrimRight(strings.TrimSpace(c.ApprovalBusURL), "/")
}

// ApprovalHistoryURLEffective: "" only when explicitly
// blanked in ini/env (getSec present-but-empty); absent
// key gets the default at load.
func (c *Config) ApprovalHistoryURLEffective() string {
	return strings.TrimRight(strings.TrimSpace(
		c.ApprovalHistoryURL), "/")
}

func (c *Config) ApprovalBusIdleSecsEffective() int {
	if c.ApprovalBusIdleSecs > 0 {
		return c.ApprovalBusIdleSecs
	}
	return 300
}

func (c *Config) ApprovalPhoneApproveURLEffective() string {
	if u := strings.TrimRight(strings.TrimSpace(
		c.ApprovalPhoneApproveURL), "/"); u != "" {
		return u
	}
	return DefaultPhoneApproveURL
}

// ParseAutoApprove splits the auto_approve csv (lowercased,
// trimmed, empties dropped).
func ParseAutoApprove(csv string) []string {
	var out []string
	for _, p := range strings.Split(csv, ",") {
		if p = strings.ToLower(strings.TrimSpace(p)); p != "" {
			out = append(out, p)
		}
	}
	return out
}

// ParseApprovalPolicies collects [approval] policy.<name>=<value>
// entries (name/value lowercased, trimmed). env form
// "name=value;name=value" overlays ini when non-empty.
func ParseApprovalPolicies(ini map[[2]string]string, env string) map[string]string {
	out := map[string]string{}
	for k, v := range ini {
		if k[0] != "approval" {
			continue
		}
		name, ok := strings.CutPrefix(strings.ToLower(strings.TrimSpace(k[1])), "policy.")
		if !ok || name == "" {
			continue
		}
		out[name] = strings.ToLower(strings.TrimSpace(v))
	}
	for _, part := range strings.Split(env, ";") {
		name, value, ok := strings.Cut(part, "=")
		name = strings.ToLower(strings.TrimSpace(name))
		if !ok || name == "" {
			continue
		}
		out[name] = strings.ToLower(strings.TrimSpace(value))
	}
	if len(out) == 0 {
		return nil
	}
	return out
}

// ParseSurfacePolicies collects [approval]
// surface_policy.<name>=<standing> entries (name/value
// lowercased). env form LAPLAYA_APPROVAL_SURFACE_POLICY=
// "name=value;name=value" overlays ini when non-empty.
func ParseSurfacePolicies(ini map[[2]string]string, env string) map[string]string {
	out := map[string]string{}
	for k, v := range ini {
		if k[0] != "approval" {
			continue
		}
		name, ok := strings.CutPrefix(
			strings.ToLower(strings.TrimSpace(k[1])),
			"surface_policy.")
		if !ok || name == "" {
			continue
		}
		out[name] = strings.ToLower(strings.TrimSpace(v))
	}
	for _, part := range strings.Split(env, ";") {
		name, value, ok := strings.Cut(part, "=")
		name = strings.ToLower(strings.TrimSpace(name))
		if !ok || name == "" {
			continue
		}
		out[name] = strings.ToLower(strings.TrimSpace(value))
	}
	if len(out) == 0 {
		return nil
	}
	return out
}

func ParseINI(text string) map[[2]string]string {
	out := map[[2]string]string{}
	section := ""
	for _, line := range strings.Split(text, "\n") {
		t := strings.TrimSpace(line)
		if t == "" || strings.HasPrefix(t, ";") || strings.HasPrefix(t, "#") {
			continue
		}
		if strings.HasPrefix(t, "[") && strings.HasSuffix(t, "]") {
			section = strings.TrimSpace(t[1 : len(t)-1])
			continue
		}
		if k, v, ok := strings.Cut(t, "="); ok {
			out[[2]string{section, strings.TrimSpace(k)}] = strings.TrimSpace(v)
		}
	}
	return out
}

// DeriveBases resolves (web, api) from the two config forms,
// identical semantics to rust derive_bases.
func DeriveBases(apiBase, playerBase string) (string, string) {
	apiBase = strings.TrimRight(strings.TrimSpace(apiBase), "/")
	playerBase = strings.TrimRight(strings.TrimSpace(playerBase), "/")
	if apiBase != "" {
		var api string
		switch {
		case strings.HasSuffix(apiBase, "/player"):
			api = apiBase
		case strings.HasSuffix(apiBase, "/api"):
			api = apiBase + "/player"
		default:
			api = apiBase + "/api/player"
		}
		web := playerBase
		if web == "" {
			web = strings.TrimSuffix(strings.TrimSuffix(api, "/api/player"), "/player")
		}
		return web, api
	}
	if playerBase == "" {
		return DefaultWeb, DefaultAPI
	}
	return playerBase, playerBase + "/api/player"
}

func Load() *Config {
	dir := os.Getenv("LAPLAYA_DIR")
	if dir == "" {
		if exe, err := os.Executable(); err == nil {
			dir = filepath.Dir(exe)
		} else {
			dir = "."
		}
	}
	text, _ := os.ReadFile(filepath.Join(dir, "laplaya-remote.ini"))
	ini := ParseINI(string(text))
	get := func(env, key, def string) string {
		if v := os.Getenv(env); v != "" {
			return v
		}
		if v := ini[[2]string{"config", key}]; v != "" {
			return v
		}
		return def
	}
	getInt := func(env, key string, def int) int {
		if n, err := strconv.Atoi(get(env, key, "")); err == nil && n > 0 {
			return n
		}
		return def
	}
	// sectioned variant ([approval], [audio], ...): env wins,
	// then ini [section] key, then default.
	getSec := func(env, section, key, def string) string {
		if v := os.Getenv(env); v != "" {
			return v
		}
		if v := ini[[2]string{section, key}]; v != "" {
			return v
		}
		return def
	}
	getSecInt := func(env, section, key string, def int) int {
		if n, err := strconv.Atoi(getSec(env, section, key, "")); err == nil && n > 0 {
			return n
		}
		return def
	}
	cacheDir := get("LAPLAYA_CACHE_DIR", "cache_dir", "")
	if cacheDir == "" {
		cacheDir = dir
	}
	base, api := DeriveBases(get("LAPLAYA_API_BASE", "api_base_url", ""),
		get("LAPLAYA_BASE", "player_base_url", ""))
	token := os.Getenv("LAPLAYA_TOKEN")
	if token == "" {
		token = ini[[2]string{"auth", "token"}]
	}
	var warnings []string
	knobInt := func(env, section, key string, def, min, max int) int {
		raw := getSec(env, section, key, "")
		if raw == "" {
			return def
		}
		if n, err := strconv.Atoi(strings.TrimSpace(raw)); err == nil &&
			n >= min && n <= max {
			return n
		}
		warnings = append(warnings, fmt.Sprintf(
			"config: invalid [%s] %s %q, using %d",
			section, key, raw, def))
		return def
	}
	knobFloat := func(env, section, key string, def, min, max float64) (float64, bool) {
		raw := getSec(env, section, key, "")
		if raw == "" {
			return def, false
		}
		if n, err := strconv.ParseFloat(strings.TrimSpace(raw), 64); err == nil &&
			n >= min && n <= max {
			return n, true
		}
		warnings = append(warnings, fmt.Sprintf(
			"config: invalid [%s] %s %q, using %v",
			section, key, raw, def))
		return def, false
	}
	knobBool := func(env, section, key string, def bool) (bool, bool) {
		raw := strings.ToLower(strings.TrimSpace(
			getSec(env, section, key, "")))
		switch raw {
		case "":
			return def, false
		case "true", "1", "yes", "on":
			return true, true
		case "false", "0", "no", "off":
			return false, true
		}
		warnings = append(warnings, fmt.Sprintf(
			"config: invalid [%s] %s %q, using %v",
			section, key, raw, def))
		return def, false
	}
	phonePush, phonePushSet := knobBool(
		"LAPLAYA_APPROVAL_PHONE_PUSH", "approval",
		"phone_push", true)
	volume, volumeSet := knobFloat("LAPLAYA_VOLUME", "state",
		"volume", DefaultVolume, 0, 1)
	xfadeSecs, xfadeSet := knobFloat("", "audio",
		"crossfade_secs", DefaultCrossfadeSecs, 0, 12)
	restoreState, restoreStateSet := knobBool(
		"LAPLAYA_RESTORE_STATE", "hub", "restore_state", true)
	holderEnabled, _ := knobBool(
		"LAPLAYA_HOLDER_ENABLED", "hub", "holder_enabled", false)
	holderProcessSplit, _ := knobBool(
		"LAPLAYA_HOLDER_PROCESS_SPLIT", "hub",
		"holder_process_split", false)
	shellWatchdog, shellWatchdogSet := knobBool(
		"LAPLAYA_SHELL_WATCHDOG", "hub", "shell_watchdog", true)
	supervisorEnabled, _ := knobBool(
		"LAPLAYA_SUPERVISOR_ENABLED", "hub",
		"supervisor_enabled", false)
	castEnabled, castEnabledSet := knobBool(
		"LAPLAYA_CAST_ENABLED", "cast", "enabled", true)
	presentationDefault := strings.ToLower(strings.TrimSpace(
		getSec("LAPLAYA_APPROVAL_PRESENTATION_DEFAULT",
			"approval", "presentation_default", "toast")))
	switch presentationDefault {
	case "queue", "toast", "card":
	default:
		warnings = append(warnings, fmt.Sprintf(
			"config: invalid [approval] presentation_default %q, using toast",
			presentationDefault))
		presentationDefault = "toast"
	}
	return &Config{
		Dir: dir, Base: base, API: api, Token: token, CacheDir: cacheDir,
		SessionID:          get("LAPLAYA_SESSION_ID", "session_id", "desktop-daemon"),
		SessionLabel:       get("LAPLAYA_SESSION_LABEL", "session_label", "desktop-daemon"),
		SessionClass:       get("LAPLAYA_SESSION_CLASS", "session_class", "desktop"),
		PollMS:             getInt("LAPLAYA_POLL_MS", "poll_ms", 2000),
		HeartbeatMS:        getInt("LAPLAYA_HEARTBEAT_MS", "heartbeat_ms", 5000),
		CacheHours:         getInt("LAPLAYA_CACHE_HOURS", "cache_hours", 24),
		LibraryRefreshMins: getInt("LAPLAYA_LIBRARY_REFRESH_MINS", "library_refresh_mins", 15),
		ControlPort:        getInt("LAPLAYA_CONTROL_PORT", "control_port", 47831),
		StreamCache: os.Getenv("LAPLAYA_STREAM_CACHE") == "1" ||
			ini[[2]string{"audio", "stream_cache"}] == "1",
		StreamCacheMaxMB: knobInt(
			"LAPLAYA_STREAM_CACHE_MAX_MB", "audio",
			"stream_cache_max_mb", DefaultStreamCacheMaxMB,
			16, 65536),
		StreamCacheTrackMaxMB: knobInt(
			"LAPLAYA_STREAM_CACHE_TRACK_MAX_MB", "audio",
			"stream_cache_track_max_mb",
			DefaultStreamCacheTrackMaxMB, 1, 1024),
		ApprovalMode: getSec("LAPLAYA_APPROVAL_MODE", "approval", "mode", "ask"),
		ApprovalAutoApprove: ParseAutoApprove(
			getSec("LAPLAYA_APPROVAL_AUTO_APPROVE", "approval", "auto_approve", "")),
		ApprovalTimeoutSecs: getSecInt("LAPLAYA_APPROVAL_TIMEOUT_SECS",
			"approval", "timeout_secs", 180),
		ApprovalPolicies: ParseApprovalPolicies(ini,
			os.Getenv("LAPLAYA_APPROVAL_POLICY")),
		DialogueTimeoutSecs: getSecInt("LAPLAYA_APPROVAL_DIALOGUE_TIMEOUT_SECS",
			"approval", "dialogue_timeout_secs", 300),
		ApprovalPhonePush:    phonePush,
		ApprovalPhonePushSet: phonePushSet,
		ApprovalPhoneRelayURL: getSec(
			"LAPLAYA_APPROVAL_PHONE_RELAY_URL", "approval",
			"phone_relay_url", DefaultPhoneRelayURL),
		ApprovalPhoneApproveURL: getSec(
			"LAPLAYA_APPROVAL_PHONE_APPROVE_URL", "approval",
			"phone_approve_url", DefaultPhoneApproveURL),
		ApprovalBusURL: getSec("LAPLAYA_APPROVAL_BUS_URL",
			"approval", "bus_url", ""),
		ApprovalHistoryURL: getSec(
			"LAPLAYA_APPROVAL_HISTORY_URL", "approval",
			"history_url", DefaultHistoryURL),
		ApprovalBusIdleSecs: knobInt(
			"LAPLAYA_APPROVAL_BUS_IDLE_SECS", "approval",
			"bus_idle_secs", 300, 10, 86400),
		ApprovalSurfacePolicies: ParseSurfacePolicies(ini,
			os.Getenv("LAPLAYA_APPROVAL_SURFACE_POLICY")),
		ApprovalPresentationDefault: presentationDefault,
		ApprovalDefaultVetoSecs: knobInt(
			"LAPLAYA_APPROVAL_DEFAULT_VETO_SECS", "approval",
			"default_veto_secs", DefaultVetoSecs, 1, 3600),
		APITimeoutSecs: knobInt("LAPLAYA_API_TIMEOUT_SECS",
			"config", "api_timeout_secs",
			DefaultAPITimeoutSecs, 1, 600),
		StreamTimeoutSecs: knobInt(
			"LAPLAYA_STREAM_TIMEOUT_SECS", "config",
			"stream_timeout_secs", DefaultStreamTimeoutSecs,
			1, 600),
		Volume: volume, VolumeSet: volumeSet,
		CrossfadeOn:      ini[[2]string{"audio", "crossfade_on"}] == "1",
		CrossfadeSecs:    xfadeSecs,
		CrossfadeSecsSet: xfadeSet,
		RestoreState:     restoreState,
		RestoreStateSet:  restoreStateSet,
		HolderEnabled:    holderEnabled,
		HolderHandshakeTimeoutSecs: knobInt(
			"LAPLAYA_HOLDER_HANDSHAKE_TIMEOUT_SECS", "hub",
			"holder_handshake_timeout_secs", 5, 1, 120),
		HolderDrainTimeoutSecs: knobInt(
			"LAPLAYA_HOLDER_DRAIN_TIMEOUT_SECS", "hub",
			"holder_drain_timeout_secs", 10, 1, 600),
		HolderProcessSplit: holderProcessSplit,
		HolderBrainPath: getSec(
			"LAPLAYA_HOLDER_BRAIN_PATH", "hub",
			"holder_brain_path", ""),
		SupervisorEnabled: supervisorEnabled,
		ShellWatchdog:     shellWatchdog,
		ShellWatchdogSet:  shellWatchdogSet,
		ShellWatchdogStaleSecs: knobInt(
			"LAPLAYA_SHELL_WATCHDOG_STALE_SECS", "hub",
			"shell_watchdog_stale_secs", 75, 30, 3600),
		CastEnabled:    castEnabled,
		CastEnabledSet: castEnabledSet,
		CastDevice: getSec("LAPLAYA_CAST_DEVICE",
			"cast", "device", ""),
		CastIP: getSec("LAPLAYA_CAST_IP",
			"cast", "ip", ""),
		CastMediaAssistantID: getSec(
			"LAPLAYA_CAST_MEDIA_ASSISTANT_ID",
			"cast", "media_assistant_id", ""),
		VaultIdentityPubkeyB64: getSec(
			"LAPLAYA_VAULT_IDENTITY_PUBKEY",
			"vault", "identity_pubkey_spki_b64", ""),
		Warnings: warnings,
		ini:      ini,
	}
}

// IniPath: where laplaya-remote.ini lives (beside exe / LAPLAYA_DIR).
func (c *Config) IniPath() string {
	return filepath.Join(c.Dir, "laplaya-remote.ini")
}

func (c *Config) StatusPath() string {
	return filepath.Join(c.CacheDir, "laplaya-status.json")
}

func (c *Config) LogPath() string {
	return filepath.Join(c.CacheDir, "laplaya-daemon.log")
}

func (c *Config) IniValue(section, key string) string {
	return c.ini[[2]string{section, key}]
}

// WriteINI persists a value preserving rest of file (ps1/rust semantics).
func (c *Config) WriteINI(section, key, value string) {
	path := filepath.Join(c.Dir, "laplaya-remote.ini")
	text, _ := os.ReadFile(path)
	var out []string
	current := ""
	done := false
	for _, line := range strings.Split(string(text), "\n") {
		if line == "" && len(out) > 0 {
			continue
		}
		t := strings.TrimSpace(line)
		if strings.HasPrefix(t, "[") && strings.HasSuffix(t, "]") {
			if current == section && !done {
				out = append(out, key+"="+value)
				done = true
			}
			current = strings.TrimSpace(t[1 : len(t)-1])
			out = append(out, line)
			continue
		}
		if current == section {
			if k, _, ok := strings.Cut(t, "="); ok && strings.TrimSpace(k) == key {
				if !done {
					out = append(out, key+"="+value)
					done = true
				}
				continue
			}
		}
		if line != "" {
			out = append(out, line)
		}
	}
	if !done {
		if current != section {
			out = append(out, "["+section+"]")
		}
		out = append(out, key+"="+value)
	}
	_ = os.WriteFile(path, []byte(strings.Join(out, "\n")+"\n"), 0o600)
	if c.ini == nil {
		c.ini = map[[2]string]string{}
	}
	c.ini[[2]string{section, key}] = value
}
