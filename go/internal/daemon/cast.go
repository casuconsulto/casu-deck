package daemon

// la.cast daemon lane (docs/la-cast.md slice 1): cast
// commands ride the same command lane as player commands.
// oz-initiated (local/palette) executes directly;
// agent-initiated (origin mcp) is approval-carded by
// default -- putting sound/picture on a tv in shared
// space is an outward act, and oz has not ruled
// otherwise (spec proposal, default carded). the gate is
// the existing policy machinery: cast cmds are gated
// like playback, classes cast.launch / cast.control /
// cast, default ask; [approval] policy.cast=always is
// oz's explicit ungate. mode=auto deliberately does NOT
// ungate cast (policy.go only auto-approves
// playbackCmds).
//
// execution is async: discovery alone can take the ssdp
// window, and no network runs on the main loop. the
// verb returns accepted immediately; the outcome lands
// as a cast event -> status.cast + message toast + log.
// cast-status returns the last known readout at once and
// kicks a refresh, so an agent caller gets state now and
// fresh state on the next read.

import (
	"fmt"
	"runtime/debug"
	"strings"

	"laplaya/internal/cast"
	"laplaya/internal/config"
)

// castCmds gate when origin=mcp, like playbackCmds.
var castCmds = map[string]bool{
	"cast-youtube": true, "cast-launch": true,
	"cast-remote": true, "cast-text": true,
	"cast-volume-up": true, "cast-volume-down": true,
	"cast-mute": true, "cast-power": true,
	"cast-input": true,
}

// castReadOnlyCmds execute at once for mcp (still
// audited): reading tv state puts nothing on the tv.
var castReadOnlyCmds = map[string]bool{
	"cast-status": true, "cast-apps": true,
}

func isCastCmd(cmd string) bool {
	return castCmds[cmd] || castReadOnlyCmds[cmd]
}

func castConfigOf(cfg *config.Config) cast.Config {
	return cast.Config{
		Enabled:          cfg.CastEnabledEffective(),
		Device:           cfg.CastDevice,
		IP:               cfg.CastIP,
		MediaAssistantID: cfg.CastMediaAssistantIDEffective(),
	}
}

// castService lazily builds the service from config;
// main-loop only (applyExec / reload-config), the
// service's own mutex covers its goroutines.
func (rt *runtime) castService() *cast.Service {
	if rt.castSvc == nil {
		rt.castSvc = cast.NewService(castConfigOf(rt.cfg))
	}
	return rt.castSvc
}

func castArg(a map[string]any, keys ...string) string {
	for _, k := range keys {
		if v, ok := a[k].(string); ok &&
			strings.TrimSpace(v) != "" {
			return strings.TrimSpace(v)
		}
	}
	return ""
}

// validateCastCmd: cheap arg checks that fail instantly
// instead of after discovery. "" = valid.
func validateCastCmd(cmd string, a map[string]any) string {
	switch cmd {
	case "cast-youtube":
		raw := castArg(a, "url", "video_id", "text", "id")
		if _, err := cast.ParseYouTube(raw); err != nil {
			return err.Error()
		}
	case "cast-launch":
		if castArg(a, "name", "channel") == "" {
			return "cast-launch needs a channel name " +
				"(args.name)"
		}
	case "cast-remote":
		key := castArg(a, "key")
		if _, ok := cast.NormalizeKey(key); !ok {
			return fmt.Sprintf(
				"unknown cast key %q; keys: %s",
				key, strings.Join(
					cast.RemoteKeyNames(), " "))
		}
	case "cast-text":
		if castArg(a, "text") == "" {
			return "cast-text needs args.text"
		}
	case "cast-input":
		if _, ok := cast.InputKey(
			castArg(a, "input", "name")); !ok {
			return "unknown cast input; inputs: " +
				"hdmi1 hdmi2 hdmi3 hdmi4 tuner av"
		}
	}
	return ""
}

// applyCast dispatches one cast verb async and returns
// the accepted payload. outcome: cast event.
func (rt *runtime) applyCast(c Cmd, a map[string]any) map[string]any {
	if problem := validateCastCmd(c.Cmd, a); problem != "" {
		return map[string]any{"ok": false, "error": problem}
	}
	svc := rt.castService()
	snapshot := svc.Snapshot()
	run := func() cast.Result {
		switch c.Cmd {
		case "cast-youtube":
			return svc.YouTube(castArg(a,
				"url", "video_id", "text", "id"))
		case "cast-launch":
			return svc.Launch(castArg(a, "name", "channel"))
		case "cast-remote":
			return svc.Remote(castArg(a, "key"))
		case "cast-text":
			return svc.Text(castArg(a, "text"))
		case "cast-volume-up":
			return svc.Remote("volume-up")
		case "cast-volume-down":
			return svc.Remote("volume-down")
		case "cast-mute":
			return svc.Remote("mute")
		case "cast-power":
			return svc.Remote("power")
		case "cast-input":
			return svc.Input(castArg(a, "input", "name"))
		case "cast-apps":
			return svc.Apps()
		default: // cast-status
			return svc.Status()
		}
	}
	go func() {
		defer func() {
			if r := recover(); r != nil {
				Log(rt.cfg, fmt.Sprintf(
					"PANIC in cast %s: %v\n%s",
					c.Cmd, r, debug.Stack()))
			}
		}()
		res := run()
		select {
		case rt.events <- event{kind: "cast",
			castCmd: c.Cmd, castRes: &res}:
		case <-rt.done:
		}
	}()
	return map[string]any{
		"ok": true, "accepted": true, "cmd": c.Cmd,
		"cast": snapshot,
		"note": "outcome lands in status.cast + " +
			"message; cast-status re-reads the tv",
	}
}

// handleCastEvent: outcome -> state + toast + log.
// message is the user-facing line (success or named
// error); the bar chip renders state.label.
func (rt *runtime) handleCastEvent(ev event) {
	if ev.castRes == nil {
		return
	}
	res := *ev.castRes
	rt.st.castState = res.State
	rt.setMessage(res.Message)
	Log(rt.cfg, ev.castCmd+": "+res.Message)
	writeStatus(rt.cfg, rt.st)
}

// castSnapshot is the status.cast readout. before any
// cast command it still answers honestly: enabled +
// idle, known=false.
func castSnapshot(cfg *config.Config, st *state) cast.State {
	if st.castState.Label != "" {
		return st.castState
	}
	return cast.State{
		Enabled: cfg.CastEnabledEffective(),
		Label:   "idle",
	}
}

// describeCastCmd: approval-card text for cast verbs.
func describeCastCmd(c Cmd, a map[string]any) (string, bool) {
	switch c.Cmd {
	case "cast-youtube":
		return "play youtube " +
			castArg(a, "url", "video_id", "text", "id") +
			" on the tv", true
	case "cast-launch":
		return "launch " +
			castArg(a, "name", "channel") +
			" on the tv", true
	case "cast-remote":
		return "send remote key " + castArg(a, "key") +
			" to the tv", true
	case "cast-text":
		return fmt.Sprintf("type %q on the tv",
			castArg(a, "text")), true
	case "cast-volume-up":
		return "raise the tv volume", true
	case "cast-volume-down":
		return "lower the tv volume", true
	case "cast-mute":
		return "toggle tv mute", true
	case "cast-power":
		return "toggle tv power", true
	case "cast-input":
		name := castArg(a, "input", "name")
		if name == "" {
			name = "input menu"
		}
		return "switch tv input to " + name, true
	}
	return "", false
}
