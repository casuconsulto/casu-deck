# la.cast — casu-deck sends media to the tv, and drives it

status: spec, 2026-12-18. oz asked whether casu-deck could cast
to his tv, clarified the center of it — direct mode, send a url
for one of the songs — then added: la.cast should also be able
to control YouTube etc if possible. this file is the contract.
slice 1 built 2026-12-18 on oz's go (ecp client + discovery +
remote + YouTube launch + palette/window/bar chip; agent lane
carded by default, oz palette direct; fake-roku tests, device
proof owed on oz's onn tv). slices 2-4 remain spec.

## provenance

oz's tv is an onn Roku TV (2026-12-18). on 2026-12-18 oz set
settings > system > advanced system settings > control by
mobile apps > network access to permissive. permissive works,
but it is wider than la.cast needs: enabled (called default on
older Roku OS) accepts every command from the local network,
which is all la.cast ever sends. permissive additionally
accepts commands from publicly addressable sources. spec
assumes enabled-or-permissive; oz can dial it back to enabled
and nothing here changes. if keypresses start failing after a
Roku OS update, this setting is the first suspect — Roku has
tightened it before (os 14.1 made keypress require enabled).

## the shape in one paragraph

casu-deck does not stream audio to the tv. it hands the tv
addresses and commands over the lan, and the tv fetches and
plays things itself. for la.playa tracks that address is the
track's own `audio_url`, played by a tv-side channel that
accepts a media url. for YouTube and friends it is a channel
launch with a deep link. casu-deck stays the brain: queue,
next-track decisions, transport, state. the tv is a dumb,
loud endpoint with a screen.

## verified facts this spec rests on

checked 2026-12-18, sources at the end.

- direct-mode tracks carry `audio_url` (`player.Track`). for
  library tracks the daemon fetches it with a plain http get,
  no auth headers, no cookies (`httpOpener` in
  `go/internal/daemon/stream.go`). a url the daemon can fetch
  bare is a url the tv can fetch bare. local tracks are the
  exception: `audio_url` is a filesystem path, no `://`.
- Roku ecp is a local http api on port 8060, discoverable via
  ssdp (`ST: roku:ecp`). commands used here: `query/device-info`
  (includes `ecp-setting-mode`), `query/apps`,
  `query/active-app`, `query/media-player`, `launch/<id>`,
  `input`, `keypress/<key>`. ecp has no authentication; anyone
  on the lan can send it commands once network access allows.
- Media Assistant is a Roku channel store channel (id 782875)
  that plays a media url sent as a deep link:
  `post /launch/782875?u=<encoded url>&t=a&songFormat=mp3&
  songName=...&artistName=...&albumName=...&albumArt=...`.
  `t=a` is the audio ui. it holds exactly one enqueued next
  item (`enqueue=true`), supports a skip action, and its
  screensaver-during-playback setting must be off or enqueued
  items stop advancing. ecp cannot install it; oz installs it
  from the channel store once, by hand.
- YouTube on Roku is channel 837 and deep-links by video id:
  `post /launch/837?contentId=<11-char id>&mediaType=movie`
  autoplays, no post-launch keypress. `mediaType` is ignored
  by the app but sent anyway for uniformity.
- ecp `search` command is sunset (os 12). there is no
  supported way to search inside a channel from outside.
- `player.Track` has no album-art field today. title, artist,
  album, duration, source exist; art does not reach the daemon.

## goals

1. send the current (or a chosen) la.playa direct-mode track
   to the tv and keep the queue playing there, deck-driven.
2. control YouTube on the tv from the deck: launch a video by
   url/id, queue videos deck-side, transport via keypress.
3. generic tv control: remote keys, volume, mute, power,
   input switching, launch any installed channel by name.
4. honest state: the deck shows what the tv is actually
   doing, and yields immediately when a human with the
   physical remote takes over.

## non-goals (v1)

- screen mirroring / Miracast. windows already does it
  (`win+k`); la.cast does not reimplement it.
- the radio stream. stream mode already has a station url;
  sending that url through the same Media Assistant path is
  trivially possible later, but it is not the center here.
  direct track urls are.
- transcoding. a track format the tv cannot play fails by
  name; the deck does not silently convert.
- searching inside YouTube or other channels. paste a url or
  id. (a laptop-side search that produces urls is a later
  idea, not v1.)
- blind menu navigation automation in third-party channels.
  launch + deep link + transport keys only; no scripted
  d-pad walks through ui the deck cannot see.
- eq/visualizer on the tv. the tv plays the raw file. the
  processed output stays a laptop thing (or a mirroring thing).

## architecture

compiled-in module lane, like la.irc/la.toys. ownership split
follows docs/ownership.md:

- **daemon (go)** owns everything network: ssdp discovery,
  ecp client, cast session state machine, queue driving,
  local-file http server. new package `go/internal/cast`.
  the daemon is the only part that talks to the tv.
- **wpf shell** owns surfaces: command registry entries,
  palette entries, bar status chip, queue context-menu item.
  no tv logic in wpf beyond rendering daemon state.
- **config** in ini under `[cast]`: `enabled`, `device`
  (serial/usn once picked), `ip` manual override (skips
  discovery), `media_assistant_id` override (default 782875,
  `dev` if sideloaded). no hardcoded ip, no hardcoded device
  name. channel ids for YouTube etc are resolved by name from
  `query/apps` at runtime and cached; known ids are fallback
  hints only, never the source of truth.

### discovery and identity

- ssdp m-search for `roku:ecp`, collect location + usn.
  multiple tvs: oz picks once, choice persisted by usn
  (serial), ip is rediscovered each session — dhcp changes
  must not break casting.
- manual `ip` in ini bypasses discovery entirely (client
  isolation, weird networks).
- on connect, `query/device-info`: confirm it is a Roku,
  read `ecp-setting-mode`. limited/disabled is a named error
  with the exact settings path to fix it, not a generic
  failure. permissive/enabled/default all proceed.
- tv asleep/off: ecp may not answer. error names it and
  mentions fast tv start (settings > system > power) as the
  setting that makes wake-by-ecp reliable. la.cast never
  pretends a command landed when nothing answered.

## direct track casting

### sending one track

- command `cast.send` sends the current track; queue context
  menu sends a chosen track. both resolve the track to a
  tv-fetchable url:
  - `audio_url` with `://` — sent as-is.
  - local path — served by the local-file server (below),
    sent as a lan url.
- launch Media Assistant with `t=a`, `songFormat` derived
  from the file extension, `songName`/`artistName`/
  `albumName` from the track, `duration` when known.
  `albumArt` only if an art url exists; v1 it usually will
  not (see verified facts). adding `art_url` to the track
  pipeline is a named follow-up, not a v1 blocker.
- if Media Assistant is absent from `query/apps`, fail by
  name with install instructions. never launch blind.

### session and queue driving

- casting starts a cast session. local playback pauses;
  the deck's transport (play/pause/next/prev/seek/volume)
  routes to the tv while the session is active. stopping the
  session (`cast.stop`, or the tv leaving Media Assistant)
  leaves local playback paused where it was. no surprise
  resume, no double audio.
- the deck enqueues exactly one next track
  (`enqueue=true`) and tops the slot up as tracks roll over.
  next-track choice uses la.playa's own queue semantics
  (shuffle/repeat via the existing resolve-next logic), so
  the tv queue is the deck queue, not a second queue.
- session state comes from polling `query/media-player`
  (state, position, duration) at a modest interval, plus
  `query/active-app`. poll, do not assume: a launch that
  returned 200 is not proof of playback.
- yield rule: if active-app stops being Media Assistant, or
  the media-player state contradicts the session (someone
  paused with the physical remote, someone changed input),
  the session reflects reality or ends. the deck never
  fights a human for the tv. physical-remote pause shows as
  paused in the deck; it does not auto-resume.
- handoff at current position is not v1. sending a track
  starts it from the top. (`timeOffset` in Media Assistant
  only fakes the displayed time.) seek-after-launch or
  byte-offset serving can come later if oz wants it.

### local-file server

- daemon serves only files that are in the active cast
  session's queue, addressed by an unguessable per-session
  token in the path. no directory listing, no path traversal,
  canonicalized paths checked against the queued files.
- range requests supported (the tv seeks and buffers with
  them). correct content-type per extension.
- binds the lan interface, not loopback; windows firewall
  prompt on first use is expected and named in the error
  path if the tv cannot fetch. server stops with the session.
- the token url is a capability: anyone on the lan who has
  it can fetch that file while the session lives. that is
  the accepted shape (same trust level as ecp itself), and
  it dies with the session.

## YouTube and channel control

### generic remote

- `cast.remote` surface: d-pad, ok, back, home, play/pause,
  fwd/rev, instant replay, info; tv keys volume up/down,
  mute, power, input hdmi1-4/tuner/av. all plain
  `keypress/<key>` posts. text entry via `keypress/Lit_<char>`
  when a keyboard is up on the tv, driven from a deck text
  box — typing a search on the laptop beats d-pad hunting.
- `cast.launch <name>`: resolve name against `query/apps`,
  launch it. unknown name fails listing close matches.

### YouTube

- `cast.youtube <url-or-id>`: extract the 11-char video id
  from watch/youtu.be/shorts/live/embed urls, or accept a
  bare id. launch channel 837 (resolved by name first) with
  `contentId=<id>&mediaType=movie`. autoplay is the app's
  behavior; no post-launch keypress.
- video queue is deck-side, same brain as track casting:
  queue several urls, deck polls media-player and launches
  the next when the current ends. ads and end-screens make
  end detection fuzzy; the state machine tolerates position
  stalls and requires state=stop/finished (or position past
  duration with no progress) before advancing, and never
  advances twice for one ending.
- playlist urls (`list=`): v1 extracts the video id and
  ignores the playlist, saying so. expanding a playlist
  deck-side needs a resolver and is a later slice.
- transport while YouTube is active is keypresses (play,
  fwd/rev seek). there is no ecp seek-to-position; do not
  fake one.

### other channels (the "etc")

- a small deep-link registry: url pattern -> channel name,
  content-id extraction, mediaType, post-launch key if any,
  and a verified flag. YouTube ships verified. netflix,
  disney+, hulu, max, prime video, peacock, apple tv+ are
  known channel ids with per-channel deep-link behavior that
  is not verified on oz's tv; registry entries for them ship
  launch-only (open the channel, tell oz content selection
  is manual) until each is device-verified, then flip the
  flag with the verified param shape. apple tv+ is reported
  to ignore deep links entirely; assume launch-only forever
  until proven otherwise.
- `cast.url <url>` runs the registry: match, extract, launch.
  no match is a named error, not a guess.

## commands and surfaces

command registry entries (all keybindable, palette-visible,
settings-derived like every other command):

- `cast.send` — send current track to tv / start session
- `cast.stop` — end session
- `cast.youtube` — prompt for url/id, play on tv
- `cast.url` — prompt for url, registry dispatch
- `cast.launch` — prompt/pick channel by name
- `cast.remote` — remote surface
- `cast.volume.up` / `cast.volume.down` / `cast.mute`
- `cast.power`, `cast.input` (pick)

surfaces v1: palette entries, a bar status chip (tv name +
session state: idle/casting track title/YouTube/paused/
unreachable — state shown by label, never color alone), and
"send to tv" in the queue context menu. no new window in v1;
the remote is a small transient surface in the la.irc drawer
grammar if it needs one, decided at build time.

agent surface: cast commands ride the same daemon command
lane as player commands, so tacitus can drive them. proposal,
oz's call: oz-initiated casting needs no approval card;
agent-initiated casting (putting sound/picture on a tv in
shared space) is approval-carded like other outward acts.
default until oz rules: carded.

## failure modes, named

- tv unreachable / asleep / wrong network / client isolation:
  named, with the check that distinguishes them (discovery
  found nothing vs ip set but no answer vs device-info
  answered but keypress refused).
- network access limited/disabled: named, exact settings
  path, note that only the physical remote can change it.
- Media Assistant not installed: named, install steps.
- unsupported track format: named with the format; session
  does not advance past it silently — it stops and says why,
  or skips with a visible note. build decides, silence does
  not.
- expired/dead `audio_url`: tv fetch fails, media-player
  never reaches playing; session errors by track name.
- queue drift (physical remote, another app, input change):
  yield rule above. state shown is tv truth, not deck hope.
- screensaver eating the enqueue slot: setup checklist item;
  if enqueued track does not start and screensaver is the
  likely cause, say so.

## setup checklist (oz's hands, once)

1. install Media Assistant from the Roku channel store.
2. network access enabled or permissive (done 2026-12-18:
   permissive; enabled is enough).
3. Media Assistant settings: screensaver during playback off.
4. optional: fast tv start on, for wake reliability.
5. optional: screen mirroring mode prompt, for `win+k`
   (windows' job, not la.cast's, but same tv).

## slices

1. **ecp client + discovery + remote + YouTube launch.**
   proves the tv obeys the deck. fake-roku tests + device
   proof.
2. **direct track casting + queue driving.** Media Assistant
   path, enqueue top-up, yield rule, bar chip.
3. **local-file server.** local tracks cast like library
   tracks.
4. **deep-link registry etc.** url dispatch, per-channel
   verification flips, YouTube queue polish.

each slice: tests first where the logic is pure (url/id
extraction, launch param encoding, enqueue state machine,
token/range server), fake-roku http server for the client,
then device proof on oz's onn tv — the tv is the only proof
that counts for playback claims, and the report labels proof
level honestly (unit/fake/device). ci verification reads run
log test counts, per house rule.

## acceptance

- oz, direct mode, one command: current song plays on the tv
  with title/artist on screen, next song follows without
  touching the remote, deck transport pauses/skips the tv.
- oz pastes a YouTube url into the palette: video plays on
  the tv; deck pause works; queued second video follows.
- physical remote pause/input-change is reflected in the
  deck within one poll interval; deck does not fight back.
- local file track casts and plays; token url dead after
  session stop.
- every failure above produces its named error, verified by
  causing at least: tv off, network access limited, Media
  Assistant missing (or simulated), bad url.

## association + layout (oz dec 18 13:27 cst)

- device proof failed as shipped: ssdp got zero answers on
  oz's lan (chrome casting worked; chrome cast is not ssdp),
  buttons silently did nothing visible. association is now
  a ladder: per-interface ssdp m-search (multicast +
  broadcast), then unicast subnet scan for ecp :8060 across
  local private /24s, then manual ip (tv settings > network
  > about). found tv persists to [cast] ip/device.
- cast popout header always shows association state + find
  tv + manual ip + cast current song. [cast] layout is an
  opt-in ordered element list (pair,library,youtube,search,
  channel,remote,volume,inputs,text); empty = all, pair
  always first.
- library song finder in the popout + cast current song:
  direct-url tracks launch Media Assistant (slice 2 send);
  local-file tracks fail by name until the local-file
  server slice. youtube browse = search + preset queries,
  thumbnails/titles, click casts.

## redesign (oz dec 18 13:43 cst)

- remote looks like a remote: narrow popout, d-pad +
  transport + volume + inputs + app chips (youtube/
  netflix/hulu/prime video/spotify). minimal text: the
  only text field is the youtube omnibox -- a query
  searches (thumbnails/titles, click casts), a youtube
  url or bare video id launches directly. no separate
  url box, no channel box, no type-on-tv box, no
  library-song text field.
- cast current song = 📺 icon on the main player ui
  (mode row by shuffle/repeat). cast a specific song =
  right-click in the library track list (or queue
  slideout) -> cast to tv.
- connect-by-ip is reveal-only (`ip ▸` in the pair
  header), pre-filled with the determined tv address
  once association knows it; never clobbers a typed edit.
- [cast] layout elements now pair,omnibox,channel,
  remote,volume,inputs; old youtube/search names merge
  into omnibox, library/text are dropped.

## popout fit + dropdowns (oz dec 18 13:51 cst)

- popout was cut off at the side: chip rows (inputs,
  browse presets) overflowed the remote width. rows
  wrap, header is columned, and the window clamps into
  the work area on open.
- app launcher and hdmi input are dropdowns at the
  bottom (default order pair,omnibox,remote,volume,
  channel,inputs); picking fires and resets.
- status line is transient: outcome/search lines revert
  to the layout hint after 4s instead of sticking.

## keyboard + arrow nav (oz dec 18 14:24 cst)

- type-on-tv keyboard restored under the remote
  ("type keyboard to tv would be useful to have
  still"): text field + type button/enter sends
  cast-text (Lit_ keypresses), ⌫ sends one tv
  backspace (new remote key `backspace`). layout
  element `keyboard`; old `text` name maps to it.
  default order pair,omnibox,remote,keyboard,volume,
  channel,inputs.
- while the popout is focused, arrows are the tv
  d-pad and enter is ok -- except in text fields
  (omnibox/type/ip), dropdowns, and the results
  list, where they stay local. esc still closes.

## open questions for oz

- agent-initiated casting approval-carded? (proposal: yes)
- cast start pauses local — or should local keep playing
  muted as a monitor? (proposal: pause, one audio truth)
- album art: worth adding `art_url` to the track pipeline
  for the tv screen? (proposal: yes, small, slice 2.5)
- YouTube search from the deck later, or paste-url forever?

## sources

- Roku ecp docs: https://developer.roku.com/dev/docs/external-control-api
- Roku deep linking: https://developer.roku.com/dev/docs/implementing-deep-linking
- Media Assistant: https://github.com/MedievalApple/Media-Assistant
- network access levels: https://support.roku.com/en-ca/article/can-my-roku-streaming-device-be-controlled-using-an-app
- YouTube channel/deep-link behavior (secondary, device-verify
  in slice 1): https://github.com/jacob-meacham/roku-deeplink-spec

## no-install fallback: dlna pull (oz dec 18 14:10 cst)

the tv is shared; installing media assistant is not
oz's unilateral call. research verdict: roku has no
push-a-url api without a receiver channel, and is not
a dlna renderer (no AVTransport SetAVTransportURI --
dlna on roku is pull-only, inside Roku Media Player).
alternatives weighed:

- **dlna server + Roku Media Player (shipped)**:
  daemon serves a tiny upnp MediaServer
  (`la.cast (casu-deck)`, ssdp + ContentDirectory
  Browse, res = the track's audio_url, tv fetches it
  directly). Roku Media Player is preinstalled on
  some tvs and browses dlna servers; when query/apps
  shows it and media assistant is absent, cast-send
  publishes the track, launches the player, and oz
  picks audio > la.cast > track once (star > set
  favorite dlna server = one-step after). pull model,
  honest manual step, zero installs when the player
  is already there. windows firewall prompt on first
  bind is named in the message.
- **media assistant / web video caster receiver**:
  both are channel installs; same social cost.
- **sideloaded dev channel**: developer mode on a
  shared tv, strictly worse.
- **airplay**: onn roku tvs are airplay-2 receivers,
  but a windows sender needs fairplay-era auth;
  not a small honest slice.
- **miracast mirroring (win+k)**: works today, whole
  screen + laptop audio path, not url sharing.
- **youtube**: already the video path; songs only if
  they exist there.

fallback chain in cast-send: media assistant
installed -> launch with url (push). else Roku Media
Player installed -> dlna publish + launch (pull).
else named error listing the options, no doomed
launch. queue-as-container (publish the whole queue,
player advances folder-style) is the named follow-up
once single-track device proof lands.

## station stream + playlists + cast mode (oz dec 18 14:28-14:29 cst)

- pls: media assistant/roku do not parse .pls; daemon resolves
  File1= and casts the underlying mp3 stream, `isLive=true`.
  `cast-stream` (default station radio.mp3), palette cast.stream.
- playlists: media assistant queues exactly one enqueued item,
  so daemon chains (launch 1, enqueue 2, enqueue next as each
  duration elapses; new cast cancels). screensaver-during-
  playback must be off or enqueued stops. no media assistant:
  dlna container with the whole queue/playlist, Roku Media
  Player plays it sequentially. `cast-playlist` = queue from
  current index, sys: playlist id, or `track_ids` selection
  block (library multi-select, display order); right-click
  playlist in library casts it (api playlists load then
  cast queue).
- cast mode: mode chip cycles direct -> stream -> cast.
  entering from stream casts the station stream; else casts
  queue from index. transport controls tv (play/pause key,
  next/prev/queue-play/play-track re-cast from new index).

## extraction: la.cast hot-swap module (oz dec 20 2026)

the cast window/client surface is now the
`modules/la.cast` hotswappable module (contracts
v10, sequence after la.library; screenshots next).
shape:

- **module owns** the window/client surface:
  association header (find tv + manual ip reveal),
  youtube omnibox (search/channel browse, lazy
  thumbnails + continuation, click casts), remote
  d-pad/transport + arrows/enter keyboard nav,
  type-on-tv keyboard, volume/mute, channel + hdmi
  dropdowns, live [cast] layout sections. surface
  is code-built, no xaml (loose-xaml rule by
  construction, no baml); contracts + core only.
- **shell lends** (v10): resolved [cast] layout +
  restore switch, daemon cast-state feed off the
  status poll (association/label/mode, subscribe
  replays last known, never discovers or casts),
  typed daemon cast verbs, window registration
  ceremony/fullscreen + pin, commands/settings/
  ini/log, toast. bar tv chip + player cast icon
  stay shell chrome.
- **daemon keeps** discovery (ssdp/ecp association
  ladder, manual ip, association persist to
  [cast] ip/device), dlna MediaServer fallback,
  pls resolution, playlist chaining/container,
  cast-mode transport + mode persist across boot
  with no auto-cast. agent cast cards daemon-side
  under policy.cast; oz-initiated direct. no
  channel installs ever: the tv is shared, dlna
  pull is the no-install fallback.
- **commands/settings**: cast owner cast, cast.*
  ids + cast-* actions preserved as declared
  module commands; settings row declared is
  [cast] layout only (enabled/device/ip/
  media_assistant_id stay daemon rows).
- **window ceremony**: always-on-top manual-close
  exception preserved (descriptor default-pinned,
  ini topmost.cast unpin wins, fullscreen does
  not hide, passkey ceremony drop still clears).
- **state handoff**: open/focus/query+caret/ip
  text+reveal/type text/channel/results/scroll/
  status + association/mode + pinned/geometry,
  swap snapshot and ini [cast] restore.json
  restart restore (honours [hub] restore_state;
  shell ui snapshot never carried cast, no legacy
  seed). restoring never searches, pairs, or
  casts.
- **fallback**: bundled artifact + host last-good,
  no compiled duplicate, own channel/version (0.1
  epoch, legacy window/client paths in the build
  count), snapshot-free module publishes after the
  extraction snapshot. module absent = named
  dispatch failure on bar chip/button + palette
  cast.*; library cast seam (CastLibraryTracks/
  Playlist) routes through the generation with a
  direct-verb fallback, queue/player-icon cast
  same, so library cast survives module-down.
- **device proof owed**: association ladder,
  remote/transport/volume/inputs, youtube
  search/channel/lazy, dlna pull, cast mode --
  on oz's shared onn tv, oz-initiated only.
