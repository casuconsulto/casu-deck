# approval history — api ledger + deck lookback

oz, dec 17 2026 01:01 cst: "i want all approvals etc to
also be delivered to the deck but i also want it to keep a
record of approval history. the api can do that and the
deck etc can sync to that or whatever but i want to be
able to look back and see previous approvals" and "obviously
i can't change them but it's more for auditing than
anything".

## model

- casu-mcp api owns an append-only approval ledger: every
  approval/proposal it routes (local-agent grant/update/
  exec proposals, deck cards, phone answers) lands there
  with scope summary, timestamps, and resolution. no
  edit/delete surface. no signatures, canonical bytes,
  nonces, or challenges are stored or served — audit
  metadata only.
- casu-deck syncs the ledger into a local cache and merges
  it with the daemon's own audit jsonl (deck-local cards:
  hub update/reload, player approvals, veto lapses), so
  history covers approvals the api never saw and survives
  api/network outage from cache.
- deck history ui: approvals window, history tab —
  paginated newest-first, filter by kind and resolution,
  sync state shown honestly (cached/offline/error).
  read-only: history entries have no answer controls,
  ever. pending queue behavior unchanged.

## ledger contract (casu-mcp -> deck)

agreed with local-agent chat dec 17 2026; api side builds
the ledger, deck side consumes exactly this:

`GET /approvals/v1/history?after=<seq>&limit=<n>`
ascending sync page. `?before=<seq>&limit=<n>&kind=<k>&
resolution=<r>` descending lookback page. response
`{entries: [...], next_after: <seq|null>}` (deck also
tolerates a bare array).

entry: `{seq, id, kind, class, title, scope_summary,
origin, requested_at, resolved_at, resolution,
answered_via, expires_at}` — timestamps rfc3339,
resolution one of approved|denied|expired|refused|
auto-approved|timeout|other (free-form tolerated),
kind e.g. proposal|approval|dialogue|grant|update|exec.

auth: bearer enrolled desktop device token (the card-bus
token, cache_dir/laplaya-bus-token) or dashboard session.
deck sends the device token when enrolled; unenrolled =
sync reports auth-needed, local history still shows.

ledger starts at api deployment; past proposals lived in
an in-memory mailbox and cannot be backfilled. deck-local
audit history predates it and merges in.

## deck side

- config `[approval] history_url` (env
  `LAPLAYA_APPROVAL_HISTORY_URL`), default
  `https://mcp.casuconsulto.click/approvals/v1/history`;
  empty disables sync (local audit history only).
- daemon sync: on history verb refresh + at boot,
  `after=<max cached seq>` pages until short page;
  entries append to cache_dir/casu-approval-history.jsonl,
  deduped by seq. failure keeps cache, records last error;
  never blocks approvals.
- local verb `approval-history {limit, before, kind,
  resolution, refresh}` (local-only, mcp refused): merged
  ledger-cache + local-audit entries, newest first,
  cursor-paginated, filters applied daemon-side.
  local audit entries carry `source: "local"`, ledger
  entries `source: "api"`; same id in both = api entry
  wins (richer scope), local fills gaps.
- ui: approvals window pending|history tabs; history
  kind/resolution filter combos, load-more pagination,
  refresh triggers sync, sync/cache status line.

## non-goals

- no mutation of history from deck or api ui.
- no signing material in ledger or cache.
- pending-card delivery unchanged (queue/toast/phone
  fan-out already live); history is lookback only.
