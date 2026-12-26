# approval history — api ledger + deck lookback

every approval the deck shows you leaves a record you can look
back at later. you cannot change a past approval — that is rather
the point — but you can audit who asked, what the scope was, and
how it resolved. this document is the contract between the api
ledger that keeps the record and the deck history view that reads
it. for how cards reach you in the first place, see
[card-bus.md](card-bus.md) and
[phone-approvals.md](phone-approvals.md).

## model

- casu-mcp api owns an append-only approval ledger: every
  approval/proposal it routes (local-agent grant/update/exec
  proposals, deck cards, phone answers) lands there with scope
  summary, timestamps, and resolution. no edit/delete surface. no
  signatures, canonical bytes, nonces, or challenges are stored or
  served — audit metadata only.
- casu-deck syncs the ledger into a local cache and merges it with
  the daemon's own audit jsonl (deck-local cards: hub update/reload,
  player approvals, veto lapses), so history covers approvals the
  api never saw and survives api/network outage from cache.
- deck history ui: approvals window, history tab — paginated
  newest-first, filter by kind and resolution, sync state shown
  honestly (cached/offline/error). read-only: history entries have
  no answer controls, ever. pending queue behavior unchanged.

## ledger contract (casu-mcp -> deck)

the api side builds the ledger; the deck side consumes exactly
this:

`GET /approvals/v1/history?after=<seq>&limit=<n>` ascending sync
page. `?before=<seq>&limit=<n>&kind=<k>& resolution=<r>` descending
lookback page. response `{entries: [...], next_after: <seq|null>}`
(deck also tolerates a bare array).

entry: `{seq, id, kind, class, title, scope_summary, origin,
requested_at, resolved_at, resolution, answered_via, expires_at}` —
timestamps rfc3339, resolution one of
approved|denied|expired|refused| auto-approved|timeout|other
(free-form tolerated), kind e.g.
proposal|approval|dialogue|grant|update|exec.

auth: the desktop device token as a bearer credential (the
card-bus token, `cache_dir/laplaya-bus-token`), or a dashboard
session. deck sends the
device token when enrolled; unenrolled = sync reports auth-needed,
local history still shows.

the ledger starts when the api side deploys; proposals from before
that lived in an in-memory mailbox and cannot be backfilled.
deck-local audit history is older than the ledger and merges in
alongside it.

## deck side

- config `[approval] history_url` (env
  `LAPLAYA_APPROVAL_HISTORY_URL`), default
  `https://mcp.casuconsulto.click/approvals/v1/history`; empty
  disables sync (local audit history only).
- daemon sync: on history verb refresh + at boot,
  `after=<max cached seq>` pages until short page; entries append to
  cache_dir/casu-approval-history.jsonl, deduped by seq. failure
  keeps cache, records last error; never blocks approvals.
- local verb `approval-history {limit, before, kind, resolution,
  refresh}` (local-only, mcp refused): merged ledger-cache +
  local-audit entries, newest first, cursor-paginated, filters
  applied daemon-side. local audit entries carry `source: "local"`,
  ledger entries `source: "api"`; same id in both = api entry wins
  (richer scope), local fills gaps.
- ui: approvals window pending|history tabs; history kind/resolution
  filter combos, load-more pagination, refresh triggers sync,
  sync/cache status line.

## non-goals

- no mutation of history from deck or api ui.
- no signing material in ledger or cache.
- pending-card delivery unchanged (queue/toast/phone fan-out already
  live); history is lookback only.
