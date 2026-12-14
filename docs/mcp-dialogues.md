# mcp dialogues + approval cards

oz, dec 14 2026 ~14:01 cst: a local display/readout of mcp
requests coming into the player, a live log of what they are
doing, and the ability to approve/veto from his machine.
approval cards with yes / no / other, other carrying text:
"yes, and: ..." (approve with an addition) or "no, but
instead: ..." (deny with a counter-instruction). ~14:02 cst,
generalized after antigravity/gemini-cli: arbitrary dialogues
that extract information — the agent builds the interface it
needs as it goes. the approval card is one dialogue type.

## shape

three hops, each hop dumb on purpose:

1. **casu-mcp** (`player_*` tools) posts to the player api
   command channel with the scoped command key, then *waits*
   for a result instead of fire-and-forget.
2. **player api** (`_command.js`) tags origin by credential:
   command key = `mcp`, oz token = `remote`. results land in
   kv `player:cmd-result:<id>` (ex 600) via
   `POST /command/result` (oz token) and are read back via
   `GET /command/result?id=` (command key or oz token).
3. **go daemon** is the gate. mcp-origin commands do not
   execute on arrival; they become pending dialogues. local
   protocol commands (wpf, tui, driver, hotkeys) and
   remote-origin commands (oz's own /remote/ page) never
   gate — local control is untouched.

## dialogue schema

a dialogue request is a command-channel entry
`cmd: "__dialogue"` whose args are:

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
`yes-and` or `no-instead`). caps: title 200, body 4000,
fields 12, options 24, ids `[a-z0-9_-]{1,64}` unique.
validation happens at the api, again in the daemon, again in
wpf core — a malformed dialogue is refused, never rendered
half-broken.

an approval card is a dialogue the daemon synthesizes itself:
kind `approval`, title `mcp request: <cmd>`, body describing
the command and its args in plain language, one
`yes-no-other` field. approving executes the held command;
denying drops it; other carries the text back either way.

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
  "answered_via": "wpf | keybind | timeout | auto"
}
```

for approvals: yes and other/yes-and execute; no and
other/no-instead do not. for dialogues nothing executes —
the answers are the product. timeout is a denial for
approvals (`executed:false`) and an explicit
`decision:"timeout"` for dialogues, never silence.

## daemon contract

- config `[approval]`: `mode = ask|auto` (default ask),
  `auto_approve = pause,volume,...` (csv of cmds that skip
  the card), `timeout_secs` (default 45, approval cards),
  `dialogue_timeout_secs` (default 300). env overrides
  `LAPLAYA_APPROVAL_MODE` etc. mode=auto executes mcp
  commands immediately but still audits them.
- status gains `pending_dialogues` (full schemas, oldest
  first) and `audit_tail` (last 20 audit entries).
- local protocol verbs: `dialogue-list`,
  `dialogue-answer {id, decision, other_kind, text,
  answers, via}`, `audit-list {limit}`.
- audit: append-only jsonl at
  `cache_dir/laplaya-mcp-audit.jsonl`, one line per event:
  `requested`, `auto-approved`, `approved`, `denied`,
  `other`, `timeout`, `answered`, `executed`. every line
  carries id, origin, cmd/dialogue title, timestamps.
- result posting to the api is async off the main loop;
  failure logs, never blocks playback or the card.

## wpf contract

- status poll watches `pending_dialogues`; a new one pops a
  card (topmost, alt-draggable, close = snooze not answer —
  the card returns; only an answer or timeout resolves it).
- fields render dynamically: text box, choice radio list,
  yes/no/other with the other text box and a yes-and /
  no-instead toggle. required fields gate submit.
- keybinds: `ctrl+alt+win+y` approve top card,
  `ctrl+alt+win+n` veto top card, `ctrl+alt+win+u` focus
  other-text on top card, `ctrl+alt+win+a` audit window
  (live readout: pending + audit tail, toggle). inside a
  card: y/n/o when not typing, esc snoozes.
- audit window is the readout oz asked for: what came in,
  what it wanted, what he said, what happened.

## casu-mcp contract

- command tools wait for the result (poll
  `/command/result`, default budget 120s,
  `PLAYER_COMMAND_WAIT_SECS`) and return the decision,
  other text, and executed flag. a veto is a normal result,
  not an error: the agent reads "no, but instead: ..." and
  adjusts.
- `player_ask` tool sends an arbitrary dialogue and returns
  answers. use it when the agent needs information only oz
  has, instead of guessing or asking in chat and hoping.
- command tools accept `target`; default stays unset
  (most-recent session) except the approval gate only exists
  on the desktop daemon — a command targeted at web/mobile
  executes there ungated and the result wait times out into
  an honest `decision:"unknown"` note. targeting desktop is
  the gated path.

## non-goals

- gating local control. ever. the daemon obeys its own
  machine instantly; the gate is for requests that arrive
  over the wire from an agent.
- a general remote-ui framework. fields are text/choice/
  yes-no-other; that covers approval and extraction.
