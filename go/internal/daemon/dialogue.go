package daemon

// mcp dialogues + approvals queue (docs/mcp-dialogues.md, oz
// dec 14 + dec 16 2026): the daemon is the gate. mcp-origin
// commands resolve through the approval policy (policy.go:
// ask / veto:<secs> / always); ask and veto become pending
// approval entries in the hub approvals queue (yes / no /
// other, other = yes-and with text or no-instead with a
// counter-instruction) that oz answers from wpf/keybinds via
// the local protocol. ask silence denies at expiry, veto
// silence auto-approves at lapse. arbitrary
// "__dialogue" requests from mcp render as field forms; the
// answers are the product, nothing executes. local protocol
// commands and remote-origin commands (oz's own /remote/ page)
// never gate -- local control is untouched, ever.
//
// every request/decision lands in an append-only audit jsonl
// (cache_dir/laplaya-mcp-audit.jsonl) and the answer posts
// back to the api async ({token,id,result} ->
// /api/player/command/result) so casu-mcp can wait on it.
// result-post failure logs, never blocks playback or the card.

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

// dialogueField is one rendered input. types: text, choice
// (single-select from options), yes-no-other (other text is
// yes-and or no-instead).
type dialogueField struct {
	ID          string   `json:"id"`
	Label       string   `json:"label"`
	Type        string   `json:"type"`
	Required    bool     `json:"required,omitempty"`
	Placeholder string   `json:"placeholder,omitempty"`
	Multiline   bool     `json:"multiline,omitempty"`
	Options     []string `json:"options,omitempty"`
}

// pendingDialogue is a held approval card or an arbitrary
// dialogue awaiting oz. status carries these verbatim
// (pending_dialogues, oldest first) for wpf to render.
type pendingDialogue struct {
	ID          string          `json:"id"`
	Kind        string          `json:"kind"` // approval | dialogue | proposal
	Title       string          `json:"title"`
	Body        string          `json:"body"`
	Fields      []dialogueField `json:"fields"`
	Origin      string          `json:"origin"`
	Cmd         string          `json:"cmd,omitempty"`  // held command (approval)
	Args        json.RawMessage `json:"args,omitempty"` // held args (approval)
	RequestedAt string          `json:"requested_at"`
	ExpiresAt   string          `json:"expires_at"`
	TimeoutSecs int             `json:"timeout_secs"`
	// approval policy (oz dec 16 2026): daemon-assigned class
	// and resolved policy wire form ("ask:180" | "veto:120"),
	// so the queue/card render the countdown that will
	// actually happen. paused = veto/ask timer held while oz
	// is interacting (other-text focus); remaining_secs is
	// the frozen remainder while paused.
	Class  string `json:"approval_class,omitempty"`
	Policy string `json:"policy,omitempty"`
	// Presentation tier queue|toast|card (presentation.go):
	// proposer-set within daemon class floors; the desktop
	// surface renders toast/card, queue+badge always.
	Presentation  string `json:"presentation,omitempty"`
	Paused        bool   `json:"paused,omitempty"`
	RemainingSecs int    `json:"remaining_secs,omitempty"`
	// card bus (bus.go): when Bus, policy/answers live on the
	// bus and the queue renders bus state — hash, scheduled
	// standing answer, present surfaces.
	Bus             bool     `json:"bus,omitempty"`
	BusHash         string   `json:"card_hash,omitempty"`
	BusScheduledAt  string   `json:"bus_scheduled_at,omitempty"`
	BusScheduledVia string   `json:"bus_scheduled_via,omitempty"`
	BusPresent      []string `json:"bus_present_surfaces,omitempty"`
	// local-agent proposal (proposal.go): notification-only
	// deep link. deck never signs/answers it.
	ApproveURL   string `json:"approve_url,omitempty"`
	ProposalKind string `json:"proposal_kind,omitempty"`
	// SurfaceSeq: surface generation, bumped when a repeat
	// publish escalates past the dedupe window (proposal.go);
	// wpf re-toasts on a bump despite the id being seen.
	SurfaceSeq int `json:"surface_seq,omitempty"`
	// card identity (identity.go): dedupe key + ask-count
	// + last-asked. a repeat ask with the same key
	// coalesces onto this card instead of stacking a
	// second one; surfaces render "asked again xN".
	DedupeKey   string `json:"dedupe_key,omitempty"`
	AskCount    int    `json:"ask_count,omitempty"`
	LastAskedAt string `json:"last_asked_at,omitempty"`
	// Consequence: plain-words yes/no/silence line,
	// generated daemon-side (identity.go); also the
	// opening lines of Body so phone/bus render it too.
	Consequence string `json:"consequence,omitempty"`

	held    Cmd       // approval: command to execute on yes
	expires time.Time // deadline; tick expires past it
	waiters []string  // coalesced repeat request ids

	policyKind      string         // ask | veto (approval)
	paused          bool           // timer held by interaction
	pausedRemaining time.Duration  // frozen remainder while paused
	phoneHash       string         // card_hash pinned at park (phone.go)
	surfacedAt      time.Time      // last surface/escalation (proposal dedupe)
	legacyPolicy    approvalPolicy // build-91 fallback policy
}

type dialogueRequest struct {
	Title       string          `json:"title"`
	Body        string          `json:"body"`
	Fields      []dialogueField `json:"fields"`
	TimeoutSecs int             `json:"timeout_secs"`
	// Presentation: proposer tier queue|toast|card
	// (presentation.go); dialogue default is card.
	Presentation string `json:"presentation,omitempty"`
}

// playbackCmds gate when origin=mcp. readOnlyCmds execute at
// once (still audited + result-posted, so an mcp status query
// gets its answer instead of a wait timeout). everything else
// from mcp -- shutdown, set-token, reload-config, the dialogue
// verbs themselves, unknown verbs -- is refused: an agent must
// never stop the daemon, swap its token, or answer its own card.
var playbackCmds = map[string]bool{
	"play": true, "pause": true, "toggle": true, "stop": true,
	"next": true, "prev": true, "seek": true, "volume": true,
	"mute": true, "shuffle": true, "repeat": true,
	"play-track": true, "queue": true, "queue-add": true,
	"queue-remove": true, "queue-remove-many": true,
	"queue-remove-tracks": true,
	"queue-clear":         true, "queue-move": true, "queue-sort": true,
	"queue-play": true, "play-index": true, "queue-build": true,
	"playlist-load": true, "playlist-save": true, "m3u-load": true,
	"eq": true, "crossfade": true, "library-refresh": true,
}

var readOnlyCmds = map[string]bool{
	"status": true, "queue-list": true,
	"system-playlists": true, "playlist-list": true,
}

func isoNow() string {
	return time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
}

// apply is the gate in front of applyExec (the verb switch).
// origin "" / "local" / "remote" / "local-approved" execute
// immediately; only origin "mcp" is gated or refused.
func (rt *runtime) apply(c Cmd) (bool, map[string]any) {
	switch c.Cmd {
	case "dialogue-list", "dialogue-answer", "dialogue-pause",
		"audit-list", "approval-history", "view-action",
		"hub-action-done":
		if c.Origin == "mcp" {
			return false, rt.refuseMCP(c, "dialogue verbs are local-only")
		}
		return false, rt.applyDialogueVerb(c)
	case "__dialogue":
		return false, rt.requestDialogue(c)
	case "__local_proposal", "__local_proposal_clear":
		if c.Origin != "mcp" {
			return false, map[string]any{"ok": false, "error": "local-agent proposals arrive via casu-mcp api fan-out only"}
		}
		return false, rt.applyLocalProposal(c)
	case "__vault_fill_prompt", "__vault_fill_prompt_clear":
		// vault fill notification (vaultprompt.go):
		// relay fan-out only, metadata allowlisted;
		// the agent owns input, deck notifies only.
		if c.Origin != "mcp" {
			return false, map[string]any{"ok": false, "error": "vault fill prompts arrive via casu-mcp relay fan-out only", "label": vaultLabel("")}
		}
		return false, rt.applyVaultFillPrompt(c)
	case "vault-checkin-item", "vault-prompt-dismiss",
		"vault-prompt-open":
		// signed check-in door + dialog acts: local
		// only, an agent must never dismiss/open its
		// own prompt notification or forge check-in.
		if c.Origin == "mcp" || c.Origin == "remote" {
			return false, rt.refuseMCP(c, "vault prompt verbs are local-only")
		}
		if c.Cmd == "vault-checkin-item" {
			return false, rt.applyVaultCheckinItem(c)
		}
		return false, rt.applyVaultPromptVerb(c)
	case "__bus_enroll":
		// card bus enrollment (bus.go): device token delivered
		// over the command channel, origin mcp only.
		return false, rt.applyBusEnroll(c)
	case "__phone_answer", "__phone_pause":
		// phone approvals (docs/phone-approvals.md): the
		// answer/pause returns from casu-mcp server-side,
		// origin mcp only -- see phone.go.
		return false, rt.applyPhoneVerb(c)
	case "__hub":
		// hub lifecycle (oz dec 15 2026 ~17:07 cst): explicit
		// mcp-triggered update/reload in place. translates to
		// hub-update / hub-reload and resolves through the
		// approval policy (default veto:120, oz dec 16) --
		// see requestHub. distinct from the manifest watcher,
		// which only swaps presentation and never triggers
		// lifecycle.
		return false, rt.requestHub(c)
	case "hub-update", "hub-reload", "hub-config-set",
		"hub-module-update":
		if c.Origin == "remote" {
			return false, rt.refuseMCP(c,
				"hub lifecycle is mcp/local only")
		}
		// per-module scope (oz dec 28 2026): modules is
		// valid only on module-update and must name
		// 1-32 module ids; a malformed scope refuses
		// named, never widens to all modules.
		var hubArgs map[string]any
		_ = json.Unmarshal(c.Args, &hubArgs)
		if problem := validateHubModules(
			strings.TrimPrefix(c.Cmd, "hub-"),
			hubArgs); problem != "" {
			if c.Origin == "mcp" {
				return false, rt.refuseMCP(c, problem)
			}
			return false, map[string]any{"ok": false,
				"error": problem}
		}
		switch c.Origin {
		case "mcp":
			// lifecycle is policy-governed like everything
			// else (oz dec 16): default veto:120, explicit
			// policy.* / auto_approve can move it, mode=auto
			// alone never ungates it.
			return rt.gateApproval(c)
		default: // local / local-approved: never gates
			return false, rt.queueHubAction(c, c.Origin, "yes", "", "", "local")
		}
	case "logia-query":
		// viewer query through the sink (logia_query.go):
		// local only, mcp/remote refused there.
		return false, rt.applyLogiaQuery(c)
	case "__diagnostics", "diagnostics":
		// remote diagnostics (oz dec 16 2026): mcp read-only,
		// no card, audited; remote refused; local verb
		// returns the payload directly. see diagnostics.go.
		return false, rt.applyDiagnostics(c)
	case "__view":
		// presentation, not control: never gates, never
		// executes. mcp-only per spec (api command key).
		if c.Origin != "mcp" {
			return false, map[string]any{"ok": false,
				"error": "__view is mcp-only"}
		}
		return false, rt.presentView(c)
	}
	if c.Origin != "mcp" {
		return rt.applyExec(c)
	}
	switch {
	case readOnlyCmds[c.Cmd] || castReadOnlyCmds[c.Cmd]:
		return rt.executeMCP(c, approvalPolicy{Kind: policyAlways,
			Class: approvalClass(c.Cmd), Source: "read-only"})
	case !playbackCmds[c.Cmd] && !castCmds[c.Cmd]:
		return false, rt.refuseMCP(c, "command not available via mcp: "+c.Cmd)
	default:
		return rt.gateApproval(c)
	}
}

// gateApproval resolves the policy for a gated mcp command
// and acts on it: always executes/queues now, ask and veto
// park a queue entry. the one door every gated command --
// playback and lifecycle alike -- goes through.
func (rt *runtime) gateApproval(c Cmd) (bool, map[string]any) {
	pol := rt.resolvePolicy(c.Cmd)
	rt.logInvalidPolicy(pol)
	if rt.busActive() {
		// card bus governs: even a legacy always parks, the
		// bus global-allow/standing resolution decides, and
		// every surface sees the card (bus.go).
		return false, rt.holdApproval(c, pol)
	}
	if pol.Kind != policyAlways {
		return false, rt.holdApproval(c, pol)
	}
	if isHubCmd(c.Cmd) {
		id := rt.dialogueID(c)
		extra := map[string]any{"decision": "auto-approved",
			"via": "always", "class": pol.Class,
			"policy": pol.String(), "source": pol.Source}
		rt.audit("requested", id, c.Origin, "approval", c.Cmd,
			"mcp request: "+c.Cmd, extra)
		rt.audit("auto-approved", id, c.Origin, "approval", c.Cmd,
			"mcp request: "+c.Cmd, extra)
		held := c
		held.ID = id
		return false, rt.queueHubAction(held, c.Origin,
			"auto-approved", "", "", "always")
	}
	return rt.executeMCP(c, pol)
}

// executeMCP runs an mcp command that skipped the queue
// (policy always, legacy auto_approve / mode=auto, or
// read-only): audit requested + auto-approved + executed,
// post the result. decision is honestly auto-approved,
// never a fake yes; answered_via is "always" for an explicit
// policy and "auto" for the legacy/read-only paths.
func (rt *runtime) executeMCP(c Cmd, pol approvalPolicy) (bool, map[string]any) {
	id := rt.dialogueID(c)
	via := "auto"
	if strings.HasPrefix(pol.Source, "policy.") {
		via = "always"
	}
	extra := map[string]any{"decision": "auto-approved",
		"via": via, "class": pol.Class,
		"policy": pol.String(), "source": pol.Source}
	rt.audit("requested", id, c.Origin, "approval", c.Cmd, "mcp request: "+c.Cmd, extra)
	rt.audit("auto-approved", id, c.Origin, "approval", c.Cmd, "mcp request: "+c.Cmd, extra)
	exit, resp := rt.applyExec(c)
	rt.audit("executed", id, c.Origin, "approval", c.Cmd, "mcp request: "+c.Cmd, extra)
	result := answerResult(id, "approval", "auto-approved", "", "", nil, true, via)
	if resp != nil {
		result["response"] = resp
	}
	rt.postResult(id, c.Origin, result)
	return exit, resp
}

// refuseMCP: mcp asked for something it may never do. audited
// as requested + denied, result posted as a plain no with the
// reason in text -- a veto is a normal result, not an error.
func (rt *runtime) refuseMCP(c Cmd, reason string) map[string]any {
	id := rt.dialogueID(c)
	rt.audit("requested", id, c.Origin, "approval", c.Cmd, "mcp request: "+c.Cmd, nil)
	rt.audit("denied", id, c.Origin, "approval", c.Cmd, "mcp request: "+c.Cmd,
		map[string]any{"decision": "no", "text": reason})
	rt.postResult(id, c.Origin,
		answerResult(id, "approval", "no", "", reason, nil, false, "auto"))
	Log(rt.cfg, "mcp command refused: "+c.Cmd+" ("+reason+")")
	return map[string]any{"ok": false, "error": reason}
}

// dialogueID: the command-channel id when present (results
// correlate on it), else a locally generated one so the card
// is still answerable.
func (rt *runtime) dialogueID(c Cmd) string {
	if c.ID != "" {
		return c.ID
	}
	rt.st.dialogueSeq++
	return fmt.Sprintf("dlg-%d-%d", time.Now().UnixMilli(), rt.st.dialogueSeq)
}

// holdApproval parks the command as an approvals-queue
// entry under its resolved policy. ask: nothing executes
// until dialogue-answer says yes (or other/yes-and), expiry
// denies. veto: same, but silence at lapse auto-approves
// (expireDialogues). interacting pauses the timer
// (dialogue-pause); hiding the queue does not.
func (rt *runtime) holdApproval(c Cmd, pol approvalPolicy) map[string]any {
	cfg, st := rt.cfg, rt.st
	id := rt.dialogueID(c)
	timeout := pol.Secs
	if timeout <= 0 {
		timeout = cfg.ApprovalTimeoutEffective()
	}
	// card identity: the same question asked again while
	// pending coalesces onto the pending card (identity.go)
	// -- one card, ask-count moves, this request waits on
	// the same resolution. no second card, no re-toast, no
	// moved expiry.
	key := approvalIdentity(c, pol)
	if existing := rt.findPendingByKey(key); existing != nil {
		rt.attachAsk(existing, id)
		return map[string]any{"ok": true, "pending": true,
			"id": existing.ID, "kind": "approval",
			"policy": existing.Policy,
			"approval_class": existing.Class,
			"presentation":   existing.Presentation,
			"coalesced":      true,
			"dedupe_key":     key,
			"ask_count":      existing.AskCount}
	}
	now := time.Now()
	tier, tierSource := rt.resolvePresentation(c, "approval")
	consequence := consequenceLine("approval", c.Cmd, pol,
		timeout)
	p := &pendingDialogue{
		ID: id, Kind: "approval",
		Title: "mcp request: " + c.Cmd,
		Body: withConsequence(consequence,
			rt.approvalBody(c, pol)),
		Consequence: consequence,
		DedupeKey:   key, AskCount: 1,
		LastAskedAt: now.UTC().Format("2006-01-02T15:04:05.000Z"),
		Fields: []dialogueField{{ID: "decision", Label: "approve?",
			Type: "yes-no-other", Required: true}},
		Origin: c.Origin, Cmd: c.Cmd, Args: c.Args,
		RequestedAt: now.UTC().Format("2006-01-02T15:04:05.000Z"),
		ExpiresAt:   now.Add(time.Duration(timeout) * time.Second).UTC().Format("2006-01-02T15:04:05.000Z"),
		TimeoutSecs: timeout,
		Class:       pol.Class, Policy: pol.String(),
		Presentation: tier,
		held:         c, expires: now.Add(time.Duration(timeout) * time.Second),
		policyKind: pol.Kind,
	}
	p.legacyPolicy = pol
	st.pendingDialogues = append(st.pendingDialogues, p)
	rt.audit("requested", id, c.Origin, "approval", c.Cmd, p.Title,
		mergeExtra(map[string]any{"class": pol.Class,
			"policy": pol.String(),
			"source": pol.Source, "bus": rt.busActive(),
			"presentation": tier,
			"presentation_source": tierSource},
			identityAuditExtra(p)))
	Log(cfg, fmt.Sprintf("mcp approval pending: %s (%s) -- policy %s, %ds, presentation %s (%s)",
		c.Cmd, id, pol.String(), timeout, tier, tierSource))
	if rt.busActive() {
		rt.busPark(p)
	} else {
		if rt.busEnabled() {
			Log(cfg, "card bus unreachable; build-91 fallback for "+id)
		}
		rt.parkPhoneCard(p)
	}
	writeStatus(cfg, st)
	return map[string]any{"ok": true, "pending": true, "id": id,
		"kind": "approval", "policy": pol.String(),
		"approval_class": pol.Class, "presentation": tier,
		"dedupe_key": key, "ask_count": 1}
}

func (rt *runtime) approvalBody(c Cmd, pol approvalPolicy) string {
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	body := "an mcp agent wants to: " + rt.describeCmd(c, a)
	if t := rt.st.current(); t != nil {
		state := "paused"
		if rt.st.playing {
			state = "playing"
		}
		body += fmt.Sprintf("\n\ncurrently: %s -- %s (%s)", t.Title, t.Artist, state)
	} else {
		body += "\n\ncurrently: nothing playing"
	}
	if len(c.Args) > 0 && string(c.Args) != "{}" && string(c.Args) != "null" {
		args := string(c.Args)
		if len(args) > 500 {
			args = args[:500] + "..."
		}
		body += "\nargs: " + args
	}
	if pol.Kind == policyVeto {
		body += fmt.Sprintf("\n\npolicy %s (%s): auto-approves "+
			"in %ds unless you veto. yes approves now, no vetoes.",
			pol.String(), pol.Class, pol.Secs)
	} else {
		body += fmt.Sprintf("\n\npolicy %s (%s): nothing runs "+
			"until you answer; expiry denies.",
			pol.String(), pol.Class)
	}
	if len([]rune(body)) > 4000 {
		body = string([]rune(body)[:4000])
	}
	return body
}

// describeCmd: plain-language summary of the held command,
// track titles resolved from the library/queue where possible.
func (rt *runtime) describeCmd(c Cmd, a map[string]any) string {
	st := rt.st
	num := func(k string) (float64, bool) { v, ok := a[k].(float64); return v, ok }
	str := func(k string) string { s, _ := a[k].(string); return s }
	trackName := func(id string) string {
		if t, ok := st.library[id]; ok {
			return fmt.Sprintf("%q by %s", t.Title, t.Artist)
		}
		return "track " + id
	}
	switch c.Cmd {
	case "play":
		return "resume playback"
	case "pause":
		return "pause playback"
	case "toggle":
		return "toggle play/pause"
	case "stop":
		return "stop playback"
	case "next":
		return "skip to the next track"
	case "prev":
		return "go to the previous track"
	case "seek":
		if p, ok := num("position"); ok {
			return fmt.Sprintf("seek to %.0fs", p)
		}
		if s, ok := num("seconds"); ok {
			return fmt.Sprintf("seek %+.0fs", s)
		}
		return "seek"
	case "volume":
		if level, ok := num("level"); ok {
			return fmt.Sprintf("set volume to %.0f%%", level*100)
		}
		return "change volume"
	case "mute":
		if v, ok := a["muted"].(bool); ok && v {
			return "mute"
		} else if ok {
			return "unmute"
		}
		return "toggle mute"
	case "shuffle":
		if v, ok := a["on"].(bool); ok && v {
			return "turn shuffle on"
		} else if ok {
			return "turn shuffle off"
		}
		return "toggle shuffle"
	case "repeat":
		if m := str("mode"); m != "" {
			return "set repeat to " + m
		}
		return "cycle repeat mode"
	case "play-track":
		return "play " + trackName(str("track_id")) + " (replaces the queue)"
	case "queue", "queue-add":
		if next, _ := a["next"].(bool); next {
			return "queue " + trackName(str("track_id")) + " next"
		}
		return "queue " + trackName(str("track_id"))
	case "queue-remove":
		if i, ok := num("index"); ok && int(i) >= 0 && int(i) < len(st.queue) {
			t := st.queue[int(i)]
			return fmt.Sprintf("remove %q by %s from the queue (index %d)", t.Title, t.Artist, int(i))
		}
		return "remove a track from the queue"
	case "queue-remove-many":
		if raw, ok := a["indices"].([]any); ok {
			return fmt.Sprintf("remove %d tracks from the queue", len(raw))
		}
		return "remove tracks from the queue"
	case "queue-remove-tracks":
		return fmt.Sprintf("remove %d selected tracks "+
			"from the queue", len(trackIDsArg(a)))
	case "queue-clear":
		return "clear the queue"
	case "queue-move":
		from, _ := num("from")
		to, _ := num("to")
		return fmt.Sprintf("move queue index %.0f to %.0f", from, to)
	case "queue-play", "play-index":
		if i, ok := num("index"); ok && int(i) >= 0 && int(i) < len(st.queue) {
			t := st.queue[int(i)]
			return fmt.Sprintf("play queue index %d: %q by %s", int(i), t.Title, t.Artist)
		}
		return "play a queue index"
	case "queue-build":
		desc := "build a queue from " + str("source")
		if q := str("query"); q != "" {
			desc += fmt.Sprintf(" matching %q", q)
		}
		if play, _ := a["play"].(bool); play {
			desc += " and play it"
		}
		return desc
	case "playlist-load":
		desc := "load playlist " + str("playlist_id")
		if append_, _ := a["append"].(bool); append_ {
			desc = "append playlist " + str("playlist_id") + " to the queue"
		}
		return desc
	case "playlist-save":
		return fmt.Sprintf("save the current queue as playlist %q", str("name"))
	case "m3u-load":
		return "load local playlist file " + str("path")
	case "eq":
		return "change the eq"
	case "crossfade":
		return "change crossfade settings"
	case "library-refresh":
		return "refresh the library"
	case "hub-update":
		desc := "update casu-deck/la.playa in place to the " +
			"latest edge build (download + verify, restart " +
			"ui + daemon, config/token preserved, rollback " +
			"on failure) -- you never touch the tray"
		if r := str("reason"); r != "" {
			desc += "\nreason: " + r
		}
		return desc
	case "hub-module-update":
		desc := "apply module component updates from " +
			"the casu-deck edge feed (hash-diff; module " +
			"tiers only, daemon/shell untouched)"
		// scope shown = scope consented: a per-module
		// pull names its modules on the card; no scope
		// says all modules, never implied.
		if modules, problem := parseHubModules(a); problem != "" {
			desc += "\nmodules: invalid scope (" + problem + ")"
		} else if len(modules) > 0 {
			desc += "\nmodules: " +
				strings.Join(modules, ", ") + " only"
		} else {
			desc += "\nmodules: all modules"
		}
		if r := str("reason"); r != "" {
			desc += "\nreason: " + r
		}
		return desc
	case "hub-reload":
		desc := "reload casu-deck in place (interface " +
			"manifests, config, keybinds, daemon config) " +
			"without restarting"
		if r := str("reason"); r != "" {
			desc += "\nreason: " + r
		}
		return desc
	case "hub-config-set":
		desc := "set casu-deck config: " + describeSettings(a)
		if r := str("reason"); r != "" {
			desc += "\nreason: " + r
		}
		return desc
	default:
		if desc, ok := describeCastCmd(c, a); ok {
			return desc
		}
		return "run " + c.Cmd
	}
}

// requestDialogue validates an arbitrary dialogue and parks
// it. a malformed dialogue is refused, never rendered
// half-broken: audit + result decision "invalid" with the
// reason, no card.
func (rt *runtime) requestDialogue(c Cmd) map[string]any {
	cfg, st := rt.cfg, rt.st
	var req dialogueRequest
	id := rt.dialogueID(c)
	if err := json.Unmarshal(c.Args, &req); err != nil {
		return rt.refuseDialogue(c, id, "", "dialogue args are not valid json: "+err.Error())
	}
	if problem := validateDialogue(req); problem != "" {
		return rt.refuseDialogue(c, id, req.Title, problem)
	}
	timeout := req.TimeoutSecs
	if timeout <= 0 {
		timeout = cfg.DialogueTimeoutEffective()
	}
	if timeout > 3600 {
		timeout = 3600
	}
	key := dialogueIdentity(c, req, timeout)
	if existing := rt.findPendingByKey(key); existing != nil {
		rt.attachAsk(existing, id)
		return map[string]any{"ok": true, "pending": true,
			"id": existing.ID, "kind": "dialogue",
			"presentation": existing.Presentation,
			"coalesced":    true, "dedupe_key": key,
			"ask_count": existing.AskCount}
	}
	now := time.Now()
	tier, tierSource := rt.resolvePresentation(c, "dialogue")
	consequence := consequenceLine("dialogue", "",
		approvalPolicy{Kind: policyAsk}, timeout)
	p := &pendingDialogue{
		ID: id, Kind: "dialogue", Title: req.Title,
		Body:         withConsequence(consequence, req.Body),
		Consequence:  consequence,
		DedupeKey:    key, AskCount: 1,
		LastAskedAt:  now.UTC().Format("2006-01-02T15:04:05.000Z"),
		Presentation: tier,
		Fields:       req.Fields, Origin: c.Origin,
		RequestedAt: now.UTC().Format("2006-01-02T15:04:05.000Z"),
		ExpiresAt:   now.Add(time.Duration(timeout) * time.Second).UTC().Format("2006-01-02T15:04:05.000Z"),
		TimeoutSecs: timeout,
		expires:     now.Add(time.Duration(timeout) * time.Second),
	}
	p.legacyPolicy = approvalPolicy{Kind: policyAsk, Secs: timeout,
		Class: "dialogue", Source: "dialogue"}
	st.pendingDialogues = append(st.pendingDialogues, p)
	rt.audit("requested", id, c.Origin, "dialogue", "__dialogue", req.Title,
		mergeExtra(map[string]any{"presentation": tier,
			"presentation_source": tierSource},
			identityAuditExtra(p)))
	Log(cfg, fmt.Sprintf("mcp dialogue pending: %q (%s, %d fields) -- presentation %s, expires in %ds",
		req.Title, id, len(req.Fields), tier, timeout))
	if rt.busActive() {
		rt.busPark(p)
	} else {
		if rt.busEnabled() {
			Log(cfg, "card bus unreachable; build-91 fallback for "+id)
		}
		rt.parkPhoneCard(p)
	}
	writeStatus(cfg, st)
	return map[string]any{"ok": true, "pending": true, "id": id,
		"kind": "dialogue", "presentation": tier,
		"dedupe_key": key, "ask_count": 1}
}

func (rt *runtime) refuseDialogue(c Cmd, id, title, problem string) map[string]any {
	rt.audit("requested", id, c.Origin, "dialogue", "__dialogue", title, nil)
	rt.audit("denied", id, c.Origin, "dialogue", "__dialogue", title,
		map[string]any{"decision": "invalid", "text": problem})
	rt.postResult(id, c.Origin,
		answerResult(id, "dialogue", "invalid", "", problem, nil, false, "auto"))
	Log(rt.cfg, "mcp dialogue refused: "+problem)
	return map[string]any{"ok": false, "error": problem}
}

var dialogueIDRe = regexp.MustCompile(`^[a-z0-9_-]{1,64}$`)

// validateDialogue enforces the spec caps: title 200, body
// 4000, fields 12, options 24, ids [a-z0-9_-]{1,64} unique,
// field types text|choice|yes-no-other. returns "" when valid.
func validateDialogue(req dialogueRequest) string {
	if strings.TrimSpace(req.Title) == "" {
		return "dialogue title is required"
	}
	if len([]rune(req.Title)) > 200 {
		return "dialogue title over 200 chars"
	}
	if len([]rune(req.Body)) > 4000 {
		return "dialogue body over 4000 chars"
	}
	if len(req.Fields) == 0 {
		return "dialogue needs at least one field"
	}
	if len(req.Fields) > 12 {
		return "dialogue over 12 fields"
	}
	seen := map[string]bool{}
	for _, f := range req.Fields {
		if !dialogueIDRe.MatchString(f.ID) {
			return "bad field id: " + f.ID
		}
		if seen[f.ID] {
			return "duplicate field id: " + f.ID
		}
		seen[f.ID] = true
		if strings.TrimSpace(f.Label) == "" {
			return "field " + f.ID + " needs a label"
		}
		switch f.Type {
		case "text", "yes-no-other":
		case "choice":
			if len(f.Options) == 0 {
				return "choice field " + f.ID + " needs options"
			}
			if len(f.Options) > 24 {
				return "choice field " + f.ID + " over 24 options"
			}
		default:
			return "field " + f.ID + " has unknown type: " + f.Type
		}
	}
	return ""
}

// applyDialogueVerb: local protocol dialogue-list /
// dialogue-answer / audit-list. local only (apply refuses mcp).
func (rt *runtime) applyDialogueVerb(c Cmd) map[string]any {
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	if a == nil {
		a = map[string]any{}
	}
	switch c.Cmd {
	case "dialogue-list":
		return map[string]any{"ok": true,
			"pending_dialogues": pendingSnapshot(rt.st)}
	case "audit-list":
		limit := 20
		if n, ok := a["limit"].(float64); ok && n > 0 {
			limit = int(n)
		}
		if limit > 500 {
			limit = 500
		}
		return map[string]any{"ok": true, "audit": auditSnapshot(rt.st, limit)}
	case "approval-history":
		return rt.approvalHistoryVerb(a)
	case "dialogue-answer":
		return rt.answerDialogue(a)
	case "dialogue-pause":
		return rt.pauseDialogue(a)
	case "view-action":
		return rt.viewAction(a)
	case "hub-action-done":
		return rt.hubActionDone(a)
	}
	return map[string]any{"ok": false, "error": "unknown dialogue verb"}
}

// answerDialogue resolves a pending card from the desktop
// (dialogue-answer local verb; via defaults wpf, keybinds
// pass via=keybind). approval: yes and other/yes-and
// execute the held command (origin local-approved, so it
// never re-gates); no and other/no-instead drop it.
// dialogue: nothing executes, the answers are the product.
// either way audit + result post + phone resolved post.
func (rt *runtime) answerDialogue(a map[string]any) map[string]any {
	return rt.answerDialogueVia(a, "")
}

// answerDialogueVia is the one resolution core every
// surface shares. forcedVia non-empty (phone) overrides
// any via in args -- a surface cannot claim another's name
// in audit/result. first answer wins: the card leaves
// pendingDialogues here, on the main loop, so the losing
// surface's answer finds nothing.
func (rt *runtime) answerDialogueVia(a map[string]any,
	forcedVia string) map[string]any {
	cfg, st := rt.cfg, rt.st
	str := func(k string) string { s, _ := a[k].(string); return s }
	id, decision := str("id"), str("decision")
	otherKind, text, via := str("other_kind"), str("text"), str("via")
	if forcedVia != "" {
		via = forcedVia
	}
	if via == "" {
		via = "wpf"
	}
	idx := -1
	for i, p := range st.pendingDialogues {
		if p.ID == id {
			idx = i
			break
		}
	}
	if idx < 0 {
		return map[string]any{"ok": false, "error": "no such pending dialogue: " + id}
	}
	p := st.pendingDialogues[idx]
	if p.Kind == "proposal" {
		return map[string]any{"ok": false, "error": "local-agent proposals sign on the phone approve origin; deck is notification-only"}
	}
	if p.Bus && a["_bus_resolution"] != true {
		// desktop answer on a bus card posts to the bus; the
		// resolution event (whoever answered first) executes
		// through this same core with _bus_resolution set.
		return rt.busAnswer(p, a, via)
	}
	if decision == "" && p.Kind == "dialogue" {
		decision = "yes" // submitted form; answers carry the content
	}
	if decision != "yes" && decision != "no" && decision != "other" {
		return map[string]any{"ok": false, "error": "decision must be yes|no|other"}
	}
	if decision == "other" {
		if otherKind == "" {
			otherKind = "no-instead" // fail closed: other without a toggle denies
		}
		if otherKind != "yes-and" && otherKind != "no-instead" {
			return map[string]any{"ok": false, "error": "other_kind must be yes-and|no-instead"}
		}
	} else {
		otherKind = ""
	}
	answers, _ := a["answers"].(map[string]any)
	st.pendingDialogues = append(st.pendingDialogues[:idx], st.pendingDialogues[idx+1:]...)

	executed := false
	queued := false
	if p.Kind == "approval" {
		event := map[string]string{"yes": "approved", "no": "denied", "other": "other"}[decision]
		rt.audit(event, p.ID, p.Origin, p.Kind, p.Cmd, p.Title,
			mergeExtra(map[string]any{"decision": decision,
				"other_kind": otherKind,
				"text": text, "via": via,
				"class": p.Class, "policy": p.Policy},
				identityAuditExtra(p)))
		if decision == "yes" || (decision == "other" && otherKind == "yes-and") {
			held := p.held
			held.Origin = "local-approved" // approved by oz; never re-gate
			if isHubCmd(p.Cmd) {
				// the shell (wpf) owns update/reload; the
				// daemon queues the approved action in
				// status and the result posts only when
				// wpf reports hub-action-done (or it
				// expires unclaimed). no result yet --
				// executed is not true until it happens.
				hubDecision := decision
				if rd, _ := a["_result_decision"].(string); rd != "" {
					hubDecision = rd
				}
				held.ID = p.ID
				rt.queueHubAction(held, p.Origin, hubDecision, otherKind, text, via)
				rt.attachHubWaiters(held.ID, p)
				queued = true
			} else {
				rt.apply(held)
				executed = true
				rt.audit("executed", p.ID, p.Origin, p.Kind, p.Cmd, p.Title,
					map[string]any{"decision": decision, "via": via})
			}
		}
		if answers == nil {
			answers = map[string]any{"decision": map[string]any{
				"decision": decision, "other_kind": nilOr(otherKind), "text": nilOr(text)}}
		}
	} else {
		rt.audit("answered", p.ID, p.Origin, p.Kind, "__dialogue", p.Title,
			mergeExtra(map[string]any{"decision": decision,
				"other_kind": otherKind,
				"text": text, "via": via, "answers": answers},
				identityAuditExtra(p)))
	}
	if !queued {
		resultDecision := decision
		if rd, _ := a["_result_decision"].(string); rd != "" {
			resultDecision = rd // bus auto/global: auto-approved
		}
		rt.postResultWaiters(p,
			answerResult(p.ID, p.Kind, resultDecision, otherKind, text, answers, executed, via))
	}
	// card resolved either way (hub queued = answered, the
	// action executes after): phone list shows the surface.
	// bus cards fan out on the bus instead of the relay.
	if !p.Bus {
		rt.postPhoneResolved(p.ID, via, decision)
	}
	Log(cfg, fmt.Sprintf("mcp %s %s: decision=%s other_kind=%s executed=%v queued=%v via=%s",
		p.Kind, p.ID, decision, otherKind, executed, queued, via))
	writeStatus(cfg, st)
	return map[string]any{"ok": true, "id": p.ID, "kind": p.Kind,
		"decision": decision, "executed": executed, "queued": queued}
}

// pauseDialogue holds/releases a pending approval's timer
// while oz is interacting with it (other-text focus/typing
// in the queue or card). local only. closing/hiding the
// queue never calls this -- a veto window lapsing unseen is
// the point for updates; interacting is the signal oz is
// mid-decision and the countdown must not run out under him.
func (rt *runtime) pauseDialogue(a map[string]any) map[string]any {
	id, _ := a["id"].(string)
	paused, _ := a["paused"].(bool)
	for _, p := range rt.st.pendingDialogues {
		if p.ID != id {
			continue
		}
		if p.Kind != "approval" {
			return map[string]any{"ok": false,
				"error": "only approvals pause: " + id}
		}
		if p.Bus {
			// bus owns schedule+expiry; local mirror updates
			// optimistically, bus event syncs the truth.
			action := "resume"
			if paused {
				action = "pause"
			}
			rt.busObject(p, action)
		}
		now := time.Now()
		if paused && !p.paused {
			p.pausedRemaining = time.Until(p.expires)
			if p.pausedRemaining < 0 {
				p.pausedRemaining = 0
			}
			p.paused, p.Paused = true, true
			p.RemainingSecs = int(p.pausedRemaining.Seconds() + 0.999)
		} else if !paused && p.paused {
			p.expires = now.Add(p.pausedRemaining)
			p.ExpiresAt = p.expires.UTC().Format(
				"2006-01-02T15:04:05.000Z")
			p.paused, p.Paused = false, false
			p.RemainingSecs = 0
		}
		rt.holderPauseResume(p, paused)
		writeStatus(rt.cfg, rt.st)
		return map[string]any{"ok": true, "id": id,
			"paused": p.Paused, "remaining_secs": p.RemainingSecs}
	}
	return map[string]any{"ok": false,
		"error": "no such pending dialogue: " + id}
}

// expireDialogues resolves entries past their deadline:
// ask approvals and dialogues time out as a denial /
// explicit decision, veto approvals auto-approve (silence
// was the consent oz configured). paused entries never
// expire. called from tick; all veto timers run
// concurrently, each entry on its own deadline.
func (rt *runtime) expireDialogues(now time.Time) {
	cfg, st := rt.cfg, rt.st
	if st.cardsDormant {
		return // predecessor generation owns expiry
	}
	if len(st.pendingDialogues) == 0 {
		return
	}
	kept := st.pendingDialogues[:0]
	expired := []*pendingDialogue{}
	for _, p := range st.pendingDialogues {
		if p.Bus && (rt.busActive() ||
			now.Before(p.expires.Add(60*time.Second))) {
			// bus owns expiry/schedule; only a dead bus past
			// expiry+grace resolves locally (fail closed,
			// never execute late, never hang).
			kept = append(kept, p)
			continue
		}
		if p.Bus {
			Log(cfg, "card bus unreachable past expiry+grace for "+
				p.ID+"; resolving timeout locally")
			p.Bus = false
			p.policyKind = policyAsk // timeout, never local lapse
		}
		if !p.paused && now.After(p.expires) {
			expired = append(expired, p)
		} else {
			kept = append(kept, p)
		}
	}
	if len(expired) == 0 {
		return
	}
	st.pendingDialogues = kept
	for _, p := range expired {
		if p.Kind == "approval" && p.policyKind == policyVeto {
			rt.lapseApproval(p)
			continue
		}
		cmd := p.Cmd
		if cmd == "" {
			cmd = "__dialogue"
		}
		if p.Kind == "proposal" {
			rt.audit("timeout", p.ID, p.Origin, p.Kind, "__local_proposal", p.Title,
				mergeExtra(map[string]any{"decision": "expired",
					"via": "timeout"}, identityAuditExtra(p)))
			Log(cfg, fmt.Sprintf("local-agent proposal expired: %s (%s) -- cleared", p.Title, p.ID))
			continue
		}
		rt.audit("timeout", p.ID, p.Origin, p.Kind, cmd, p.Title,
			mergeExtra(map[string]any{"decision": "timeout",
				"via": "timeout",
				"class": p.Class, "policy": p.Policy},
				identityAuditExtra(p)))
		rt.postResultWaiters(p,
			answerResult(p.ID, p.Kind, "timeout", "", "", nil, false, "timeout"))
		rt.postPhoneResolved(p.ID, "timeout", "timeout")
		Log(cfg, fmt.Sprintf("mcp %s timed out: %s (%s) -- not executed", p.Kind, p.Title, p.ID))
	}
	writeStatus(cfg, st)
}

// lapseApproval executes a veto entry whose window ran out
// unvetoed, exactly as a yes would -- except the record
// stays honest: decision auto-approved, answered_via
// veto-window, never a fake yes from oz. hub commands queue
// the hub action with that decision, so the final
// hub_update/hub_reload result carries it too.
func (rt *runtime) lapseApproval(p *pendingDialogue) {
	extra := mergeExtra(map[string]any{
		"decision": "auto-approved",
		"via": "veto-window", "class": p.Class,
		"policy": p.Policy}, identityAuditExtra(p))
	rt.audit("auto-approved", p.ID, p.Origin, p.Kind, p.Cmd,
		p.Title, extra)
	rt.postPhoneResolved(p.ID, "veto-window", "auto-approved")
	held := p.held
	held.Origin = "local-approved" // policy-approved; never re-gate
	held.ID = p.ID
	if isHubCmd(p.Cmd) {
		rt.queueHubAction(held, p.Origin, "auto-approved",
			"", "", "veto-window")
		rt.attachHubWaiters(held.ID, p)
		Log(rt.cfg, fmt.Sprintf(
			"mcp approval veto window lapsed: %s (%s) -- auto-approved, hub action queued",
			p.Cmd, p.ID))
		return
	}
	rt.apply(held)
	rt.audit("executed", p.ID, p.Origin, p.Kind, p.Cmd, p.Title, extra)
	rt.postResultWaiters(p,
		answerResult(p.ID, p.Kind, "auto-approved", "", "",
			nil, true, "veto-window"))
	Log(rt.cfg, fmt.Sprintf(
		"mcp approval veto window lapsed: %s (%s) -- auto-approved, executed",
		p.Cmd, p.ID))
}

func nilOr(s string) any {
	if s == "" {
		return nil
	}
	return s
}

// answerResult is the spec answer shape posted to the api.
func answerResult(id, kind, decision, otherKind, text string,
	answers map[string]any, executed bool, via string) map[string]any {
	return map[string]any{
		"id": id, "kind": kind, "decision": decision,
		"other_kind": nilOr(otherKind), "text": nilOr(text),
		"answers": answers, "executed": executed,
		"answered_at": isoNow(), "answered_via": via,
	}
}

// postResult: async off the main loop via guard; failure logs,
// never blocks playback or the card. only mcp-origin requests
// with a command id post -- local/remote never wait on results.
func (rt *runtime) postResult(id, origin string, result map[string]any) {
	if origin != "mcp" || id == "" {
		return
	}
	if rt.resultPoster != nil { // test hook
		rt.resultPoster(result)
		return
	}
	snap := rt.snap.Load()
	if snap == nil {
		snap = rt.cfg
	}
	body := map[string]any{"token": snap.Token, "id": id, "result": result}
	rt.guard("result-post", func() {
		// bounded retry: an answer oz gave must not die on one
		// transient network/5xx blip. 4xx is permanent, no retry.
		for attempt := 0; attempt < 4; attempt++ {
			if attempt > 0 {
				time.Sleep(time.Duration(attempt*attempt) * 2 * time.Second)
			}
			status, _, err := apiCall(snap, apiTimeoutFor(snap), "POST",
				"/api/player/command/result", body)
			switch {
			case err == nil && status < 300:
				return
			case err == nil && status < 500:
				Log(snap, fmt.Sprintf("mcp result post rejected (%s): http %d", id, status))
				return
			case attempt == 3 && err != nil:
				Log(snap, "mcp result post failed ("+id+"): "+err.Error())
			case attempt == 3:
				Log(snap, fmt.Sprintf("mcp result post rejected (%s): http %d", id, status))
			}
		}
	})
}

// --- hub lifecycle: mcp-triggered update/reload (oz dec 15
// 2026 ~17:07 cst) ---
//
// "a way to trigger updates or reloads from the mcp connector
// and have it do it in place so i never even have to do the
// thing." the manifest watcher invariant stands: file changes
// only swap presentation. this is the explicit counterpart --
// hub_update / hub_reload mcp tools post __hub, the daemon
// resolves the approval policy (default veto:120), and on
// approval -- yes, or veto lapse -- queues a hub action
// (hub_actions) for the wpf shell, which owns self-update and
// manifest/config reload. wpf reports hub-action-done; only
// then does the daemon audit executed/failed and post the
// result casu-mcp is waiting on. an action wpf never claims
// (shell not running) expires with an honest timeout result,
// never silence. duplicate pending/queued actions of the same
// kind are refused -- one update at a time.

// isHubCmd: commands the shell executes via a queued hub
// action (hub_actions in status, hub-action-done reports).
func isHubCmd(cmd string) bool {
	return cmd == "hub-update" || cmd == "hub-reload" ||
		cmd == "hub-config-set" || cmd == "hub-module-update"
}

// isLifecycleVetoCmd: the subset whose built-in default
// policy is veto:<default_veto_secs>. hub-module-update is
// deliberately absent -- module.update defaults to ask
// (docs/module-feed.md, hot-swap principle: module-install
// class stays ask, never standing-answer by default).
func isLifecycleVetoCmd(cmd string) bool {
	return cmd == "hub-update" || cmd == "hub-reload" ||
		cmd == "hub-config-set"
}

// hubAction is an approved lifecycle action awaiting (or
// being executed by) the wpf shell. status carries these
// verbatim (hub_actions) for wpf to claim by id.
type hubAction struct {
	ID     string `json:"id"`
	Action string `json:"action"` // update | reload | config-set | module-update
	// Modules: per-module scope for module-update
	// (oz dec 28 2026); empty = all modules. rides
	// status hub_actions + pending-card persistence
	// so the scope oz approved is the scope applied.
	Modules     []string        `json:"modules,omitempty"`
	Settings    json.RawMessage `json:"settings,omitempty"`
	Reason      string          `json:"reason,omitempty"`
	Origin      string          `json:"origin"`
	RequestedAt string          `json:"requested_at"`
	ExpiresAt   string          `json:"expires_at"`

	decision  string // yes | other (yes-and) | auto-approved
	otherKind string
	text      string // other/yes-and text, returned in result
	via       string
	expires   time.Time
	waiters   []string // coalesced repeat request ids
	dedupeKey string
	askCount  int
}

const hubActionTTLSecs = 600

// per-module component-scoped pull (oz dec 28 2026:
// a module update never drags the shell, and now one
// module's update never drags the other modules
// either). module-update accepts an optional modules
// list naming exactly the modules to apply; absent =
// all modules, as before. a present-but-malformed
// scope refuses named -- it must never silently widen
// to all modules.
var moduleIDRe = regexp.MustCompile(
	`^[a-z0-9][a-z0-9._-]*$`)

const maxHubModules = 32

// validModuleID: id shape ^[a-z0-9][a-z0-9._-]*$,
// max 64 chars (la.pet, la.irc, la.logos).
func validModuleID(id string) bool {
	return len(id) <= 64 && moduleIDRe.MatchString(id)
}

// validateModuleIDs checks a decoded id list and
// returns it deduped (first occurrence wins, order
// kept) or the refusal reason.
func validateModuleIDs(ids []string) ([]string, string) {
	if len(ids) == 0 || len(ids) > maxHubModules {
		return nil, "module-update modules must name " +
			"1-32 module ids"
	}
	seen := map[string]bool{}
	out := []string{}
	for _, id := range ids {
		if !validModuleID(id) {
			return nil, fmt.Sprintf(
				"module-update modules has bad "+
					"module id %.80q (want "+
					"^[a-z0-9][a-z0-9._-]*$, "+
					"max 64 chars)", id)
		}
		if !seen[id] {
			seen[id] = true
			out = append(out, id)
		}
	}
	return out, ""
}

// parseHubModules reads the optional modules scope
// from hub args. absent = nil, "" (all modules);
// present must be an array of 1-32 module id strings.
func parseHubModules(a map[string]any) ([]string, string) {
	raw, present := a["modules"]
	if !present {
		return nil, ""
	}
	arr, ok := raw.([]any)
	if !ok {
		return nil, "module-update modules must be " +
			"an array of module ids"
	}
	ids := make([]string, 0, len(arr))
	for _, item := range arr {
		id, ok := item.(string)
		if !ok {
			return nil, "module-update modules " +
				"entries must be module id strings"
		}
		ids = append(ids, id)
	}
	return validateModuleIDs(ids)
}

// validateHubModules: modules scope belongs to
// module-update alone; on any other hub action its
// presence refuses named instead of being ignored
// (an ignored scope would apply wider than asked).
func validateHubModules(action string,
	a map[string]any) string {
	if action != "module-update" {
		if _, present := a["modules"]; present {
			return "modules scope is only valid " +
				"on module-update, not " + action
		}
		return ""
	}
	_, problem := parseHubModules(a)
	return problem
}

// config-set settings validation (daemon side; wpf
// re-validates against the options registry and refuses
// secrets/unknown keys there too).
func validateConfigSettings(a map[string]any) string {
	raw, ok := a["settings"].([]any)
	if !ok || len(raw) == 0 || len(raw) > 16 {
		return "config-set needs settings: 1-16 entries"
	}
	for _, item := range raw {
		m, ok := item.(map[string]any)
		if !ok {
			return "config-set setting must be an object"
		}
		section, _ := m["section"].(string)
		key, _ := m["key"].(string)
		value, _ := m["value"].(string)
		if !validConfigName(section) || !validConfigName(key) {
			return "config-set bad section/key"
		}
		lower := strings.ToLower(section + "." + key)
		for _, bad := range []string{"token", "secret",
			"password", "passcode", "credential", "auth."} {
			if strings.Contains(lower, bad) {
				return "config-set refuses secret keys: " + lower
			}
		}
		if len(value) > 500 || strings.ContainsAny(value, "\r\n\x00") {
			return "config-set bad value for " + lower
		}
	}
	return ""
}

func validConfigName(s string) bool {
	if s == "" || len(s) > 64 {
		return false
	}
	for _, r := range s {
		if !(r >= 'a' && r <= 'z' || r >= '0' && r <= '9' ||
			r == '_' || r == '-' || r == '.') {
			return false
		}
	}
	return true
}

func describeSettings(a map[string]any) string {
	raw, _ := a["settings"].([]any)
	parts := []string{}
	for _, item := range raw {
		if m, ok := item.(map[string]any); ok {
			parts = append(parts, fmt.Sprintf("[%v] %v=%v",
				m["section"], m["key"], m["value"]))
		}
	}
	return strings.Join(parts, ", ")
}

// requestHub validates a __hub command and gates it.
func (rt *runtime) requestHub(c Cmd) map[string]any {
	if c.Origin != "mcp" {
		return map[string]any{"ok": false, "error": "__hub is mcp-only"}
	}
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	action, _ := a["action"].(string)
	if action != "update" && action != "reload" &&
		action != "config-set" && action != "module-update" {
		return rt.refuseMCP(c,
			"hub action must be update|reload|config-set|module-update")
	}
	if action == "config-set" {
		if problem := validateConfigSettings(a); problem != "" {
			return rt.refuseMCP(c, problem)
		}
	}
	if problem := validateHubModules(action, a); problem != "" {
		return rt.refuseMCP(c, problem)
	}
	held := Cmd{Cmd: "hub-" + action, Args: c.Args,
		Origin: c.Origin, ID: c.ID}
	// one queued action of a kind at a time: a second
	// while one is queued is refused, audited, and
	// answered as a plain no with the reason. a second
	// while one is merely pending goes through card
	// identity in gateApproval: same question coalesces
	// onto the pending card, widened scope (different
	// config-set settings) is a new card.
	for _, h := range rt.st.hubActions {
		if "hub-"+h.Action == held.Cmd {
			return rt.refuseMCP(held, held.Cmd+" already queued")
		}
	}
	_, resp := rt.gateApproval(held)
	return resp
}

// queueHubAction parks an approved (or local) lifecycle
// action for wpf. audit hub-queued; result posts on done.
// origin is the request's origin (mcp for gated, local for
// direct) -- NOT held.Origin, which answerDialogue rewrote
// to local-approved; the result posts against mcp only.
func (rt *runtime) queueHubAction(c Cmd, origin, decision,
	otherKind, text, via string) map[string]any {
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	reason, _ := a["reason"].(string)
	if len([]rune(reason)) > 500 {
		reason = string([]rune(reason)[:500])
	}
	// scope re-validated at queue: entry points refuse
	// malformed modules before gating, so a problem
	// here means held/persisted args slipped past --
	// queue nothing rather than widen to all modules.
	action := strings.TrimPrefix(c.Cmd, "hub-")
	if problem := validateHubModules(action, a); problem != "" {
		Log(rt.cfg, "hub action not queued: "+problem)
		return map[string]any{"ok": false,
			"error": problem}
	}
	modules, _ := parseHubModules(a)
	now := time.Now()
	var settings json.RawMessage
	if c.Cmd == "hub-config-set" {
		if raw, err := json.Marshal(a["settings"]); err == nil {
			settings = raw
		}
	}
	h := &hubAction{
		ID: rt.dialogueID(c), Action: action,
		Modules: modules,
		Reason:  reason, Origin: origin, Settings: settings,
		RequestedAt: now.UTC().Format("2006-01-02T15:04:05.000Z"),
		ExpiresAt: now.Add(hubActionTTLSecs * time.Second).
			UTC().Format("2006-01-02T15:04:05.000Z"),
		decision: decision, otherKind: otherKind, text: text,
		via: via, expires: now.Add(hubActionTTLSecs * time.Second),
	}
	// local commands carry no api id; the generated id is
	// what wpf claims/reports against either way.
	rt.st.hubActions = append(rt.st.hubActions, h)
	extra := map[string]any{"decision": decision,
		"via": via}
	scope := ""
	if len(h.Modules) > 0 {
		extra["modules"] = h.Modules
		scope = " modules: " +
			strings.Join(h.Modules, ", ") + " only"
	}
	rt.audit("hub-queued", h.ID, origin, "approval", c.Cmd,
		"mcp request: "+c.Cmd, extra)
	Log(rt.cfg, "hub action queued for wpf: "+c.Cmd+
		" ("+h.ID+")"+scope)
	writeStatus(rt.cfg, rt.st)
	resp := map[string]any{"ok": true, "queued": true,
		"id": h.ID, "action": h.Action}
	if len(h.Modules) > 0 {
		resp["modules"] = h.Modules
	}
	return resp
}

// hubActionDone: wpf reports the outcome (local only).
// phase "applying" is terminal for the result channel: the
// update is staged+verified and the shell is about to stop
// the daemon and restart into the new build, so this is the
// last moment a result can post. detail says exactly that.
func (rt *runtime) hubActionDone(a map[string]any) map[string]any {
	str := func(k string) string { s, _ := a[k].(string); return s }
	id, detail, phase := str("id"), str("detail"), str("phase")
	ok, _ := a["ok"].(bool)
	idx := -1
	for i, h := range rt.st.hubActions {
		if h.ID == id {
			idx = i
			break
		}
	}
	if idx < 0 {
		return map[string]any{"ok": false,
			"error": "no such hub action: " + id}
	}
	h := rt.st.hubActions[idx]
	rt.st.hubActions = append(rt.st.hubActions[:idx],
		rt.st.hubActions[idx+1:]...)
	if len([]rune(detail)) > 1000 {
		detail = string([]rune(detail)[:1000])
	}
	event := "executed"
	if !ok {
		event = "hub-failed"
	}
	rt.audit(event, h.ID, h.Origin, "approval", "hub-"+h.Action,
		"mcp request: hub-"+h.Action,
		mergeExtra(map[string]any{"decision": h.decision,
			"via": h.via,
			"detail": detail, "phase": phase},
			hubIdentityExtra(h)))
	result := answerResult(h.ID, "approval", h.decision,
		h.otherKind, h.text, nil, ok, h.via)
	result["action"] = h.Action
	result["detail"] = detail
	if phase != "" {
		result["phase"] = phase
	}
	rt.postHubResultWaiters(h, result)
	Log(rt.cfg, fmt.Sprintf("hub action done: hub-%s ok=%v phase=%s detail=%s",
		h.Action, ok, phase, detail))
	writeStatus(rt.cfg, rt.st)
	return map[string]any{"ok": true, "id": h.ID, "action": h.Action}
}

// expireHubActions: an approved action the shell never
// claimed (wpf not running) resolves as an honest timeout
// result -- approved but not executed -- never silence.
func (rt *runtime) expireHubActions(now time.Time) {
	if rt.st.cardsDormant {
		return
	}
	if len(rt.st.hubActions) == 0 {
		return
	}
	kept := rt.st.hubActions[:0]
	expired := []*hubAction{}
	for _, h := range rt.st.hubActions {
		if now.After(h.expires) {
			expired = append(expired, h)
		} else {
			kept = append(kept, h)
		}
	}
	if len(expired) == 0 {
		return
	}
	rt.st.hubActions = kept
	for _, h := range expired {
		detail := "approved but the casu-deck shell never " +
			"claimed it (wpf not running?); not executed"
		rt.audit("timeout", h.ID, h.Origin, "approval",
			"hub-"+h.Action, "mcp request: hub-"+h.Action,
			mergeExtra(map[string]any{"decision": "timeout",
				"detail": detail}, hubIdentityExtra(h)))
		result := answerResult(h.ID, "approval", "timeout",
			"", "", nil, false, "timeout")
		result["action"] = h.Action
		result["detail"] = detail
		rt.postHubResultWaiters(h, result)
		Log(rt.cfg, "hub action expired unclaimed: hub-"+h.Action+" ("+h.ID+")")
	}
	writeStatus(rt.cfg, rt.st)
}

func hubActionsSnapshot(st *state) []map[string]any {
	out := []map[string]any{}
	for _, h := range st.hubActions {
		entry := map[string]any{
			"id": h.ID, "action": h.Action, "reason": h.Reason,
			"origin": h.Origin, "requested_at": h.RequestedAt,
			"expires_at": h.ExpiresAt, "settings": h.Settings,
		}
		// scope rides only when scoped: absent modules
		// is the all-modules wire form wpf already reads.
		if len(h.Modules) > 0 {
			entry["modules"] = h.Modules
		}
		out = append(out, entry)
	}
	return out
}

// --- audit ---

func (rt *runtime) audit(event, id, origin, kind, cmd, title string, extra map[string]any) {
	entry := map[string]any{
		"ts": isoNow(), "event": event, "id": id, "origin": origin,
		"kind": kind, "cmd": cmd, "title": title,
	}
	for k, v := range extra {
		if s, ok := v.(string); ok && s == "" && k != "text" {
			continue // keep lines lean: no empty other_kind/via noise
		}
		entry[k] = v
	}
	st := rt.st
	if rt.holder != nil {
		// holder-owned audit append (holder.go): same
		// jsonl, same tail cap, through the sink seam.
		if err := rt.holder.audit.Append(entry); err != nil {
			Log(rt.cfg, "mcp audit write failed: "+err.Error())
		}
		st.auditTail = rt.holder.audit.Tail(500)
		return
	}
	st.auditTail = append(st.auditTail, entry)
	if len(st.auditTail) > 500 {
		st.auditTail = st.auditTail[len(st.auditTail)-500:]
	}
	b, err := json.Marshal(entry)
	if err != nil {
		return
	}
	path := filepath.Join(rt.cfg.CacheDir, "laplaya-mcp-audit.jsonl")
	f, err := os.OpenFile(path, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644)
	if err != nil {
		Log(rt.cfg, "mcp audit write failed: "+err.Error())
		return
	}
	_, _ = f.Write(append(b, '\n'))
	_ = f.Close()
}

// loadAuditTail seeds the in-memory tail from the jsonl at
// boot so the audit window shows history across restarts.
func (rt *runtime) loadAuditTail() {
	if rt.holder != nil {
		_ = rt.holder.audit.LoadTail(100)
		rt.st.auditTail = rt.holder.audit.Tail(500)
		return
	}
	b, err := os.ReadFile(filepath.Join(rt.cfg.CacheDir, "laplaya-mcp-audit.jsonl"))
	if err != nil {
		return
	}
	lines := strings.Split(strings.TrimSpace(string(b)), "\n")
	if len(lines) > 100 {
		lines = lines[len(lines)-100:]
	}
	for _, line := range lines {
		var entry map[string]any
		if json.Unmarshal([]byte(line), &entry) == nil && entry != nil {
			rt.st.auditTail = append(rt.st.auditTail, entry)
		}
	}
}

func auditSnapshot(st *state, limit int) []map[string]any {
	out := []map[string]any{}
	tail := st.auditTail
	if len(tail) > limit {
		tail = tail[len(tail)-limit:]
	}
	return append(out, tail...)
}

// pendingSnapshot: full schemas, oldest first, as plain maps
// for status/protocol json.
func pendingSnapshot(st *state) []map[string]any {
	out := []map[string]any{}
	for _, p := range st.pendingDialogues {
		b, _ := json.Marshal(p)
		var m map[string]any
		_ = json.Unmarshal(b, &m)
		out = append(out, m)
	}
	return out
}

// --- agent-presented views (oz dec 14 ~14:06 cst) ---
//
// dialogues extract answers; views present state. a view is a
// persistent named panel the agent creates and updates by
// re-posting the same view_id (blocks replace in place);
// {"view_id": "...", "close": true} removes it; ttl expiry
// (default 3600, cap 86400) removes it unless updated.
// mode (oz ~14:17, immediate-mode composition): "replace"
// (default) is a redraw; "append" adds blocks to the existing
// surface so the agent can emit one line without resending
// the whole screen. cap 24 still applies on append: oldest
// existing text blocks drop first; buttons/fields (and every
// other non-text block) never drop silently -- an append that
// cannot fit by dropping old text refuses whole.
// presentation is not control: views never gate and cannot
// execute anything -- buttons/fields only report back through
// the result channel (view-action local verb from wpf).
// safe declarative only: no code, no urls-as-links, no images.

type viewButton struct {
	ID     string `json:"id"`
	Label  string `json:"label"`
	Danger bool   `json:"danger,omitempty"`
}

type viewBlock struct {
	Type    string         `json:"type"` // text|progress|table|buttons|field
	Text    string         `json:"text,omitempty"`
	Label   string         `json:"label,omitempty"`
	Value   *float64       `json:"value,omitempty"`
	Max     *float64       `json:"max,omitempty"`
	Percent *float64       `json:"percent,omitempty"`
	Columns []string       `json:"columns,omitempty"`
	Rows    [][]string     `json:"rows,omitempty"`
	Buttons []viewButton   `json:"buttons,omitempty"`
	Field   *dialogueField `json:"field,omitempty"`
}

type agentView struct {
	ViewID    string      `json:"view_id"`
	Title     string      `json:"title"`
	Blocks    []viewBlock `json:"blocks"`
	Present   bool        `json:"present,omitempty"` // agent asks for attention
	Origin    string      `json:"origin"`
	UpdatedAt string      `json:"updated_at"`
	ExpiresAt string      `json:"expires_at"`
	TTLSecs   int         `json:"ttl_secs"`

	cmdID   string // latest __view command id; actions post against it
	expires time.Time
}

const viewBlocksCap = 24

type viewRequest struct {
	ViewID string      `json:"view_id"`
	Title  string      `json:"title"`
	Mode   string      `json:"mode"` // replace (default) | append
	Blocks []viewBlock `json:"blocks"`
	// TTLSecs 0 = absent: replace/create default 3600, append
	// keeps the existing view's ttl (and refreshes expiry).
	TTLSecs int `json:"ttl_secs"`
	// Present nil = absent: replace/create default false,
	// append keeps the existing flag.
	Present *bool `json:"present"`
	Close   bool  `json:"close"`
}

func (req viewRequest) mode() string {
	if req.Mode == "" {
		return "replace"
	}
	return req.Mode
}

func (req viewRequest) present() bool {
	return req.Present != nil && *req.Present
}

// presentView validates and stores/replaces/closes a view.
// invalid views are refused whole (audit view-refused + result
// with error), never rendered half-broken.
func (rt *runtime) presentView(c Cmd) map[string]any {
	cfg, st := rt.cfg, rt.st
	var req viewRequest
	id := rt.dialogueID(c)
	if err := json.Unmarshal(c.Args, &req); err != nil {
		return rt.refuseView(c, id, "", "view args are not valid json: "+err.Error())
	}
	if !dialogueIDRe.MatchString(req.ViewID) {
		return rt.refuseView(c, id, req.ViewID, "bad view_id: "+req.ViewID)
	}
	if req.Close {
		for i, v := range st.views {
			if v.ViewID == req.ViewID {
				st.views = append(st.views[:i], st.views[i+1:]...)
				rt.audit("view-closed", id, c.Origin, "view", "__view", v.Title,
					map[string]any{"view_id": req.ViewID})
				Log(cfg, "mcp view closed: "+req.ViewID)
				writeStatus(cfg, st)
				return map[string]any{"ok": true, "view_id": req.ViewID, "closed": true}
			}
		}
		return map[string]any{"ok": true, "view_id": req.ViewID, "closed": false}
	}
	if problem := validateView(req); problem != "" {
		return rt.refuseView(c, id, req.ViewID, problem)
	}
	mode := req.mode()
	now := time.Now()
	for _, v := range st.views {
		if v.ViewID != req.ViewID {
			continue
		}
		// update in place: position/pin survive, the action
		// result target moves to this post either way.
		dropped := 0
		if mode == "append" {
			if problem := appendIDCollision(v.Blocks, req.Blocks); problem != "" {
				return rt.refuseView(c, id, req.ViewID, problem)
			}
			merged, n, fits := appendViewBlocks(v.Blocks, req.Blocks)
			if !fits {
				return rt.refuseView(c, id, req.ViewID, fmt.Sprintf(
					"append over %d blocks: %d existing + %d new, "+
						"protected buttons/fields never drop; "+
						"replace or close first",
					viewBlocksCap, len(v.Blocks), len(req.Blocks)))
			}
			v.Blocks, dropped = merged, n
			if req.Title != "" {
				v.Title = req.Title
			}
			if req.Present != nil {
				v.Present = *req.Present
			}
		} else {
			v.Title, v.Blocks, v.Present = req.Title, req.Blocks, req.present()
		}
		ttl := req.TTLSecs
		if ttl <= 0 {
			ttl = v.TTLSecs // append keeps; replace re-defaults below
			if mode == "replace" || ttl <= 0 {
				ttl = 3600
			}
		}
		if ttl > 86400 {
			ttl = 86400
		}
		v.Origin, v.cmdID, v.TTLSecs = c.Origin, id, ttl
		v.UpdatedAt = now.UTC().Format("2006-01-02T15:04:05.000Z")
		v.expires = now.Add(time.Duration(ttl) * time.Second)
		v.ExpiresAt = v.expires.UTC().Format("2006-01-02T15:04:05.000Z")
		rt.audit("view-updated", id, c.Origin, "view", "__view", v.Title,
			map[string]any{"view_id": req.ViewID, "mode": mode,
				"dropped": dropped})
		writeStatus(cfg, st)
		return map[string]any{"ok": true, "view_id": req.ViewID,
			"updated": true, "mode": mode,
			"blocks": len(v.Blocks), "dropped": dropped}
	}
	// no existing surface: append creates it (first emitted
	// element), but a new panel still needs a title.
	if strings.TrimSpace(req.Title) == "" {
		return rt.refuseView(c, id, req.ViewID,
			"view title is required")
	}
	ttl := req.TTLSecs
	if ttl <= 0 {
		ttl = 3600
	}
	if ttl > 86400 {
		ttl = 86400
	}
	v := &agentView{
		ViewID: req.ViewID, Title: req.Title, Blocks: req.Blocks,
		Present: req.present(), Origin: c.Origin, TTLSecs: ttl, cmdID: id,
		UpdatedAt: now.UTC().Format("2006-01-02T15:04:05.000Z"),
		expires:   now.Add(time.Duration(ttl) * time.Second),
	}
	v.ExpiresAt = v.expires.UTC().Format("2006-01-02T15:04:05.000Z")
	st.views = append(st.views, v)
	rt.audit("view-presented", id, c.Origin, "view", "__view", req.Title,
		map[string]any{"view_id": req.ViewID, "mode": mode})
	Log(cfg, fmt.Sprintf("mcp view presented: %q (%s, %d blocks, ttl %ds)",
		req.Title, req.ViewID, len(req.Blocks), ttl))
	writeStatus(cfg, st)
	return map[string]any{"ok": true, "view_id": req.ViewID,
		"updated": false, "mode": mode, "blocks": len(req.Blocks),
		"dropped": 0}
}

// appendViewBlocks composites added onto existing under the
// cap: oldest existing text blocks drop first. non-text
// blocks (buttons/fields protected, progress/table too) and
// the newly added blocks never drop -- if it still does not
// fit, fits=false and the caller refuses the append whole,
// leaving the existing view untouched.
func appendViewBlocks(existing, added []viewBlock) (
	merged []viewBlock, dropped int, fits bool) {
	merged = append(append([]viewBlock{}, existing...), added...)
	kept := len(existing) // merged[:kept] is the old surface
	for len(merged) > viewBlocksCap {
		idx := -1
		for i := 0; i < kept; i++ {
			if merged[i].Type == "text" {
				idx = i
				break
			}
		}
		if idx < 0 {
			return nil, dropped, false
		}
		merged = append(merged[:idx], merged[idx+1:]...)
		kept--
		dropped++
	}
	return merged, dropped, true
}

// appendIDCollision refuses an append whose button/field ids
// already exist on the surface (validateView only sees the
// new post; merged duplicates would make view-action
// ambiguous, and protected blocks cannot drop to resolve it).
func appendIDCollision(existing, added []viewBlock) string {
	buttons, fields := map[string]bool{}, map[string]bool{}
	for _, b := range existing {
		for _, btn := range b.Buttons {
			buttons[btn.ID] = true
		}
		if b.Field != nil {
			fields[b.Field.ID] = true
		}
	}
	for _, b := range added {
		for _, btn := range b.Buttons {
			if buttons[btn.ID] {
				return "append duplicates button id: " + btn.ID
			}
		}
		if b.Field != nil && fields[b.Field.ID] {
			return "append duplicates field id: " + b.Field.ID
		}
	}
	return ""
}

func (rt *runtime) refuseView(c Cmd, id, viewID, problem string) map[string]any {
	rt.audit("view-refused", id, c.Origin, "view", "__view", "",
		map[string]any{"view_id": viewID, "text": problem})
	rt.postResult(id, c.Origin, map[string]any{
		"id": id, "kind": "view", "view_id": viewID,
		"error": problem, "at": isoNow()})
	Log(rt.cfg, "mcp view refused: "+problem)
	return map[string]any{"ok": false, "error": problem}
}

// validateView enforces the spec caps: blocks 24, rows 100,
// columns 8, cell 200, buttons 12, title 200. block types
// text|progress|table|buttons|field only. mode replace|append
// (absent = replace); append may omit the title (existing
// surface keeps its own -- presentView still requires one
// when append creates the view).
func validateView(req viewRequest) string {
	if req.Mode != "" && req.Mode != "replace" && req.Mode != "append" {
		return "bad view mode: " + req.Mode
	}
	if strings.TrimSpace(req.Title) == "" && req.mode() != "append" {
		return "view title is required"
	}
	if len([]rune(req.Title)) > 200 {
		return "view title over 200 chars"
	}
	if len(req.Blocks) == 0 {
		return "view needs at least one block"
	}
	if len(req.Blocks) > viewBlocksCap {
		return "view over 24 blocks"
	}
	buttonIDs := map[string]bool{}
	for _, b := range req.Blocks {
		switch b.Type {
		case "text":
			if len([]rune(b.Text)) > 4000 {
				return "text block over 4000 chars"
			}
		case "progress":
			if b.Percent != nil && (*b.Percent < 0 || *b.Percent > 100) {
				return "progress percent out of 0-100"
			}
			if b.Max != nil && *b.Max <= 0 {
				return "progress max must be positive"
			}
			if b.Value != nil && *b.Value < 0 {
				return "progress value must not be negative"
			}
			if b.Percent == nil && b.Value == nil {
				return "progress needs value/max or percent"
			}
		case "table":
			if len(b.Columns) > 8 {
				return "table over 8 columns"
			}
			if len(b.Rows) > 100 {
				return "table over 100 rows"
			}
			for _, col := range b.Columns {
				if len([]rune(col)) > 200 {
					return "table cell over 200 chars"
				}
			}
			for _, row := range b.Rows {
				if len(row) > len(b.Columns) {
					return "table row wider than columns"
				}
				for _, cell := range row {
					if len([]rune(cell)) > 200 {
						return "table cell over 200 chars"
					}
				}
			}
		case "buttons":
			if len(b.Buttons) == 0 {
				return "buttons block needs at least one button"
			}
			if len(b.Buttons) > 12 {
				return "buttons block over 12 buttons"
			}
			for _, btn := range b.Buttons {
				if !dialogueIDRe.MatchString(btn.ID) {
					return "bad button id: " + btn.ID
				}
				if buttonIDs[btn.ID] {
					return "duplicate button id: " + btn.ID
				}
				buttonIDs[btn.ID] = true
				if strings.TrimSpace(btn.Label) == "" {
					return "button " + btn.ID + " needs a label"
				}
			}
		case "field":
			if b.Field == nil {
				return "field block needs a field"
			}
			if problem := validateDialogue(dialogueRequest{
				Title: "view", Fields: []dialogueField{*b.Field}}); problem != "" {
				return problem
			}
		default:
			return "unknown block type: " + b.Type
		}
	}
	return ""
}

// viewAction is the local verb wpf sends on button/field
// submit. the view stays up; the action reports through the
// result channel against the latest __view command id, so the
// agent's player_view call returns and re-posting re-arms.
func (rt *runtime) viewAction(a map[string]any) map[string]any {
	str := func(k string) string { s, _ := a[k].(string); return s }
	viewID, button, via := str("view_id"), str("button"), str("via")
	if via == "" {
		via = "wpf"
	}
	var view *agentView
	for _, v := range rt.st.views {
		if v.ViewID == viewID {
			view = v
			break
		}
	}
	if view == nil {
		return map[string]any{"ok": false, "error": "no such view: " + viewID}
	}
	if button != "" {
		known := false
		for _, b := range view.Blocks {
			for _, btn := range b.Buttons {
				if btn.ID == button {
					known = true
				}
			}
		}
		if !known {
			return map[string]any{"ok": false,
				"error": "view " + viewID + " has no button " + button}
		}
	}
	answers, _ := a["answers"].(map[string]any)
	rt.audit("view-action", view.cmdID, view.Origin, "view", "__view", view.Title,
		map[string]any{"view_id": viewID, "button": button,
			"answers": answers, "via": via})
	rt.postResult(view.cmdID, view.Origin, map[string]any{
		"id": view.cmdID, "kind": "view", "view_id": viewID,
		"button": nilOr(button), "answers": answers,
		"at": isoNow(), "answered_via": via})
	Log(rt.cfg, fmt.Sprintf("mcp view action: %s button=%s via=%s", viewID, button, via))
	return map[string]any{"ok": true, "view_id": viewID, "button": button}
}

// expireViews drops views past ttl (unless updated since).
func (rt *runtime) expireViews(now time.Time) {
	st := rt.st
	if len(st.views) == 0 {
		return
	}
	kept := st.views[:0]
	expired := []*agentView{}
	for _, v := range st.views {
		if now.After(v.expires) {
			expired = append(expired, v)
		} else {
			kept = append(kept, v)
		}
	}
	if len(expired) == 0 {
		return
	}
	st.views = kept
	for _, v := range expired {
		rt.audit("view-expired", v.cmdID, v.Origin, "view", "__view", v.Title,
			map[string]any{"view_id": v.ViewID})
		Log(rt.cfg, "mcp view expired: "+v.ViewID)
	}
	writeStatus(rt.cfg, st)
}

func viewsSnapshot(st *state) []map[string]any {
	out := []map[string]any{}
	for _, v := range st.views {
		b, _ := json.Marshal(v)
		var m map[string]any
		_ = json.Unmarshal(b, &m)
		out = append(out, m)
	}
	return out
}
