package daemon

// general approval policy (oz dec 16 2026 ~02:21 cst,
// docs/mcp-dialogues.md): every gated mcp command resolves
// to one of three policies --
//
//	ask[:secs]   queue entry, silence at expiry denies
//	veto:<secs>  queue entry with a visible countdown,
//	             silence at lapse auto-approves; yes approves
//	             now, no / other-no-instead vetoes
//	always       no entry, executes at once, still audited
//
// config: [approval] policy.<name>=... where <name> is an
// exact command (hub-update) or a daemon-assigned class
// (hub.update, hub.lifecycle, player.transport, ...).
// resolution: exact command > most specific class > legacy
// auto_approve csv / mode=auto (playback only) > built-in
// default. built-in defaults: hub-update and hub-reload are
// veto:120 (lifecycle is governed by policy like everything
// else, no longer exempt), everything else asks with the
// configured timeout (default 180s now that approvals queue).
//
// the class is assigned here, from the held command alone.
// no wire field the requesting agent controls may influence
// it -- an agent must never label its own request into an
// auto-approving class. an invalid policy value fails
// closed to ask and never falls through to a looser class.

import (
	"fmt"
	"strconv"
	"strings"
)

const (
	policyAsk    = "ask"
	policyVeto   = "veto"
	policyAlways = "always"
)

// hub lifecycle veto window default: [approval]
// default_veto_secs (oz dec 16: both update and reload,
// 120s default).

type approvalPolicy struct {
	Kind   string // ask | veto | always
	Secs   int    // ask expiry / veto window; 0 for always
	Class  string // most specific daemon-assigned class
	Source string // where the policy came from, for audit/log
	// Invalid names the config entry that failed closed, ""
	// when the policy parsed clean.
	Invalid string
}

// String is the wire form carried on the pending entry:
// "ask:180" | "veto:120" | "always".
func (p approvalPolicy) String() string {
	if p.Kind == policyAlways {
		return policyAlways
	}
	return fmt.Sprintf("%s:%d", p.Kind, p.Secs)
}

// parsePolicyValue parses ask | ask:<secs> | veto:<secs> |
// always. veto without a window is invalid (a window is the
// point); secs clamp to 1..3600. ok=false = fail closed.
func parsePolicyValue(raw string) (kind string, secs int, ok bool) {
	raw = strings.ToLower(strings.TrimSpace(raw))
	name, arg, hasArg := strings.Cut(raw, ":")
	switch name {
	case policyAlways:
		if hasArg {
			return "", 0, false
		}
		return policyAlways, 0, true
	case policyAsk, policyVeto:
		if !hasArg {
			if name == policyAsk {
				return policyAsk, 0, true // secs = configured timeout
			}
			return "", 0, false
		}
		n, err := strconv.Atoi(strings.TrimSpace(arg))
		if err != nil || n <= 0 {
			return "", 0, false
		}
		if n > 3600 {
			n = 3600
		}
		return name, n, true
	}
	return "", 0, false
}

// approvalClasses maps a command to its classes, most
// specific first. future modules add their namespace here
// (la.<module>.* as modules land); unknown commands get no
// class and resolve to the default ask.
func approvalClasses(cmd string) []string {
	switch cmd {
	case "hub-update":
		return []string{"hub.update", "hub.lifecycle", "hub"}
	case "hub-reload":
		return []string{"hub.reload", "hub.lifecycle", "hub"}
	case "hub-config-set":
		return []string{"hub.config", "hub.lifecycle", "hub"}
	case "hub-module-update":
		// module.update (docs/module-feed.md): applying
		// module components from the v2 feed. NOT under
		// hub.lifecycle -- module code installs stay ask
		// by default, never a standing auto-yes inherited
		// from the lifecycle veto; policy.module.update=
		// veto:<secs> is oz's explicit move.
		return []string{"module.update", "module"}
	case "play", "pause", "toggle", "stop", "next", "prev",
		"seek", "volume", "mute", "shuffle", "repeat":
		return []string{"player.transport", "player.playback", "player"}
	case "queue", "queue-add", "queue-remove", "queue-remove-many",
		"queue-remove-tracks",
		"queue-clear", "queue-move", "queue-play", "play-index",
		"queue-build", "queue-sort",
		"play-track":
		return []string{"player.queue", "player.playback", "player"}
	case "playlist-load", "playlist-save", "m3u-load":
		return []string{"player.playlist", "player.library", "player"}
	case "eq", "crossfade":
		return []string{"player.audio", "player"}
	case "library-refresh":
		return []string{"player.library", "player"}
	case "status", "queue-list", "system-playlists", "playlist-list":
		return []string{"player.read", "player"}
	case "cast-youtube", "cast-launch", "cast-send",
		"cast-stream", "cast-playlist":
		// la.cast (docs/la-cast.md): agent-initiated
		// casting is carded by default (oz hasn't
		// ruled; spec proposal). policy.cast=always
		// is the explicit ungate; mode=auto does not
		// reach cast (playbackCmds only, below).
		return []string{"cast.launch", "cast"}
	case "cast-remote", "cast-text", "cast-volume-up",
		"cast-volume-down", "cast-mute", "cast-power",
		"cast-input":
		return []string{"cast.control", "cast"}
	case "cast-status", "cast-apps", "cast-pair":
		return []string{"cast.read", "cast"}
	}
	return nil
}

func approvalClass(cmd string) string {
	if classes := approvalClasses(cmd); len(classes) > 0 {
		return classes[0]
	}
	return ""
}

// resolvePolicy is the whole precedence chain in one place.
// explicit policy.* beats legacy; legacy auto_approve csv is
// always for those commands (lifecycle included -- oz writing
// it in his ini is explicit), mode=auto keeps its old meaning
// for playback only and never ungates lifecycle by itself.
func (rt *runtime) resolvePolicy(cmd string) approvalPolicy {
	cfg := rt.cfg
	classes := approvalClasses(cmd)
	class := ""
	if len(classes) > 0 {
		class = classes[0]
	}
	ask := approvalPolicy{Kind: policyAsk,
		Secs: cfg.ApprovalTimeoutEffective(), Class: class}

	// exact command, then classes most-specific first. an
	// invalid explicit value fails closed right here -- it
	// must not fall through to a looser class or legacy rule.
	names := append([]string{cmd}, classes...)
	for _, name := range names {
		raw, present := cfg.ApprovalPolicies[name]
		if !present {
			continue
		}
		kind, secs, ok := parsePolicyValue(raw)
		if !ok {
			ask.Source = "invalid policy." + name + "=" + raw
			ask.Invalid = "policy." + name + "=" + raw
			return ask
		}
		if kind == policyAsk && secs == 0 {
			secs = cfg.ApprovalTimeoutEffective()
		}
		return approvalPolicy{Kind: kind, Secs: secs,
			Class: class, Source: "policy." + name}
	}

	if cfg.AutoApproves(cmd) {
		return approvalPolicy{Kind: policyAlways, Class: class,
			Source: "auto_approve"}
	}
	if playbackCmds[cmd] && cfg.ApprovalModeEffective() == "auto" {
		return approvalPolicy{Kind: policyAlways, Class: class,
			Source: "mode=auto"}
	}
	if isLifecycleVetoCmd(cmd) {
		return approvalPolicy{Kind: policyVeto,
			Secs: cfg.ApprovalDefaultVetoEffective(), Class: class,
			Source: "default"}
	}
	ask.Source = "default"
	return ask
}

// logInvalidPolicy: an invalid policy.* entry fails closed
// to ask; say so in the log every time it governs a request
// (requests are rare, silence here would hide a typo that
// changed behavior).
func (rt *runtime) logInvalidPolicy(p approvalPolicy) {
	if p.Invalid != "" {
		Log(rt.cfg, "approval policy "+p.Invalid+
			" is invalid -- failing closed to ask")
	}
}

// effectivePolicies is the diagnostics readout: configured
// raw entries plus the resolved policy for the commands oz
// is most likely to check (lifecycle + one per playback
// class), so hub_diagnostics shows what will actually happen.
func (rt *runtime) effectivePolicies() map[string]any {
	configured := map[string]any{}
	for name, raw := range rt.cfg.ApprovalPolicies {
		configured[name] = raw
	}
	effective := map[string]any{}
	for _, cmd := range []string{"hub-update", "hub-reload", "hub-config-set",
		"hub-module-update",
		"pause", "queue-add", "playlist-save", "eq",
		"library-refresh"} {
		p := rt.resolvePolicy(cmd)
		effective[cmd] = map[string]any{
			"policy": p.String(), "class": p.Class,
			"source": p.Source,
		}
	}
	return map[string]any{
		"configured":    configured,
		"effective":     effective,
		"timeout_secs":  rt.cfg.ApprovalTimeoutEffective(),
		"default_veto":  fmt.Sprintf("veto:%d", rt.cfg.ApprovalDefaultVetoEffective()),
		"policy_syntax": "policy.<cmd-or-class>=ask[:secs]|veto:<secs>|always",
	}
}
