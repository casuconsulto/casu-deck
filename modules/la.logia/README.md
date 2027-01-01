# la.logia

la.logia is the logging system for
[casu-deck](../../README.md), and this module is its viewer
window. the log sink and store live in the daemon, the
deck's background service, so logging continues whether or
not the viewer is loaded. unloading the viewer does not stop
logging. it only closes the window onto the log.

entries come from every part of the deck: the shell (the
desktop app), the daemon, the supervisor (the process that
starts and watches the others), and sidecars (helper
processes a module runs alongside itself). they all land in
one store, in one entry shape, so what you saw on screen and
what a remote diagnostics query can pull back are the same
set of entries. the design rulings live in the la.logia
spec; this readme documents the current shape.

## what it does

the `logia.open` command in the palette (the deck's
searchable command list) toggles the viewer window, and so
does the `logs (la.logia)` tray entry. clicking an error
toast lands here, on the pane for the module that raised it.

sources are panes. there is a pane for everything, one each
for shell, daemon, and supervisor, and one per module seen
in the store. within a pane you can filter by level floor,
by kind, by text or regex, or to errors only. level always
shows as a shape plus a label, such as `■ [error]`, never as
color alone.

follow-tail keeps new entries landing live at the bottom.
scrolling up pauses the tail, and while paused the status
line counts the new errors that arrived. selecting an entry
shows its fields, objects, and exception under the list. you
can copy one entry or the whole filtered set, and export the
filtered set as jsonl or plain text.

a crash banner runs across the top of the window. it
surfaces native-crash, watchdog-relaunch, and unclean-boot
entries, with the dump name and relaunch count. dismissing
is per entry, and dismissals persist in
`cache/logia/banner-dismissed.json`.

this window reads through the daemon, over the
`logia-query` verb on the local protocol; it never opens
the store itself. remote queries do not go through this
window either. diagnostics serves the same store by
cursor, through the `log_since` parameter described
below.

## entry schema

an entry is a rich object, not a text line. the message is
the caption, and the evidence rides along with it. a plain
text line is always a valid entry, though: the message is
the only required payload, and fields and objects attach
when a producer has them.

every entry has three zones. the envelope is the reserved,
versioned outer shape in the table below. the `fields` zone
is freeform typed json that any producer can fill without
registering anything first, within size and depth caps. the
`objects` zone holds larger evidence, described after the
table. unknown top-level keys survive round-trip in the raw
json, so an extension one producer adds is still there when
another consumer reads the entry.

| field | meaning |
|---|---|
| `v` | envelope schema version |
| `seq` | sequence number, assigned by the sink |
| `ts` | when the event happened, per the producer |
| `ts_ingest` | when the sink took the entry in |
| `source` | who emitted it: `component` (shell, daemon, supervisor, or sidecar), `module`, `generation`, `boot_id`, `pid`, `version` |
| `level` | how bad it is: `debug`, `info`, `warn`, `error`, or `fatal` |
| `kind` | what sort of thing it is, such as `toast` or `dispatch` |
| `message` | the human-readable caption |
| `fields` | freeform typed json evidence |
| `objects` | attached evidence objects, inline or by blob reference |
| `exception` | type, message, stack, and inner exception, when there is one |
| `correlation_id` | ties entries from one user action together, across shell, daemon, and sidecar; `span_id` and `parent_span_id` nest work inside it |

a generation, in the `source` zone, is one loaded build of a
module. the deck can swap in a newer generation while
running, and the entry records which one was speaking.

level is how bad, and kind is what sort of thing. the two
are independent: a sanity check emits `level: info` with
`kind: test`, and a dispatch nobody handled is an error.
kinds are open-ended, so a module can name its own, such as
`asr.take-failed`. a few kinds are shared across the deck:

| kind | meaning |
|---|---|
| `toast` | a toast was shown, with title, body, and route in `fields` |
| `dispatch` | a dispatch table resolved an action, with the outcome in `fields` |
| `test` | a sanity emit, filterable and excluded from error routing |
| `progress` | progress spam, collapsed into one updating entry per source |
| `legacy` | an existing string log call, wrapped with metadata |
| `stdout` / `stderr` | a plain output line from a supervised process |

the sink assigns `seq` and `ts_ingest` itself, never the
producer, so ordering in the store is the sink's own.
readers poll with a cursor: `log_since` takes a `boot_id`
and a `seq`, and returns only newer entries plus a
`next_cursor` to poll from next time. a cursor from a dead
boot is answered with a named resync, never a silent gap.
results are trimmed to a size budget oldest-first, and
trimming is named with a `truncated` flag rather than done
quietly.

objects are evidence attached to an event. small json rides
inline. large things, such as a crash dump or a kept audio
take, are stored once in a blob store addressed by content
hash (`cache/logia/blobs/`, sha256), and the entry carries a
reference with the hash, size, and media type. each object
is typed and schema-versioned. the viewer renders types it
knows, and shows unknown types as a json tree or a download.
an unknown object never crashes the viewer.

redaction and caps guard the edges. entries are capped per
entry, per field, and per blob, and redaction runs in the
logging library and again where diagnostics serves entries
out, scrubbing tokens and secret-looking values from every
string. the sink never rejects an entry for schema sins.
oversize content truncates and is flagged, an unknown level
is coerced with the original preserved, and a malformed
object is kept as a blob of its raw bytes. a log that drops
the entry about its own failure would be worse than a messy
one.

## routing rules

routing happens in the sink, by rule, not by each producer
remembering to ask. everything goes to the store. live
entries go to subscribers. fatal and crash entries surface
on the next boot, in the crash banner. error and fatal
entries also raise a toast,
subject to the `error_toast_floor` and
`error_toast_suppress_modules` settings below.

error toasts dedupe. the same error from the same module
toasts once per 60-second window, and repeats inside the
window log without toasting again. every toast shown is
itself an entry, of kind `toast`, whatever its level. if you
saw it on screen, it is in the stream and a cursor poll can
return it. no toast path bypasses the sink, and `toast` and
`test` entries are excluded from error routing so toasts
cannot trigger toasts.

dispatch resolution is an entry too. open sets in the deck
route through dispatch tables populated by declaration, and
each resolution logs a `dispatch` entry: the `action`, the
`owner` that declared it, the `handler` that actually ran,
the `outcome` (handled, unresolved, refused, or error), the
`duration_ms`, and a correlation id tying it to whatever
the handler emitted. a handled dispatch logs at info. a
refused one is a warning, and an unresolved or errored one
is an error, because a dispatch nobody handled is an error
surface, not a no-op. "who handled this" is a query against
the store, not an excavation through the code.

## how it was built

la.logia was built in four slices, and all four are in.

| slice | what it covers | state |
|---|---|---|
| 1 | the sink in the daemon: entry type, store and blob store, ingest from supervisor capture and legacy log tails with twin dedupe and progress collapse, the diagnostics cursor, and error trapping in shell, daemon, and supervisor | built and device-verified |
| 2 | the logging library for producers, default-on routing, and the error-toast rule | built; the device cursor is live, and the click-into-filtered-viewer leg closed with slice 3 |
| 3 | this viewer module, with the crash banner | built |
| 4 | producers move to structured writes source by source, and legacy tailing retires per source as each one moves | built: the daemon puts entries into the sink directly (its stderr echo, and the line duplication it caused, are gone), and the shell spools structured entry json that the sink ingests with dedupe; toast, dispatch, and module writes carry typed fields and module/generation. legacy tailing remains only for the staged updater log, which is written by a separate short-lived process |

the store is sqlite (`cache/logia/entries.db`, write-ahead
log, the daemon sink as its single writer): typed columns
with indexes on time, source, module, level, and kind, a
full-text index over the message, and the raw entry json
stored beside the columns so unknown extension keys survive
round-trip. the blob store stays a directory of files named
by content hash. nobody opens the database directly. this
viewer asks the daemon through the `logia-query` local
protocol verb, and diagnostics serves the same sink by
cursor, so redaction and caps live at that one egress. the
append-only jsonl file the store used before sqlite imports
once when the sink first opens the database and is renamed
aside, never dropped; a malformed line in it stays in the
renamed file, counted in a migration entry in the log
itself.

the four-way kill test (kill a sidecar, throw in a module
command, panic a daemon module, native-crash the shell, and
get four correctly tagged entries with no silent death and
no neighbour damage) is ci-proven leg by leg: a killed
sidecar lands an error `sidecar.exit` entry tagged with
module, dependency, exit code, and its last stderr, and
supervision restarts it; a throwing module command lands
`module.command-error` plus a dispatch error entry, degrades
that module by name in its state, and neighbouring commands
keep answering; a panicking daemon boundary lands a fatal
`daemon.panic` entry with stack and marks the boot record
`panic:<where>`; the native-crash trap appends a fatal
`shell.native-crash` entry to the spool synchronously, the
daemon ingests the spool on next boot, and the crash banner
surfaces it with the dump name. the device legs that remain
are the real faults on the lenovo: kill the la.logos brain
process and watch the entry, toast, and restart; trigger a
real native fault in the shell and check the minidump, the
spool entry, and the banner on relaunch.

one piece is deferred by design: serialized structure
snapshots that the viewer reconstructs and lets you probe,
inspecting fields and diffing snapshots. the base it was
waiting on is built, so now it just waits its turn. the entry
schema already carries the type and schema version it needs.

## structure

```
LogiaModule.cs     entry: commands, settings, snapshot
LogiaWindow.cs     viewer window (code-built, no xaml)
LogiaViewer.cs     entry/filter/banner/export rules
LogiaRouting.cs    error-toast dedupe + broker provider
LogiaCrashEntry.cs native-crash spool entry shape
LogiaSettings.cs   [logia] section declaration
```

the filter, crash-banner, export, and follow-tail rules live
in this module (core-extraction step 6), pinned by tests in
`Laplaya.Wpf.Tests`. the window is rendering plus the sink
query. shell producers reach the error-toast rule through
the `logia.routing` broker capability, with a transcribed
shell-seam fallback when no generation provides it, so an
error toast never depends on the viewer being loaded. the
command is declared in-module (`LogiaCommands`) and
persisted host-side, so it stays bindable and
palette-visible when this generation is down; dispatching
it then fails by name.

## config

the ini `[logia]` section is claimed by this module
(contract v24 declared sections) and holds these settings;
they also appear in options under la.logia, resolving
through the persisted declaration while the generation is
down.

| key | meaning |
|---|---|
| `retention_days` | the viewer hides entries older than this; 0 shows all |
| `progress_collapse` | hide `kind=progress` rows in the viewer |
| `error_toast_floor` | `error`, `fatal`, or `off`: the lowest level that raises a toast |
| `error_toast_suppress_modules` | comma-separated module ids whose errors log without a toast |

entries always land in the log, whatever the toast settings
say. the store itself is the daemon's, at `cache/logia/`
beside the daemon.

## lifecycle

the module is hot-swappable, which means the host can replace its
loaded generation — one loaded copy of the module's code — with a
newer one while the deck keeps running. the outgoing generation
hands its state over as a snapshot, a serialized bundle that the
incoming generation restores from. the open state and the filter
ride the snapshot across a swap.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one fails.
the module has its own artifact, its own version, and its own
update channel, `module-la.logia`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
