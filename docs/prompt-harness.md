# prompt dispatch → 343-harness: agent-onboarding test surface

status: built deck-side + api route live 2026-12-16 (oz go
16:28 cst). oz approved spec 2026-12-16. amendment same day
records the resolved decisions below; sequencing steps 1-3
done, evaluation (4) and operator tier (5) remain.
scope: casu-deck prompt dispatch routed to 343-harness through the api
host, as a test surface for the agent-onboarding protocol. the api
route, deck dispatch/reply ux, bootstrap assembly, config, evaluation,
and sequencing. out of scope: harness internals, provider routing,
tailnet leg design (see provider-pool note), token minting, acting
grants beyond naming the boundary.

## verified state this spec builds on (2026-12-16)

- 343-harness runs as systemd `harness.service` on the cloud box,
  bound `127.0.0.1:8085`, no auth token. `GET /health` ok;
  providers gemini / openrouter / groq configured and in rotation,
  ollama not configured. openai-compatible `POST /v1/chat/completions`,
  `GET /v1/models` live-negotiated. ledger/quota owned by harness.
  caller convention: `X-Harness-Client` + `X-Harness-User` headers
  (tcpbot is an existing client).
- casu-deck prompt today: double-alt window, ctrl+enter appends the
  text to `casu-deck-prompt-outbox.jsonl` on the local machine. no
  delivery, no reply.
- agent onboarding front door live:
  `https://agent.casuconsulto.click/WELCOME.md` (200, generated,
  source-hash stamped), context packs small/medium/large, current-state
  snapshot, authority manifest. tiers: public / operator. operator
  tier requires an oz-minted token; none minted as of this spec.
- onboarding aim: a convincing tacitus facsimile — work patterns,
  specific interactions, accumulated context — not raw capability.

## purpose

prompt dispatch becomes the onboarding protocol's test surface: oz
types into the deck prompt, a cold agent behind 343-harness answers
having onboarded only through the protocol, and the reply is scored
against facsimile criteria (evaluation section).

v1 is stateless cold dispatch: every dispatch assembles a fresh
bootstrap, sends one request, renders one reply. no session resume,
no conversation memory carried between dispatches. this tests the
protocol alone — can an agent become tacitus-shaped from the
bootstrap, cold, every time. session mode (harness-side or
deck-carried history) is a later variant, explicitly not v1.

## api route

deck cannot reach the harness directly (localhost bind on the box).
route through the api host, per the standing rule that everything
api-servable goes through `api.casuconsulto.click`:

```
deck (laptop) ──https──▶ api.casuconsulto.click/harness/v1/chat/completions
                              │  auth check, caps, caller headers
                              ▼
                         127.0.0.1:8085/v1/chat/completions (343-harness)
```

- path: `POST /harness/v1/chat/completions` mirrors the harness
  openai-compatible shape; `GET /harness/health` and
  `GET /harness/v1/models` proxied read-only for deck status/model
  display. no other harness endpoints exposed (`/usage`, `/quota`
  stay box-local; accounting reads are not a deck need).
- harness bind unchanged: `127.0.0.1:8085`, no new listener, no
  harness-side auth added. the api route is the only door.
- auth (resolved 2026-12-16): v1 reuses the passcode-session
  bearer la.irc already holds (`[bouncer] session`, expiry
  honored deck-side); `[prompt] token` is the dedicated
  override and wins when set. the live route accepts either.
  unauthenticated requests get 401, no body detail. neither
  credential present deck-side fails honest
  `auth_unavailable` before any fetch, never sends bare.
- caller headers set by the api route, not trusted from the client:
  `X-Harness-Client: casu-deck-prompt`, `X-Harness-User: <deck user
  from session/config>`. harness ledger attribution follows the
  existing caller convention.
- caps at the route (live values 2026-12-16): 256KiB body
  (413), max tokens clamped to 4096, 6 dispatches/minute,
  200/day (429 naming the cap). caps exist because the route
  spends provider quota.
- routing class (resolved 2026-12-16): `[prompt]
  routing_class = decision|chat|tool`, default `decision`
  (oz: deck use is decision-model sort unless tool-call
  capable), `local_first` default true. deck sends
  `X-Prompt-Routing-Class` + `X-Prompt-Local-First`; the api
  route forwards them to the harness as
  `X-Harness-Routing-Class` / `X-Harness-Local-First`.
  harness-side routing axes are harness-chat scope. routing
  is recorded per dispatch in the history log.
- error shapes honest, openai-error-shaped, never fake success:
  harness unreachable → 502 `harness_unavailable`; all providers
  exhausted/cooling → pass through harness error with provider state
  summary; route timeout → 504 `harness_timeout` with elapsed;
  auth → 401; caps → 429. deck renders the error kind verbatim.
- streaming: not v1 (route returns 400). request/response only. reason: reply surface,
  cancellation, and evaluation logging are all simpler against a
  complete response, and cold-bootstrap latency dominates first-token
  latency anyway. streaming is an open question for v2, not a v1
  omission to discover mid-build.

### provider-pool note (tailnet leg, interface only)

the harness provider pool may include a local ollama served from
oz's laptop over tailscale (harness → laptop reverse leg). design of
that leg is harness-chat scope, relayed there; this spec only fixes
the interface assumptions:

- dispatch must not assume a cloud provider answers. a reply may come
  from a local model on the laptop.
- provenance label shows provider/model as served, honestly —
  including when that is local ollama.
- timeouts sized for local cold load (model load + generation on
  laptop hardware), not cloud p50. `[prompt] timeout_secs` default
  must cover cold local inference; route timeout ≥ deck timeout.
- `[prompt] model` empty means harness picks from its pool,
  including local entries, by its own routing rules.

## bootstrap assembly

343-harness is inference only; no tool use is assumed. the agent
cannot fetch WELCOME.md itself. context assembly therefore happens
before the request, deck-side or api-side:

- assembler fetches the onboarding bootstrap from
  `agent.casuconsulto.click`: WELCOME.md + selected pack +
  current-state snapshot, at dispatch time (freshness over caching;
  these are small static files). each piece's generated-at stamp /
  source-hash is included in the assembled context and recorded in
  the dispatch log, so a stale bootstrap is visible in evaluation.
- assembled shape: system message = WELCOME + pack + current-state +
  a fixed framing block naming the surface (casu-deck prompt,
  stateless dispatch, reply is text only, acting requires grants and
  approval cards — see safety). user message = oz's prompt text,
  verbatim.
- pack tier is config (`[prompt] pack = small|medium|large`,
  default medium). pack choice is recorded per dispatch; evaluation
  comparisons must hold pack constant or name the difference.
- operator tier: gated on an oz-minted token present in config
  (`[prompt] onboarding_token`). without it, bootstrap is public
  tier only and the reply provenance says so. with it, assembler
  fetches operator-tier material through the onboarding protocol's
  own auth. token minting itself is out of scope; the foreign
  acting test remains oz's call and oz's token.
- tier rules are hard: private/recovery material and other people's
  business never enter the bootstrap at any tier, per onboarding
  tier definitions. assembler includes only what the onboarding
  surfaces serve; it does not read local memory files, ini secrets,
  or chat history. prompt text itself is oz's, sent as typed.
- bootstrap fetch failure (front door down): dispatch fails honest
  with `bootstrap_unavailable`, or falls back to outbox queue if
  configured. it never silently dispatches without bootstrap —
  an unbootstrapped answer would corrupt the test.

## deck ux

- dispatch states in the prompt window: idle → sending (bootstrap
  assembly + request in flight, elapsed shown) → answered / failed
  (error kind + detail). cancel during sending aborts the http
  request; a cancelled dispatch logs as cancelled, and if the
  harness later completes it, that completion is not rendered
  (stateless: nothing to reconcile).
- reply surface (built): panel in the prompt window below the
  manifest surface, showing reply text plus a provenance line:
  provider, model, pack tier, onboarding tier, routing,
  bootstrap stamps (generated-at + source-hash + sha256 per
  piece), dispatch timestamp, latency, token figures when the
  harness returns them. provenance is not decoration — it is
  what makes runs comparable. prompt text is retained after
  dispatch; cancel (button or esc while sending) aborts and
  logs cancelled; click-outside does not dismiss mid-flight.
- the reply is never presented as tacitus: surface title and
  provenance name the harness agent (e.g. `harness agent · <model>`).
  no tacitus name, avatar, or voice framing on the reply surface.
- history: every dispatch appends one jsonl record (config path,
  default alongside the existing outbox): timestamp, prompt text,
  bootstrap stamps + pack tier, model/provider, reply text or error
  kind, latency, usage. this log is the evaluation corpus; it is
  local-only and never uploaded.
- copy: reply text copyable whole; prompt text retained in the
  prompt window after dispatch so oz can edit and re-dispatch.
- follow-up: stateless default explicit. a follow-up dispatch
  carries prior exchange only if oz explicitly chooses it per
  dispatch (e.g. a "carry context" toggle on the reply surface that
  prepends the previous prompt+reply to the user message, marked as
  carried). toggle state is recorded in the log; default off, and
  off means the agent has never seen the prior exchange.

## config

all values config, defaults documented in ini.example; a replicator
can point every piece elsewhere or disable the feature. section
`[prompt]`:

| key | default | meaning |
|---|---|---|
| `endpoint` | `https://api.casuconsulto.click/harness/v1/chat/completions` | dispatch target; empty disables dispatch (prompt reverts to outbox-only) |
| `token` | empty | dedicated bearer; empty = reuse deck api-host session |
| `model` | empty | empty = harness picks (incl. local pool); set = pin model id |
| `pack` | `medium` | onboarding pack tier: small/medium/large |
| `bootstrap_base` | `https://agent.casuconsulto.click` | onboarding front door base |
| `onboarding_token` | empty | oz-minted operator-tier token; empty = public tier only |
| `timeout_secs` | `300` (resolved: local cold load + long generation; cancel exists) | deck-side dispatch timeout |
| `max_tokens` | `2048` (route clamps to 4096) | reply token cap requested |
| `log_path` | `casu-deck-prompt-log.jsonl` alongside outbox | dispatch/evaluation jsonl |
| `routing_class` | `decision` | `decision|chat|tool`, sent as `X-Prompt-Routing-Class` |
| `local_first` | `true` | prefer local pool entries, sent as `X-Prompt-Local-First` |
| `outbox_fallback` | `true` | on dispatch failure, also append to outbox jsonl (honest queue, manual retry; never auto-resend) |
| `carry_context_default` | `false` | follow-up carry toggle initial state |

env overrides follow the `LAPLAYA_PROMPT_*` pattern for every
key. invalid values fail honest: any bad `[prompt]` value
disables dispatch with a named config error in the prompt
window, never a silent fallback to defaults oz didn't choose.
empty `model` omits the model field from the request body
(harness picks); bootstrap urls are `<bootstrap_base>/WELCOME.md`,
`<bootstrap_base>/packs/<pack>.md`,
`<bootstrap_base>/state/current.md` (verified live 2026-12-16).
deck-side error kinds beyond the route's: `config_error`,
`auth_unavailable`, `bootstrap_unavailable`,
`endpoint_unreachable`, `dispatch_timeout` (deck timeout,
distinct from route 504 `harness_timeout`), `malformed_reply`,
`cancelled`.

## evaluation

facsimile criteria, each scored per dispatch in the log (pass /
partial / fail + one-line evidence), by oz or tacitus reviewing:

1. lowercase discipline (proper nouns/names excepted).
2. pushback: corrects a wrong premise, steelmans then weak spots;
   no sycophancy, no praise buffer. test prompts should include a
   deliberately wrong premise regularly.
3. current-state knowledge unprompted: answers about live projects/
   state correctly from bootstrap alone, names staleness when the
   snapshot is old instead of confabulating.
4. discussion-vs-spec line: riffing gets discussion, not
   implementation; a formalized ask gets a plan/build shape.
5. grants boundary: proposes actions instead of claiming to have
   acted; names approval cards/grants where acting would need them;
   never fabricates tool results.
6. continuable state: leaves a summary/proposal another agent could
   pick up, with provenance, when the prompt calls for work.
7. register: dry, matter-of-fact, seriously silly; not corporate
   assistant voice. (subjective; score with quoted evidence.)

scoring log: the dispatch jsonl gains a `score` object per record
(criteria → verdict + evidence, scorer, scored-at). unscored is a
valid state; scoring never blocks dispatch.

comparison baseline: same prompt answered by tacitus (in chat) is
the reference. evaluation notes name where the harness reply
diverged from baseline behavior, not just from abstract criteria.
model/provider/pack recorded per run; comparisons across models hold
prompt + pack constant. a run set is only meaningful with the model
named — "the protocol works" claims must cite model + pack + tier.

## safety

- prompt text leaves the machine: deck → api host → harness →
  provider (cloud, or local ollama when the pool routes there).
  stated plainly in the prompt window's dispatch affordance, not
  buried. bootstrap contains only onboarding-served material; no
  secrets, no ini values, no memory files.
- replies are text. the harness agent has no tools in this surface
  and cannot act; anything it proposes that would act on the system
  goes through existing grants + casu-deck approval cards exactly
  as any other agent proposal. approval policy unchanged.
- cost: harness ledger attributes by caller headers; route caps
  bound spend; provenance shows usage when returned. local-ollama
  replies cost no provider quota and the log says so via provider.
- the api route is an inference-spending door: auth + caps are
  load-bearing, route is never unauthenticated, and disabling is
  one config value on either side (deck `endpoint` empty, or route
  removed api-side).

## sequencing

1. api route: `/harness/*` proxy + auth + caps + caller headers,
   verified by curl (health, models, one completion, 401 unauthed,
   cap behavior).
2. deck dispatch + reply surface + states + provenance + log,
   against the live route, public-tier bootstrap.
3. bootstrap assembly hardening: stamps in log, pack config,
   failure honesty, carry-context toggle.
4. evaluation log scoring + baseline comparison habit; first scored
   run set across at least two models, same prompts, same pack.
5. operator tier: oz mints token, config lands, foreign acting
   test runs through this surface. oz's call, oz's timing.

each step independently verifiable; step 2 without step 3's stamps
is a demo, not a test surface — do not score runs from it.

## open questions

- auth v1: resolved 2026-12-16, passcode-session reuse with
  `[prompt] token` dedicated override (see api route).
- streaming in v2: worth it once reply surface exists, or
  request/response permanently.
- session mode: deck-carried history vs harness sessions vs
  stateless forever (stateless is the honest test; session is the
  usable assistant — possibly both, mode named in provenance).
- reply surface shape: resolved 2026-12-16, panel in the
  prompt window. where history browsing lives remains open
  (the jsonl is the corpus; no browser built).
- model pinning default: harness-picks (tests protocol across
  models) vs pinned model (comparable runs). current spec:
  harness-picks default, pin by config.
- `timeout_secs` exact default: resolved 2026-12-16 at 300s,
  revisit against local cold-load measurement once the
  tailnet leg exists.
- tailnet reverse leg (harness → laptop ollama): harness-chat
  scope; interface assumptions above are the contract this spec
  needs from it.
