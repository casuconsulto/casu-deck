# mcp dialogues + approvals queue

when an agent asks the deck to do something over mcp, you see it
on your own machine first: a live log of what is being asked, and
approval cards you can approve or veto. a card offers yes, no,
and other, where other carries text — "yes, and: ..." approves
with an addition, "no, but instead: ..." denies with a
counter-instruction. the agent reads that text and adjusts.

dialogues generalize the card: the agent builds the small
interface it needs as it goes, from a fixed catalog of fields,
and the answers come back as data. an approval card is one
dialogue type. views, further down, present state instead of
asking questions. how cards route between laptop and phone is
[card-bus.md](card-bus.md); the local verbs are in
[local-protocol.md](local-protocol.md).

## shape

three hops, each hop dumb on purpose:

1. **casu-mcp** (`player_*` tools) posts to the player api command
   channel with the scoped command key, then *waits* for a result
   instead of fire-and-forget.
2. **player api** (`_command.js`) tags origin by credential: command
   key = `mcp`, user token = `remote`. results land in kv
   `player:cmd-result:<id>` (ex 600) via `POST /command/result` and
   are read back via `GET /command/result?id=`.
3. **go daemon** is the gate. mcp-origin commands do not execute on
   arrival; they become pending dialogues. local protocol commands
   (wpf, tui, driver, hotkeys) and remote-origin commands never gate
   — local control is untouched.

## dialogue schema

a dialogue request is a command-channel entry `cmd: "__dialogue"`
whose args are:

```json
{
  "title": "short heading",
  "body": "markdown-ish plain text, shown verbatim",
  "fields": [
    {"id": "name", "label": "what should i call it?",
     "type": "text", "required": true, "placeholder": "...",
     "multiline": false},
    {"id": "pick", "label": "which one?", "type": "choice",
     "options": ["a", "b", "c"], "required": true},
    {"id": "go", "label": "proceed?", "type": "yes-no-other"}
  ],
  "timeout_secs": 300
}
```

field types: `text`, `choice` (single-select from options),
`yes-no-other` (yes / no / other-with-text, other text can be
`yes-and` or `no-instead`). caps: title 200, body 4000, fields 12,
options 24, ids `[a-z0-9_-]{1,64}` unique. validation happens at the
api, again in the daemon, again in wpf core — a malformed dialogue
is refused, never rendered half-broken.

an approval entry is a dialogue the daemon synthesizes itself: kind
`approval`, title `mcp request: <cmd>`, body describing the command,
its args, its daemon-assigned class and resolved policy in plain
language, one `yes-no-other` field. approving executes the held
command; denying drops it; other carries the text back either way.
entries live in the hub approvals queue (below); a card window is
one presentation of an entry, not the entry itself.

## answer shape

```json
{
  "id": "<command id>",
  "kind": "approval | dialogue",
  "decision": "yes | no | other | timeout | auto-approved",
  "other_kind": "yes-and | no-instead | null",
  "text": "free text from other, or null",
  "answers": {"field_id": "value or {decision,other_kind,text}"},
  "executed": true,
  "answered_at": "iso",
  "answered_via": "wpf | keybind | timeout | auto | always | veto-window"
}
```

for approvals: yes and other/yes-and execute; no and
other/no-instead do not. for dialogues nothing executes — the
answers are the product. ask timeout is a denial (`executed:false`),
veto lapse is `decision:"auto-approved"`,
`answered_via:"veto-window"`, executed — never a fake yes — and
dialogue timeout is an explicit `decision:"timeout"`, never silence.

## daemon contract

- config `[approval]`: per-class policy (next section),
  `mode = ask|auto` (default ask), `auto_approve = pause,volume,...`
  (legacy csv = always for those cmds), `timeout_secs` (default 180,
  ask expiry), and `dialogue_timeout_secs` (default 300). env
  overrides `LAPLAYA_APPROVAL_MODE` etc. mode=auto executes mcp
  playback immediately but still audits it; it never ungates
  lifecycle by itself.
- status gains `pending_dialogues` (full schemas, oldest first) and
  `audit_tail` (last 20 audit entries).
- local protocol verbs: `dialogue-list`, `dialogue-answer {id,
  decision, other_kind, text, answers, via}`, `dialogue-pause {id,
  paused}` (local only), `audit-list {limit}`.
- audit: append-only jsonl at `cache_dir/laplaya-mcp-audit.jsonl`,
  one line per event: `requested`, `auto-approved`, `approved`,
  `denied`, `other`, `timeout`, `answered`, `executed`. every line
  carries id, origin, cmd/dialogue title, timestamps.
- result posting to the api is async off the main loop; failure
  logs, never blocks playback or the card.

## approval policy + queue

every gated mcp command resolves to one policy:

- `ask[:secs]` — queue entry; silence at expiry denies.
- `veto:<secs>` — queue entry with a visible countdown; silence at
  lapse auto-approves, yes approves now, no /other-no-instead
  vetoes. all veto timers run concurrently.
- `always` — no entry, executes at once, still audited
  (`decision:"auto-approved"`, `answered_via:"always"` for explicit
  policy, `"auto"` for legacy/read-only paths).

config `[approval] policy.<name>=...` where `<name>` is an exact
command (`hub-update`) or a daemon-assigned class: `hub.update`,
`hub.reload`, `hub.lifecycle`, `hub`, `player.transport`,
`player.queue`, `player.playlist`, `player.library`, `player.audio`,
`player.playback`, `player`. resolution: exact command > most
specific class > legacy `auto_approve` csv / `mode=auto` (playback
only) > built-in default.

defaults: `hub-update` and `hub-reload` are `veto:120` — lifecycle
is policy-governed like everything else, no longer exempt — and
everything else asks. the class is assigned by the daemon from the
held command alone; no wire field the requesting agent controls may
influence it. an invalid policy value fails closed to ask, logs, and
never falls through to a looser class.
`LAPLAYA_APPROVAL_POLICY="hub-update=veto:120;pause=always"`
overlays ini. the ask lifetime default is 180s, because approvals
queue instead of only popping a card; the tradeoff is that a
caller waiting on an ask result can wait the full 180s, which the
chunked waits already handle.

pending entries carry `approval_class`, `policy` (`ask:180` /
`veto:120`), `paused`, `remaining_secs` in status.

every parked card also carries identity and consequence. the
dedupe key hashes the requester lane, the action kind, the
canonical action bytes (sorted-key json with narration keys
`reason`/`presentation` stripped), and the consent scope as
shown on the card. asking the same question again while the
card is pending does not stack a second card: the repeat
attaches to the pending card as a waiter, `ask_count` and
`last_asked_at` move, the queue row reads "asked again ×N",
and one resolution — yes, no, expiry, veto lapse, hub action
done — posts a result to every waiter's request id. re-asking
never extends the expiry or re-toasts. a widened scope is a
different key and its own card: different action bytes (other
volume, other config-set settings) or a different policy is a
new question, never covered by the pending one. local-agent
proposals carry the same fields; their same-id repeat bumps
the ask-count inside the existing dedupe/escalate window.

the consequence line opens every card body, on every surface
(deck, phone, bus): plain words for what yes does, what no
does, and what silence does, generated by the daemon from the
card kind and policy, with the one-time scope named. the
description and raw args follow below it. `consequence` also
rides status as its own field. audit lines for a card carry
`dedupe_key` and `ask_count` (`requested`, `asked-again`,
resolution), and the approval-history ledger surfaces both, so
"how many times did we ask this" is answerable after the fact.

interacting
pauses the timer: other-text focus/typing in the queue or card sends
`dialogue-pause`, the paused state and frozen remainder show on the
entry, and losing focus resumes. closing/hiding the queue does not
pause — a veto window lapsing unseen is the point for updates. audit
lines for approvals carry `class`/`policy` (and `source` where
policy resolved the outcome), so requested /
auto-approved(veto-window) / executed are distinguishable in the
trail.

## wpf contract

- approvals queue: a hub window listing every pending approval with
  title, class, policy, countdown, and a detail pane
  (body/args/requested-at, yes/no/other). `ctrl+alt+win+s` toggles
  it (s = sign-offs; a is audit, q is the track queue), palette
  command `hub.approvals`, tray menu + tray tooltip carry the
  pending count. new approvals land in the queue and surface via
  toast + tray count without stealing focus; dialogues still pop
  cards (topmost, alt-draggable, close = snooze not answer).
  countdown text says what silence does everywhere an approval is
  presented: "auto-approves in 1m 47s unless vetoed" vs "expires in
  42s · timeout denies" vs paused.
- hard rule: `ctrl+alt+win+y/n/u` act ONLY on an item visible on
  screen — queue open with the entry selected and in the viewport,
  its card window visible, or its toast on screen. never a hidden
  queue head, snoozed/hidden/minimized surface, or off-viewport
  entry; no visible target is a no-op, never fall-through. universal
  + view-first: approvals answer at queue/card, toast-only views
  first; proposals sign via passkey after canonical render;
  dialogues/unknown kinds open their card, never blind-answered. the
  matrix is pure core logic (`ApprovalsQueue.RouteKeybind`) with
  tests; the shell only reports what is actually visible.
- fields render dynamically: text box, choice radio list,
  yes/no/other with the other text box and a yes-and /no-instead
  toggle. required fields gate submit.
- keybinds: `ctrl+alt+win+s` approvals queue, `ctrl+alt+win+y`
  approve visible, `ctrl+alt+win+n` veto visible, `ctrl+alt+win+u`
  view/other on visible, `ctrl+alt+win+a` audit window. inside a
  card or the queue: y/n/o when not typing; esc snoozes a card,
  closes the queue (timers keep running).
- the audit window is the readout: what came in, what it wanted,
  what you said, and what happened.

## casu-mcp contract

- command tools wait for the result (poll `/command/result`, default
  budget 120s, `PLAYER_COMMAND_WAIT_SECS`) and return the decision,
  other text, and executed flag. a veto is a normal result, not an
  error: the agent reads "no, but instead:..." and adjusts.
- waits are chunked (transport bug: one `tools/call` held open ~275s
  was cut upstream — json response, no bytes flow while casu-mcp
  polls internally, so proxy/idle timeouts kill it). no single
  request waits longer than `PLAYER_COMMAND_WAIT_CHUNK_SECS`
  (default 100); budget remaining unanswered returns
  `decision:"pending"`, `poll:true`, `id`, `remaining_wait_secs`,
  and `player_result(id, wait_secs)` keeps waiting in further chunks
  with the same merged shape.

  fire-and-forget (`wait_secs:0`) is pending with no poll flag. the
  `bin/player.py` connector helper auto-polls, so its callers keep
  blocking semantics. upstream unknown/expired ids look exactly like
  unanswered (`result:null`, ttl 600s) — bound total waiting by
  `remaining_wait_secs`.
- `player_ask` tool sends an arbitrary dialogue and returns answers.
  use it when the agent needs information only you have, instead of
  guessing or asking in chat and hoping.
- command tools accept `target`; default stays unset (most-recent
  session) except the approval gate only exists on the desktop
  daemon — a command targeted at web/mobile executes there ungated
  and the result wait times out into an honest `decision:"unknown"`
  note. targeting desktop is the gated path.

## non-goals

- gating local control. ever. the daemon obeys its own machine
  instantly; the gate is for requests that arrive over the wire from
  an agent.
- a general remote-ui framework. fields are
  text/choice/yes-no-other; that covers approval and extraction.

## agent-presented views

the harness point: no predefined ui. the agent scaffolds its own
local presentation of what it is doing; you can also guide building
a specific ui. mcp is the other side of the glass. dialogues extract
answers; **views present state**. a view is a persistent named panel
the agent creates and updates; you pin it, moves it (alt-drag),
resizes, closes it. buttons and fields in a view send answers back
through the same result channel as dialogues.

### view schema

command-channel entry `cmd: "__view"`, args:

```json
{
  "view_id": "ingest-progress",
  "title": "pond ingest",
  "blocks": [
    {"type": "text", "text": "downloading 12/40"},
    {"type": "progress", "label": "tracks", "value": 12, "max": 40},
    {"type": "table", "columns": ["track", "state"],
     "rows": [["a", "done"], ["b", "fetching"]]},
    {"type": "buttons", "buttons": [
      {"id": "pause", "label": "pause ingest"},
      {"id": "cancel", "label": "cancel", "danger": true}]},
    {"type": "field", "field": {"id": "note", "label": "note",
     "type": "text"}}
  ],
  "ttl_secs": 3600
}
```

block types: `text`, `progress` (value/max or percent), `table`
(columns+rows of strings), `buttons`, `field` (one dialogue field,
submitted with buttons or its own submit). caps: blocks 24, rows
100, columns 8, cell 200, buttons 12, title 200, view_id
`[a-z0-9_-]{1,64}`. re-posting the same view_id replaces blocks in
place (agent updates progress); `{"view_id": "...", "close": true}`
removes it. views expire after ttl (default 3600, cap 86400) unless
updated. safe declarative only — no code, no urls rendered as links,
no images initially.

### flow

- api: `__view` command-key only, validated, per-entry max_age like
  dialogues. button/field submissions are answers: daemon posts
  result `{id: <view command id>, kind: "view", view_id, button,
  answers, at}`; each update post gets a fresh command id, so the
  agent's `player_view` call returns on first interaction or its
  wait budget, and re-posting re-arms. fire-and-forget updates pass
  `wait_secs: 0`.
- daemon: holds views in state, status gains `views` (full schemas +
  updated_at/expires_at), local verb
  `view-action {view_id, button, answers}` from wpf, audit events
  `view-presented`, `view-updated`, `view-action`, `view-closed`,
  `view-expired`. views are presentation, not control: they never
  gate, and a view cannot execute anything by itself — buttons only
  report.
- wpf: one window per pinned view / a views window listing agent
  panels; new view flashes bar + audit, pops only if `present: true`
  in schema (agent asks for attention explicitly). pin toggle keeps
  it across updates/restarts of the ui (ini list of pinned view_ids;
  content still agent-owned). layout guidance from you = pin,
  position, size persisted per view_id in ini; agent cannot move or
  resize your windows.
- casu-mcp: `player_view(view_id, title, blocks, ttl_secs, present,
  wait_secs)` + `player_view_close(view_id)`.

## vocabulary, aligned with the neighbors

four references, one shape converging: **bb** (getbb.app, the agent
ide that builds itself — every surface first-class, agent customizes
the workspace it runs in), **OpenUI** (model composes interfaces
from a component library you define; define components, generate
prompt, render stream), **A2UI** (declarative catalog contract:
surface, component, data model, action; ui is data not code;
renderer advertises supportedCatalogIds, agent picks catalogId per
surface), **SynapseOrch** (sign-offs: run pauses at a human step,
approve/reject/reply-with-text; ask-first tool policy by kind; show
the whole thing, let them edit not just accept).

our terms map onto theirs, wire names stay ours:

| ours | theirs | note |
|---|---|---|
| view (`view_id`) | surface (`surfaceId`) | agent-controlled area |
| block | component | from a fixed catalog, never invented |
| button/field submit | action | event + context back to agent |
| approval card | sign-off | structural gate, exact call held |
| other (yes-and/no-instead) | reply-with-text / edit-then-approve | synapseorch's edit point |
| auto_approve csv / mode | ask-first tool policy | by kind, not by name, as it grows |
| audit jsonl | run record | what waited, what you said, what ran |

catalog: this system is catalog `laplaya-dialogue/v1`. components:
`Text`, `Progress`, `Table`, `Button`, `TextField`, `ChoicePicker`,
`YesNoOther` (wire block/field types
text/progress/table/buttons/field and text/choice/yes-no-other). the
catalog is the contract: agent composes only from it, renderer
validates against it, instructions for the agent derive from it
(casu-mcp tool descriptions), so they cannot drift from what wpf can
draw.

future: data model separate from components (a2ui) so progress
updates patch values without resending blocks; component ids + flat
adjacency list if nesting ever earns it; catalog advertisement in
status (`supported_catalogs`) when a second renderer (web/mobile)
exists. bb's lesson is the direction, not the mechanism: the
workspace itself is agent-programmable, features ship as
compositions — views are our first plugin-shaped surface,
declarative where bb is code, because this renderer sits on your
desktop next to your playback and the gate is the point.

## immediate-mode composition

the templeos/holyc vibe: code composites elements directly onto the
screen, no new program, structured ui. translated: a view is a live
surface, not a document the agent submits for rendering. the agent
emits elements whenever it has something to show — a line, a
progress tick, a button — and they composite into the surface you
already has open. no redeploy, no new window per thought, no build
step between intent and pixels.

mechanically: `__view` gains `mode: "replace" | "append"` (default
replace). append adds blocks to the existing surface (cap still
applies; oldest text blocks drop first when over cap, buttons/fields
never drop silently — over cap with protected blocks refuses).
replace is a redraw. same view_id, same window, your
pin/position/size survive both.

this is immediate-mode in spirit with retained-mode safety: every
element still comes from the catalog, still validated, still
audited; the agent just never has to resend the whole screen to add
one line to it. dialogues are the same surface with a question on
it; approval is a sign-off element. one canvas, elements anytime.

## hub lifecycle: mcp-triggered update/reload

an agent can trigger an update or reload from the mcp connector
and have it happen in place, without you doing the thing by hand.
the watcher invariant stands — a file change swaps presentation
only — and this is the explicit lifecycle counterpart.

- tools: `hub_update(reason?)` / `hub_reload(reason?)` on the player
  endpoint (the channel that exists; hub channel migration in
  [hub.md](hub.md)). post `__hub {action, reason}` target=desktop; api
  validates command-key only, action enum, reason <=500, delivery
  window 900s.
- gate: approval policy (above). default `veto:120` for both update
  and reload: the entry counts down in the queue, silence
  auto-approves, no vetoes. `mode=auto` alone never ungates
  lifecycle; explicit `policy.hub-update=ask|always`, class policy,
  or `auto_approve` entries move it because you wrote them. entry
  body says what happens + the agent's reason + policy. duplicate
  pending/queued action of the same kind is refused (audited, plain
  no).
- execution: on approval (yes, or veto lapse) the daemon queues a
  hub action in status (`hub_actions[]`); the wpf shell claims by id
  and executes serially, no second confirm (the card was the
  consent). update = edge check; already current reports that; newer
  downloads + sha256-verifies + stages, reports
  `hub-action-done {ok, phase:"applying", detail}` while the daemon
  is still up, then stops daemon, staged exe swaps + relaunches,
  rollback on failure.

  reload = manifests (validate-whole, last-good on invalid) + ini
  config + keybind rebind + daemon `reload-config`, detail lists
  each part. local protocol `hub-update`/`hub-reload` queue ungated
  (local never gates); remote origin refused; mcp can never send
  `hub-action-done`.
- result: posts only when the shell reports done (or the queued
  action expires unclaimed after 600s -- shell not running -- as
  decision `timeout`, executed false, detail says so). shape =
  approval answer + `action`/`detail`/optional `phase`; a
  veto-lapsed update reports `decision:"auto-approved"`,
  `answered_via:"veto-window"` in that final result, never a fake
  yes. audit events add `hub-queued` / `hub-failed` beside
  requested/approved/executed/timeout.
- wait: tools wait chunked like dialogues (default 600s, clamp
  30-900; `player_result` keeps waiting). after an applying update,
  verify the new build (hub_reload /player_now) instead of
  re-triggering update.

## remote diagnostics

`__diagnostics {log_lines?, audit_limit?, errors_only?}` from mcp
is read-only querying, so it never gates. it is audited
requested+executed, result posts `{decision:"yes", executed:true,
kind:"diagnostics", answered_via:"auto",
diagnostics:{...}}` with schema `casu-deck-diagnostics/v1`
(daemon/shell/approval state, boots tail, daemon/wpf/stderr/update
log tails, recent_errors). remote origin refused; local verb
`diagnostics` returns the same payload directly. payload is redacted
(secrets, url queries, `C:\Users\<name>`) and trimmed to <=80KB.
the full contract is in [local-protocol.md](local-protocol.md), under diagnostics.

## remote config-set

`hub_config_set(settings, reason?)`: approval-gated ini writes
through the hub action queue (class `hub.config`, default veto:120).
settings = 1-16 `{section,key,value}`; secrets/auth/token keys
refuse daemon-side, unknown or secret registry keys refuse
shell-side. restart-tier keys restart the daemon once (result phase
`applying`, verify after); daemon-reload keys reload-config; live
keys refresh shell config. first use: `[hub] holder_enabled=true` +
`holder_process_split=true`.
