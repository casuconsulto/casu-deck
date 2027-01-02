// Package daemon: desktop session, go engine. registers
// sid/class/label, polls api commands target=desktop (server
// partitions by session), heartbeats now, counts plays at 30s.
// local control json-lines 127.0.0.1:control_port, identical
// verbs/status to rust (docs/local-protocol.md).
//
// startup/responsiveness contract (oz dec 13 2026, daemon froze
// constantly on start): protocol listens FIRST, status file is
// written before any network, and NO network call ever runs on
// the main loop -- health, library sync, heartbeat, play count,
// stream open and audio-device init are all async with
// bounded timeouts, results land as events. poll/heartbeat
// failures back off instead of hammering. every phase logs its
// elapsed time so a slow start is diagnosable from the log.
package daemon

import (
	"bufio"
	"bytes"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"math"
	"math/rand"
	"net"
	"net/http"
	"net/url"
	"os"
	"os/signal"
	"path/filepath"
	"regexp"
	"runtime/debug"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"laplaya/internal/audio"
	"laplaya/internal/cast"
	"laplaya/internal/config"
	"laplaya/internal/eq"
	"laplaya/internal/holder"
	"laplaya/internal/logia"
	"laplaya/internal/player"
)

// bounded network timeouts; vars so tests can shrink them.
// api/heartbeat 15s (dec 14 2026): 5s heartbeat / 8s poll timed
// out awaiting headers on a healthy-but-slow path (api answers
// in ms locally; the slow leg is network/tls). both calls are
// async single-flight, so a generous bound costs nothing and
// failure detection still lands well inside heartbeat cadence
// usefulness. poll backoff + log throttle bound the noise.
var (
	healthTimeout  = 10 * time.Second
	libraryTimeout = 20 * time.Second
	mediaTimeout   = 60 * time.Second
	enqueueTimeout = 2 * time.Second
	// holderDrainReplyGrace: beat between __holder-drain
	// reply and the enqueued shutdown, so the reply lands
	// before exit (tests shrink it).
	holderDrainReplyGrace = 50 * time.Millisecond
)

var transport = &http.Transport{
	DialContext:         (&net.Dialer{Timeout: 5 * time.Second}).DialContext,
	TLSHandshakeTimeout: 5 * time.Second,
	MaxIdleConnsPerHost: 4,
}

// [config] api_timeout_secs (default 15)
func apiTimeoutFor(cfg *config.Config) time.Duration {
	return time.Duration(cfg.APITimeoutSecsEffective()) *
		time.Second
}

func httpClient(timeout time.Duration) *http.Client {
	return &http.Client{Timeout: timeout, Transport: transport}
}

type Cmd struct {
	Cmd  string          `json:"cmd"`
	Args json.RawMessage `json:"args"`
	// Origin tags who sent it: "" / "local" (local protocol),
	// "remote" (oz's /remote/ page via api), "mcp" (agent via
	// api command key -- gated, docs/mcp-dialogues.md),
	// "local-approved" (held mcp cmd oz approved; never re-gates).
	Origin string `json:"origin"`
	// ID is the api command-channel id; mcp results post back
	// against it. local protocol commands leave it empty.
	ID string `json:"id"`
	// reply, when set, receives the response payload (queue-list
	// etc). local protocol only; api-polled commands leave it nil.
	reply chan map[string]any
}

// la.logia slice 4: the daemon is a structured producer.
// Log puts an entry straight into the sink (holder and
// brain both open it under the process split; the store
// allocates seq in sqlite so the two writers cannot
// collide) and keeps the human-readable file. the old
// stderr echo is gone -- the shell captures daemon stderr
// to laplaya-daemon-stderr.log, so every line used to land
// twice and diagnostics needed twin dedupe. stderr now
// carries only what bypasses Log (panics, early boot).
var sinkMu sync.Mutex
var sinkStore *logia.Store
var sinkCacheDir string

func sink(cfg *config.Config, bootID string) *logia.Store {
	sinkMu.Lock()
	defer sinkMu.Unlock()
	if sinkStore != nil && sinkCacheDir == cfg.CacheDir {
		sinkStore.SetBootID(bootID)
		return sinkStore
	}
	st, err := logia.Open(cfg.CacheDir, bootID)
	if err != nil {
		return nil
	}
	sinkStore, sinkCacheDir = st, cfg.CacheDir
	// shell spool ingest on sink open, not only on a
	// diagnostics poll: the native-crash trap appends
	// its fatal entry to the spool synchronously
	// before dying, and the crash banner reads the
	// store -- without this the entry sat in the
	// spool until someone polled diagnostics.
	// dedupe by producer hash makes re-ingest free.
	st.IngestSpoolFile(filepath.Join(cfg.CacheDir,
		"logia", "spool-shell.jsonl"))
	return st
}

func Log(cfg *config.Config, msg string) {
	line := fmt.Sprintf("[%s] %s\n", time.Now().UTC().Format("2006-01-02T15:04:05.000Z"), msg)
	if f, err := os.OpenFile(filepath.Join(cfg.CacheDir, "laplaya-daemon.log"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
		f.WriteString(line)
		f.Close()
	}
	if st := sink(cfg, ""); st != nil {
		kind := "daemon"
		level := logia.InferLevel(msg)
		if strings.HasPrefix(msg, "PANIC") {
			// a panic line is fatal, never info:
			// InferLevel's word list has no "panic",
			// so trap lines landed info and neither
			// error routing nor the banner saw them
			kind, level = "daemon.panic", "fatal"
		} else if level == "debug" {
			kind = "progress"
		}
		st.Put(logia.Entry{
			Level: level, Kind: kind,
			Message: msg,
			Source: logia.Source{Component: "daemon",
				PID: os.Getpid()},
		})
	}
}

// LogPanic is the daemon trap entry (la.logia error
// trapping): one structured entry, kind daemon.panic,
// fields where/panic/stack, plus the human text line.
// the sink append is synchronous, so the entry is on
// disk before the caller exits -- no silent death.
// level fatal when the process dies (guard, main
// loop), error when the boundary recovers and the
// daemon lives (cast, local protocol handler).
func LogPanic(cfg *config.Config, where, level string,
	r any, stack []byte) {
	msg := fmt.Sprintf("PANIC in %s: %v\n%s",
		where, r, stack)
	line := fmt.Sprintf("[%s] %s\n",
		time.Now().UTC().Format(
			"2006-01-02T15:04:05.000Z"), msg)
	if f, err := os.OpenFile(filepath.Join(cfg.CacheDir,
		"laplaya-daemon.log"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY,
		0o644); err == nil {
		f.WriteString(line)
		f.Close()
	}
	if st := sink(cfg, ""); st != nil {
		st.Put(logia.Entry{
			Level: level, Kind: "daemon.panic",
			Message: msg,
			Fields: map[string]any{
				"where": where,
				"panic": fmt.Sprint(r),
				"stack": string(stack),
			},
			Source: logia.Source{Component: "daemon",
				PID: os.Getpid()},
		})
	}
}

// API: path written /api/player/...; cfg.API is resolved root.
// exact url in errors, never silent unreachable (oz dec 13).
func API(cfg *config.Config, method, path string, body any) (int, map[string]any, error) {
	return apiCall(cfg, apiTimeoutFor(cfg), method, path, body)
}

var tokenRe = regexp.MustCompile(`oztoken=[^&\s"]+`)

func redact(s string) string { return tokenRe.ReplaceAllString(s, "oztoken=<redacted>") }

// publicAPIRead: GET surfaces the player api serves without
// auth (same standing as /playlist, oz dec 7). suffix is the
// path after /api/player, query included.
func publicAPIRead(method, suffix string) bool {
	if method != "GET" {
		return false
	}
	p := suffix
	if i := strings.IndexByte(p, '?'); i >= 0 {
		p = p[:i]
	}
	// playlist/playlists are identity content
	// (oz jan 1 2027): not shown or loaded
	// until the device is paired, so no
	// unauthenticated fallback for them.
	// now/radio are the public station.
	switch p {
	case "/now", "/radio.json":
		return true
	}
	return false
}

func apiCall(cfg *config.Config, timeout time.Duration, method, path string, body any) (int, map[string]any, error) {
	suffix := strings.TrimPrefix(path, "/api/player")
	u := cfg.API + suffix
	var payload []byte
	if body != nil {
		payload, _ = json.Marshal(body)
	}
	bearer := ""
	if cfg.Bearer != nil {
		tok, err := cfg.Bearer()
		if err != nil {
			// public station reads (now/radio)
			// survive unpaired; identity surfaces
			// (playlist loads incl. sys:dl:, saves,
			// command, now/play posts) fail named
			// so the pair affordance is the path,
			// not a silent unauthenticated load
			// (oz jan 1 identity gate).
			if !publicAPIRead(method, suffix) {
				return 0, nil, fmt.Errorf("%s %s: %w", method, redact(u), err)
			}
		} else {
			bearer = tok
		}
	}
	do := func() (*http.Response, error) {
		var rdr io.Reader
		if payload != nil {
			rdr = bytes.NewReader(payload)
		}
		req, err := http.NewRequest(method, u, rdr)
		if err != nil {
			return nil, err
		}
		if payload != nil {
			req.Header.Set("Content-Type", "application/json")
		}
		if bearer != "" {
			req.Header.Set("Authorization", "Bearer "+bearer)
		}
		return httpClient(timeout).Do(req)
	}
	resp, err := do()
	if err != nil {
		if _, ok := err.(*url.Error); !ok {
			return 0, nil, fmt.Errorf("%s %s: %w", method, redact(u), err)
		}
	}
	// one transient 401 must not kill a good device token:
	// the player introspects per poll, and an auth-module
	// eviction/reload blip on the host answers a single
	// poll 401 (oz jan 2 2027: accepted ~4m40, rejected
	// once, re-pair toast, refresh rotated every 5m).
	// GETs retry with the same bearer before the token
	// is invalidated or auth state flips; only a 401
	// sustained across the whole retry window (~6s) is
	// definitive. one 300ms retry absorbed the 06:43
	// blip but not 06:48 (oz jan 2 2027) -- the eviction
	// thrash outlasts a single quick retry. POSTs never
	// retry (not idempotent by contract here).
	if bearer != "" && method == "GET" {
		for _, delay := range []time.Duration{
			300 * time.Millisecond,
			1500 * time.Millisecond,
			4 * time.Second,
		} {
			if err != nil || resp.StatusCode != 401 {
				break
			}
			_, _ = io.Copy(io.Discard,
				io.LimitReader(resp.Body, 64<<10))
			resp.Body.Close()
			time.Sleep(delay)
			resp, err = do()
		}
	}
	if err == nil && resp.StatusCode == 401 && bearer != "" &&
		cfg.BearerInvalidate != nil {
		cfg.BearerInvalidate(bearer)
	}
	if err != nil {
		return 0, nil, fmt.Errorf("%s %s: %s", method, redact(u), redact(err.Error()))
	}
	defer resp.Body.Close()
	var data map[string]any
	_ = json.NewDecoder(io.LimitReader(resp.Body, 4<<20)).Decode(&data)
	return resp.StatusCode, data, nil
}

// HealthCheck: exact url + error surfaced in log/status.
func HealthCheck(cfg *config.Config) error {
	u := cfg.API + "/health"
	resp, err := httpClient(healthTimeout).Get(u)
	if err != nil {
		return fmt.Errorf("api unreachable: GET %s: %w", u, err)
	}
	defer resp.Body.Close()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 64<<10))
	if resp.StatusCode != 200 {
		return fmt.Errorf("api unhealthy: GET %s -> http %d", u, resp.StatusCode)
	}
	Log(cfg, "api health ok: GET "+u+" -> 200")
	return nil
}

func libraryCachePath(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "data-cache.json")
}

// artistRenames: 888hgc is hgc (oz dec 17); ozmos is
// canonical ożmøs (oz dec 18 -- the api split 576+1 across
// the two spellings, desktop showed neither merge nor the
// new tracks). applied at every ingest (library cache/api,
// station advertisement, restore snapshot) so library/
// search/playlists/queue display the canonical name even
// from cached or old api data; legacy sys: ids and the old
// search terms resolve as aliases (queue.go,
// player.FilterLibrary fold).
var artistRenames = map[string]string{
	"888hgc": "hgc",
	"ozmos":  "ożmøs",
}

func renameArtist(name string) string {
	if renamed, ok := artistRenames[strings.ToLower(
		strings.TrimSpace(name))]; ok {
		return renamed
	}
	return name
}

func normalizeTrackArtist(t player.Track) player.Track {
	t.Artist = renameArtist(t.Artist)
	return t
}

func parseLibrary(b []byte) []player.Track {
	var tracks []player.Track
	_ = json.Unmarshal(b, &tracks)
	for i := range tracks {
		tracks[i] = normalizeTrackArtist(tracks[i])
	}
	return tracks
}

// LoadCachedLibrary: local cache only, never network. stale=true
// when missing or older than cache_hours (caller syncs async).
func LoadCachedLibrary(cfg *config.Config) (tracks []player.Track, stale bool) {
	cache := libraryCachePath(cfg)
	fi, err := os.Stat(cache)
	if err != nil || time.Since(fi.ModTime()) >= time.Duration(cfg.CacheHours)*time.Hour {
		stale = true
	}
	b, err := os.ReadFile(cache)
	if err != nil {
		return nil, true
	}
	return parseLibrary(b), stale
}

// FetchLibrary: bounded network sync, atomic cache write.
func FetchLibrary(cfg *config.Config) ([]player.Track, error) {
	u := cfg.Base + "/data.json"
	resp, err := httpClient(libraryTimeout).Get(u)
	if err != nil {
		return nil, fmt.Errorf("GET %s: %w", u, err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 {
		return nil, fmt.Errorf("GET %s -> http %d", u, resp.StatusCode)
	}
	b, err := io.ReadAll(io.LimitReader(resp.Body, 64<<20))
	if err != nil {
		return nil, fmt.Errorf("GET %s: %w", u, err)
	}
	tracks := parseLibrary(b)
	if len(tracks) == 0 {
		return nil, fmt.Errorf("GET %s: no tracks parsed (%d bytes)", u, len(b))
	}
	_ = writeFileAtomic(libraryCachePath(cfg), b)
	return tracks, nil
}

// LoadLibrary: sync form for driver/tui one-shot verbs only.
// daemon startup must use LoadCachedLibrary + async FetchLibrary.
func LoadLibrary(cfg *config.Config, force bool) []player.Track {
	tracks, stale := LoadCachedLibrary(cfg)
	if force || stale {
		if fresh, err := FetchLibrary(cfg); err != nil {
			Log(cfg, "library sync failed: "+err.Error())
		} else {
			return fresh
		}
	}
	return tracks
}

type pendingTrack struct {
	id   string
	mode string // play-track | queue
	next bool
}

type state struct {
	queue      []player.Track
	index      int
	playing    bool
	stopped    bool // explicit stop / queue ended; paused track is sticky, never cleared by heartbeat/library/poll
	volume     float64
	muted      bool
	shuffle    bool
	repeat     string
	position   float64
	duration   float64
	listened   float64
	counted    bool
	startedAt  string
	library    map[string]player.Track
	xfadeOn    bool
	xfadeSecs  float64
	activeDeck int
	fadeOut    int
	fadeStart  time.Time
	fading     bool
	apiError   string
	// startup/responsiveness observability, surfaced in status
	phase            string // starting | running
	health           string // pending | ok | error
	audioError       string
	libraryLoading   bool
	librarySyncedAt  time.Time
	loading          bool // stream open in flight (first frame)
	loadGen          int
	buffering        bool // active deck waiting on network
	bufferedSecs     float64
	streamKind       string // http | cache | local
	pendingSeek      float64
	hasPendingSeek   bool
	deckErrLogged    bool
	heartbeatPending bool
	pending          *pendingTrack
	queueName        string
	message          string // last user-facing feedback (next at end, queue loaded…)
	messageAt        string
	startupMS        int64
	bootID           string // per-process epoch; seq/version reset on restart
	statusSeq        int64  // monotonic per status write
	queueVersion     int64  // bumps when queue signature changes
	queueSig         string // ids+index+name signature
	bootReason       string // why this boot (env, spawner-named)
	bootStartedAt    time.Time
	exitReason       string // set by shutdown verb / signal
	authState        string // none | unknown | ok | expired (401)
	lastPublished    string // status transition signature, log on change
	// mcp dialogues/approvals (dialogue.go): pending cards
	// oldest-first + in-memory audit tail (jsonl on disk is
	// the durable copy, loaded at boot).
	pendingDialogues []*pendingDialogue
	hubActions       []*hubAction // approved lifecycle actions awaiting wpf
	// pending-card persistence (cards_persist.go): content
	// hash of last write, boot restore set + reconcile
	// window bookkeeping.
	cardsHash        string
	cardsRestoredAt  time.Time
	cardsRestoredIDs map[string]bool
	cardsSeen        map[string]bool
	cardsFileStamp   time.Time
	cardsFileSize    int64
	// cardsDormant: candidate brain booted beside the
	// routing predecessor -- no card expiry/persist
	// until the holder activates it at routing flip
	// (__holder-activate), else both generations could
	// expire/execute the same card. self-activates
	// after cardsDormantMax if the verb never lands.
	cardsDormant      bool
	cardsDormantSince time.Time
	views             []*agentView // agent-presented panels, first-presented order
	auditTail         []map[string]any
	dialogueSeq       int  // generated card ids when api id absent
	busConnected      bool // card bus surface registered (bus.go)
	// holder/brain seam readout (holder.go), set only when
	// [hub] holder_enabled; zero = pre-holder daemon.
	// holderRole "" = both roles in-process (slice 2);
	// "brain" = process-split brain child (slice 3).
	holderGeneration   int64
	holderConfigHash   string
	holderRole         string
	holderProcessSplit bool
	// station announcer contract (station.go): mode
	// stream|direct ("" = direct, pre-station state), last
	// radio.json advertisement, poll/intent single-flight.
	mode            string
	station         *stationState
	stationPolling  bool
	stationSending  bool
	stationPolledAt time.Time
	stationAudio    bool // radio.mp3 deck is the local sound
	// castState: last la.cast outcome readout (cast.go);
	// zero Label = no cast command yet this boot.
	castState cast.State
	// restoreBootSync: first station advertisement after a
	// snapshot restore must not rebuild the exact restored
	// queue/index (oz dec 17 14:04 restart rebuilt queue +
	// changed song). consumed by syncStationQueue.
	restoreBootSync bool
	stationRetryAt  time.Time
}

func (st *state) current() *player.Track {
	if st.index >= 0 && st.index < len(st.queue) {
		return &st.queue[st.index]
	}
	return nil
}

// writeFileAtomic: tmp + rename, rename retried (windows: rename
// over a file the wpf poller has open fails sharing-violation).
// NEVER truncate-in-place as fallback: a torn status read parses
// as null in the client, which then fell through to a stale
// status file in another candidate dir and the bar flickered
// between the paused track and "nothing playing" (oz dec 13).
func writeFileAtomic(path string, b []byte) error {
	tmp := path + ".tmp"
	if err := os.WriteFile(tmp, b, 0o644); err != nil {
		return err
	}
	var err error
	for i := 0; i < 10; i++ {
		if err = os.Rename(tmp, path); err == nil {
			return nil
		}
		time.Sleep(15 * time.Millisecond)
	}
	return err
}

var lastStatusWriteErrLog time.Time

// queueVersion bumps exactly when queue contents change
// (name+track ids+durations; NOT index -- current-track
// moves travel in status.index, and bumping here made the
// wpf queue viewer rebuild/blank its whole list on every
// track change, oz dec 14). duration rides the signature
// (oz dec 21 2026 queue runtimes): a duration learned
// late (stream open, station advertisement, sort enrich)
// is a contents change the row must repaint for; unknown
// ("?") and real 0 stay distinct. stable across polls.
func queueVersion(st *state) int64 {
	sig := st.queueName
	for _, tr := range st.queue {
		sig += "|" + tr.ID + "@"
		if tr.DurationMS != nil {
			sig += fmt.Sprintf("%v", *tr.DurationMS)
		} else {
			sig += "?"
		}
	}
	if sig != st.queueSig {
		st.queueSig = sig
		st.queueVersion++
	}
	return st.queueVersion
}

// statusSnapshot builds the status map shared by the status
// file and the protocol `status` verb. the verb is the
// canonical read path (oz dec 14 flicker, round 3): a retired
// ps1 daemon was still running beside the go daemon, writing
// the same laplaya-status.json empty ~1/s and polling the api
// with a dead token every 2s. file polls alternated between
// two writers; socket polls can only ever reach the daemon
// holding the control port. the file stays as a fallback /
// driver surface, single canonical path cache_dir.
func statusSnapshot(cfg *config.Config, st *state) map[string]any {
	t := st.current()
	title, artist, id := "", "", ""
	if t != nil {
		title, artist, id = t.Title, t.Artist, t.ID
	}
	// stream mode (station.go): now-playing display mirrors the
	// station's advertised current -- it flips only on the
	// switch-complete advertisement, never on a local skip.
	mode := st.mode
	if mode != "stream" && mode != "cast" {
		mode = "direct"
	}
	position, duration, isPlaying := st.position, st.duration, st.playing
	if mode == "stream" && st.station != nil && st.station.Current != nil {
		cur := st.station.Current
		title, artist, id = cur.Title, cur.Artist, cur.ID
		position, duration = cur.Position, cur.Duration
		isPlaying = cur.IsPlaying ||
			st.station.Phase == "announcing" ||
			st.station.Phase == "crossfading"
	}
	// explicit playback state so clients can tell a sticky paused
	// track from stopped/empty instead of guessing from title.
	playState := "empty"
	switch {
	case mode == "stream" && title != "" && isPlaying:
		playState = "playing"
	case mode == "stream" && title != "":
		playState = "paused"
	case mode == "stream":
		playState = "empty"
	case t != nil && st.playing:
		playState = "playing"
	case t != nil && st.stopped:
		playState = "stopped"
	case t != nil:
		playState = "paused"
	}
	// versioned queue snapshot (oz dec 14 queue flicker):
	// clients gate on queue_version/status_seq instead of
	// trusting whichever status file a poll happened to read.
	if st.bootID == "" {
		st.bootID = fmt.Sprintf("%d-%d", time.Now().UnixMilli(), os.Getpid())
	}
	st.queueVersion = queueVersion(st)
	q := []map[string]any{}
	for i, tr := range st.queue {
		if i >= 1000 {
			break
		}
		q = append(q, queueEntry(tr))
	}
	status := map[string]any{
		"ok": true, "daemon": true, "engine": "go",
		"title": title, "artist": artist, "track_id": id,
		"is_playing": isPlaying, "state": playState, "stale": false,
		"position": math.Round(position*10) / 10,
		"duration": math.Round(duration*10) / 10,
		// station announcer contract (station.go): mode always,
		// station advertisement when polled (phase/label/current/
		// next) so wpf renders announcing/crossfading honestly.
		"mode": mode, "station": stationSnapshot(st),
		"volume": st.volume, "muted": st.muted,
		"shuffle": st.shuffle, "repeat": st.repeat,
		"queue_position": st.index + 1, "queue_total": len(st.queue),
		"queue": q, "index": st.index,
		"queue_name": st.queueName, "queue_version": st.queueVersion,
		"status_seq": st.statusSeq, "boot_id": st.bootID,
		"pid": os.Getpid(), "boot_reason": st.bootReason,
		// supervisor cutover: the supervisor reads its
		// own adoption facts from here -- a daemon
		// reporting shell_watchdog_enabled=true (or not
		// reporting it, pre-cutover build) is replaced
		// once by a supervisor-spawned daemon.
		"supervisor_enabled":     cfg.SupervisorEnabledEffective(),
		"shell_watchdog_enabled": cfg.ShellWatchdogEffective(),
		"started_at":             st.bootStartedAt.UTC().Format("2006-01-02T15:04:05.000Z"),
		"uptime_secs":            int64(time.Since(st.bootStartedAt).Seconds()),
		"message":                st.message, "message_at": st.messageAt,
		"api_base": cfg.API, "api_error": st.apiError,
		"auth_state": authStateOf(cfg, st),
		"phase":      st.phase, "health": st.health,
		"audio_error": st.audioError, "has_token": cfg.Token != "",
		"library_tracks": len(st.library), "library_loading": st.libraryLoading,
		"library_synced_at": func() string {
			if st.librarySyncedAt.IsZero() {
				return ""
			}
			return st.librarySyncedAt.UTC().Format(
				"2006-01-02T15:04:05.000Z")
		}(),
		"loading": st.loading, "startup_ms": st.startupMS,
		// streaming: buffering = playing but waiting on network
		// (initial buffer, underrun, seek restart); position
		// freezes meanwhile. stream_kind http|cache|local.
		"buffering":     st.loading || (st.playing && st.buffering),
		"buffered_secs": math.Round(st.bufferedSecs*10) / 10,
		"stream_kind":   st.streamKind,
		// bounded audio cache (audiocache.go): stats +
		// current track cache state for the bar label
		// (text, not color alone).
		"audio_cache": audioCacheStatusOf(cfg, st),
		// mcp gate readout (docs/mcp-dialogues.md): pending
		// cards full-schema oldest-first for wpf to render,
		// last 20 audit entries for the live log window.
		"pending_dialogues": pendingSnapshot(st),
		"card_bus": map[string]any{
			"enabled":   cfg.ApprovalBusURLEffective() != "",
			"connected": st.busConnected,
			"url":       cfg.ApprovalBusURLEffective(),
		},
		"hub_actions": hubActionsSnapshot(st),
		// la.cast readout (cast.go): tv name + label
		// (idle/youtube/<channel>/paused/unreachable),
		// last outcome/error. bar chip renders label.
		"cast":       castSnapshot(cfg, st),
		"views":      viewsSnapshot(st),
		"audit_tail": auditSnapshot(st, 20),
		"updated_at": time.Now().UTC().Format("2006-01-02T15:04:05.000Z"),
	}
	if st.holderConfigHash != "" {
		// holder/brain readout (holder.go), present only
		// when the seam actually built this boot -- absent
		// by default, and honest if holder_enabled is
		// toggled by reload-config before a restart.
		status["holder"] = holderStatus(cfg, st)
	}
	return status
}

// authStateOf: none (no token) | unknown (token, api not yet
// answered) | ok | expired (401 seen; poll/heartbeat back way
// off until set-token). surfaced so wpf can prompt re-login
// instead of the user reading 401 spam in the log.
func authStateOf(cfg *config.Config, st *state) string {
	if cfg.Bearer == nil && cfg.Token == "" {
		return "none"
	}
	if st.authState == "" {
		return "unknown"
	}
	return st.authState
}

func audioCacheStatusOf(cfg *config.Config, st *state) map[string]any {
	stats := audioCacheStatsOf(cfg)
	out := map[string]any{
		"enabled": stats.Enabled, "tracks": stats.Tracks,
		"pinned": stats.Pinned, "bytes": stats.Bytes,
		"pinned_bytes":    stats.PinnedBytes,
		"max_bytes":       stats.MaxBytes,
		"track_max_bytes": stats.TrackMax,
		"current":         "",
	}
	if t := st.current(); t != nil && cacheableTrack(*t) {
		if e := audioCacheLookup(cfg, t.AudioURL); e != nil {
			switch {
			case e.Pinned && e.Bytes > 0:
				out["current"] = "pinned"
			case e.Pinned:
				out["current"] = "pin-pending"
			case e.Bytes > 0:
				out["current"] = "cached"
			}
		}
	}
	return out
}

func writeStatus(cfg *config.Config, st *state) {
	st.statusSeq++
	status := statusSnapshot(cfg, st)
	// transition log: one line when what the ui shows actually
	// changes (state/title/queue), never per-second. makes
	// "queue cleared / nothing playing" attributable in the
	// merged log viewer instead of guesswork.
	sig := fmt.Sprintf("%s|%s|%d|%d|%s", status["state"],
		status["title"], len(st.queue), st.index, authStateOf(cfg, st))
	if sig != st.lastPublished {
		if st.lastPublished != "" {
			Log(cfg, fmt.Sprintf("status transition: state=%s title=%q queue=%d index=%d auth=%s loading=%v",
				status["state"], status["title"], len(st.queue),
				st.index, authStateOf(cfg, st), st.loading))
		}
		st.lastPublished = sig
	}
	b, _ := json.Marshal(status)
	path := filepath.Join(cfg.CacheDir, "laplaya-status.json")
	if err := writeFileAtomic(path, b); err != nil &&
		time.Since(lastStatusWriteErrLog) > time.Minute {
		lastStatusWriteErrLog = time.Now()
		Log(cfg, "status write failed (keeping previous status file): "+err.Error())
	}
}

// daemon lock marker: cache_dir/laplaya-daemon.lock names the
// one live status writer (pid/boot/exe). the retired ps1
// daemon checks it and refuses to start beside the go daemon
// (oz dec 14: it ran for hours writing empty status + 401
// spam into the same files). stale locks are overwritten --
// the control port bind above is the real single-instance
// guarantee for go daemons.
func daemonLockPath(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "laplaya-daemon.lock")
}

func writeDaemonLock(cfg *config.Config, st *state) {
	exe, _ := os.Executable()
	b, _ := json.Marshal(map[string]any{
		"pid": os.Getpid(), "boot_id": st.bootID, "exe": exe,
		"engine":     "go",
		"started_at": st.bootStartedAt.UTC().Format("2006-01-02T15:04:05.000Z"),
	})
	if err := writeFileAtomic(daemonLockPath(cfg), b); err != nil {
		Log(cfg, "daemon lock write failed: "+err.Error())
	}
}

func removeDaemonLock(cfg *config.Config, st *state) {
	b, err := os.ReadFile(daemonLockPath(cfg))
	if err != nil {
		return
	}
	var lock map[string]any
	if json.Unmarshal(b, &lock) == nil && lock["boot_id"] == st.bootID {
		_ = os.Remove(daemonLockPath(cfg))
	}
}

// ServeLocal: json-lines local protocol, one request per line,
// one response. read deadline + bounded enqueue: a wedged main
// loop answers {"ok":false,"error":"busy"} instead of hanging
// the client (wpf/driver read deadline is 800ms).
func ServeLocal(cfg *config.Config, ln net.Listener, cmds chan<- Cmd) {
	for {
		conn, err := ln.Accept()
		if err != nil {
			return
		}
		go func(conn net.Conn) {
			defer func() {
				if r := recover(); r != nil {
					// entry first (stderr twin
					// tailing is retired; a
					// stderr-only panic was
					// silent in the sink),
					// stderr kept as fallback
					LogPanic(cfg,
						"local-protocol-handler",
						"error", r, debug.Stack())
					fmt.Fprintf(os.Stderr, "PANIC in local protocol handler: %v\n%s", r, debug.Stack())
				}
			}()
			defer conn.Close()
			_ = conn.SetReadDeadline(time.Now().Add(5 * time.Second))
			line, _ := bufio.NewReader(conn).ReadString('\n')
			var c Cmd
			if json.Unmarshal([]byte(line), &c) != nil || c.Cmd == "" {
				conn.Write([]byte("{\"ok\":false,\"error\":\"bad request\"}\n"))
				return
			}
			c.reply = make(chan map[string]any, 1)
			select {
			case cmds <- c:
			case <-time.After(enqueueTimeout):
				conn.Write([]byte("{\"ok\":false,\"error\":\"busy\"}\n"))
				return
			}
			select {
			case resp := <-c.reply:
				if resp == nil {
					resp = map[string]any{"ok": true}
				}
				b, _ := json.Marshal(resp)
				conn.Write(append(b, '\n'))
			case <-time.After(enqueueTimeout):
				conn.Write([]byte("{\"ok\":true}\n"))
			}
		}(conn)
	}
}

// pollDelay: exponential backoff on poll failure (network error,
// 401 token invalid, 5xx), capped. success resets to base.
func pollDelay(base time.Duration, failures int) time.Duration {
	if failures <= 0 {
		return base
	}
	d := base << min(failures, 5)
	if d > 60*time.Second {
		d = 60 * time.Second
	}
	if d < base {
		d = base
	}
	return d
}

type event struct {
	kind       string // health | library | heartbeat | playcount | media | mixer
	err        error
	status     int
	dur        time.Duration
	tracks     []player.Track
	gen        int
	index      int
	deck       int
	stream     *audio.Stream
	durSecs    float64
	streamKind string
	startSecs  float64
	wasPlaying bool
	mixer      *audio.Mixer
	title      string
	ids        []string       // playlist track ids
	bus        map[string]any // card bus event (bus.go)
	castCmd    string         // la.cast verb (cast.go)
	castRes    *cast.Result   // la.cast outcome
	station    map[string]any // radio.json advertisement (station.go)
	shuffle    bool
	play       bool
	append     bool   // playlist-load: queue instead of replace
	next       bool   // append right after current track
	sortSpec   string // playlist-load sort (oz dec 17)
}

type runtime struct {
	cfg           *config.Config
	st            *state
	boot          *bootRecord
	lastBootTouch time.Time
	mixer         *audio.Mixer
	cmds          chan Cmd
	events        chan event
	done          chan struct{}
	snap          atomic.Pointer[config.Config]
	t0            time.Time
	// resultPoster, when set, replaces the async api result
	// post (tests capture answers without a server).
	resultPoster func(result map[string]any)
	// phonePoster, when set, replaces the async relay
	// live/resolved post (tests capture card posts; the
	// shared testRuntime installs a no-op so no test ever
	// rings the real relay).
	phonePoster func(path string, body map[string]any)
	// bus: card bus surface+executor client (bus.go), nil
	// when [approval] bus_url empty (build-91).
	bus *busClient
	// approval history ledger cache/sync (history.go)
	history historyStore
	// busPoster, when set, replaces async bus posts (tests).
	busPoster func(path string, body map[string]any)
	// playback snapshot debounce (restore.go): signature,
	// position and time of the last snapshot write, plus
	// write-error log throttle.
	restoreSig    string
	restorePos    float64
	restoreAt     time.Time
	restoreErrLog time.Time
	// holder: holder/brain seam (holder.go), nil unless
	// [hub] holder_enabled. nil = pre-holder behavior.
	holder *holderSeam
	// shell watchdog supervision state (watchdog.go).
	watchdog shellWatchdog
	// stationPoster/stationFetcher, when set, replace the
	// radio/queue POST + radio.json GET (tests capture intents
	// without a server; station.go).
	stationPoster  func(body map[string]any) (int, map[string]any, error)
	stationFetcher func() (int, map[string]any, error)
	// castSvc: la.cast service (cast.go), lazy on first
	// cast verb so boot never touches the lan for it.
	castSvc *cast.Service
}

func (rt *runtime) publishSnap() {
	c := *rt.cfg
	rt.snap.Store(&c)
}

func (rt *runtime) elapsed() time.Duration { return time.Since(rt.t0).Round(time.Millisecond) }

func (rt *runtime) requestHealth() {
	cfg := rt.snap.Load()
	rt.guard("health", func() {
		start := time.Now()
		err := HealthCheck(cfg)
		rt.events <- event{kind: "health", err: err, dur: time.Since(start)}
	})
}

// libraryRefreshDue: auto stale check predicate (oz dec 18).
func libraryRefreshDue(mins int, loading bool,
	syncedAt, now time.Time) bool {
	// never synced this boot (fresh cache at startup) is
	// due, not exempt: exempting zero meant the daemon
	// library drifted behind the shell's forever and new
	// ingests played as "unknown track" (oz dec 18).
	// a failed sync still stamps syncedAt, so no spam.
	return mins > 0 && !loading &&
		(syncedAt.IsZero() ||
			now.Sub(syncedAt) >=
				time.Duration(mins)*time.Minute)
}

func (rt *runtime) requestLibrary() {
	if rt.st.libraryLoading {
		return
	}
	rt.st.libraryLoading = true
	cfg := rt.snap.Load()
	rt.guard("library", func() {
		start := time.Now()
		tracks, err := FetchLibrary(cfg)
		rt.events <- event{kind: "library", tracks: tracks, err: err, dur: time.Since(start)}
	})
}

// requestHeartbeat: single-flight async; a slow api can never
// stall the loop or stack up heartbeats.
func (rt *runtime) requestHeartbeat() {
	st, cfg := rt.st, rt.cfg
	if rt.streamMode() {
		return // station owns /now in stream mode (station.go)
	}
	t := st.current()
	if t == nil || st.heartbeatPending ||
		st.authState == "expired" {
		return // 401: quiet until re-login (set-token)
	}
	st.heartbeatPending = true
	snap := rt.snap.Load()
	body := map[string]any{
		"track_id": t.ID, "title": t.Title, "artist": t.Artist,
		"is_playing":   st.playing,
		"position":     math.Round(st.position*10) / 10,
		"duration":     math.Round(st.duration*10) / 10,
		"started_at":   st.startedAt,
		"sid":          cfg.SessionID,
		"device_class": cfg.SessionClass, "label": cfg.SessionLabel,
		"queue_position": st.index + 1, "queue_total": len(st.queue),
		"shuffle": st.shuffle, "repeat": st.repeat,
	}
	// next_track_id (dec 17 2026): what a skip/crossfade will
	// take, so the station can pre-generate the dj announce and
	// resolve action:"next" intents. repeat-one announces
	// nothing; shuffle's next is a coin flip, so omit it rather
	// than advertise a track the crossfade won't take.
	if st.repeat != "one" && !st.shuffle && st.index >= 0 {
		n := -1
		if st.index+1 < len(st.queue) {
			n = st.index + 1
		} else if st.repeat == "all" && len(st.queue) > 1 {
			n = 0
		}
		if n >= 0 && st.queue[n].ID != t.ID {
			body["next_track_id"] = st.queue[n].ID
			body["next_title"] = st.queue[n].Title
			body["next_artist"] = st.queue[n].Artist
		}
	}
	rt.guard("heartbeat", func() {
		status, _, err := apiCall(snap, apiTimeoutFor(snap), "POST", "/api/player/now", body)
		rt.events <- event{kind: "heartbeat", status: status, err: err}
	})
}

func (rt *runtime) requestPlayCount(t *player.Track) {
	cfg, snap := rt.cfg, rt.snap.Load()
	body := map[string]any{
		"track_id": t.ID, "listened_seconds": int(rt.st.listened),
		"sid": cfg.SessionID,
	}
	title := t.Title
	rt.guard("playcount", func() {
		status, _, err := apiCall(snap, apiTimeoutFor(snap), "POST", "/api/player/play", body)
		rt.events <- event{kind: "playcount", status: status, err: err, title: title}
	})
}

// pollLoop: api command poll target=desktop. own goroutine,
// bounded api timeout, backoff on failure/401 (invalid token
// used to retry+log every poll_ms forever).
// auth401Backoff: a 401 will not fix itself -- the token is
// dead until the user re-logs in. poll at most this often
// while the same token keeps 401ing (oz dec 14: a retired
// daemon spammed command poll 401 every 2s for hours; the go
// daemon must never do that even with an expired token).
// set-token changes the token and polling resumes at once.
const auth401Backoff = 5 * time.Minute

func (rt *runtime) pollLoop() {
	failures := 0
	authFailed := false
	for {
		cfg := rt.snap.Load()
		delay := time.Duration(cfg.PollMS) * time.Millisecond
		q := url.Values{
			"sid":   {cfg.SessionID},
			"class": {cfg.SessionClass}, "label": {cfg.SessionLabel},
		}
		status, data, err := API(cfg, "GET", "/api/player/command?"+q.Encode(), nil)
		switch {
		case err != nil:
			failures++
			// bearer mint failure (unpaired / missing scopes /
			// revoked) is auth state, named -- not a generic
			// poll failure and not "token expired".
			if strings.Contains(err.Error(), "device ") ||
				strings.Contains(err.Error(), "refresh ") ||
				strings.Contains(err.Error(), "checkin ") ||
				strings.Contains(err.Error(), "not paired") {
				authFailed = true
				select {
				case rt.events <- event{kind: "auth", status: 401, err: err}:
				case <-rt.done:
					return
				}
			} else if authFailed {
				// bearer minted and the request left the
				// machine: auth is fixed, the failure is
				// downstream. clear the stale auth label
				// instead of leaving "missing scopes" on
				// the appbar until a poll fully succeeds.
				authFailed = false
				select {
				case rt.events <- event{kind: "auth", status: 200}:
				case <-rt.done:
					return
				}
			}
			apiFailures.fail(cfg, "command poll",
				fmt.Sprintf("command poll failed (%d in a row, backing off): %v", failures, err))
		case status == 401:
			failures++
			authFailed = true
			select {
			case rt.events <- event{kind: "auth", status: 401}:
			case <-rt.done:
				return
			}
			apiFailures.fail(cfg, "command poll",
				fmt.Sprintf("command poll 401 GET %s/command: device token rejected -- re-pair casu-deck in options (auth); polling backs off", cfg.API))
		case status >= 500:
			failures++
			if authFailed {
				// mint succeeded, api is sick: same stale
				// auth-label clear as the network branch.
				authFailed = false
				select {
				case rt.events <- event{kind: "auth", status: 200}:
				case <-rt.done:
					return
				}
			}
			apiFailures.fail(cfg, "command poll",
				fmt.Sprintf("command poll %d GET %s/command (backing off, %d in a row)", status, cfg.API, failures))
		default:
			failures = 0
			if authFailed {
				authFailed = false
				select {
				case rt.events <- event{kind: "auth", status: 200}:
				case <-rt.done:
					return
				}
			}
			apiFailures.ok(cfg, "command poll")
			if arr, ok := data["cmds"].([]any); ok {
				for _, item := range arr {
					if m, ok := item.(map[string]any); ok {
						args, _ := json.Marshal(m["args"])
						if name, ok := m["cmd"].(string); ok {
							origin, _ := m["origin"].(string)
							id, _ := m["id"].(string)
							select {
							case rt.cmds <- Cmd{Cmd: name, Args: args,
								Origin: origin, ID: id}:
							case <-rt.done:
								return
							}
						}
					}
				}
			}
		}
		delay = pollDelay(delay, failures)
		if authFailed && delay < 20*time.Second {
			// pairing/scope fix lands within ~20s, no
			// restart or set-token needed; the provider
			// error cache (invalidated by state-file
			// change) bounds IdP load meanwhile.
			delay = 20 * time.Second
		}
		deadline := time.Now().Add(delay)
		for {
			wait := time.Until(deadline)
			if wait <= 0 {
				break
			}
			select {
			case <-time.After(wait):
			case <-rt.done:
				return
			}
			rt.touchBootRecord()
		}
	}
}

func Run(cfg *config.Config) (code int) {
	t0 := time.Now()
	for _, w := range cfg.Warnings {
		Log(cfg, w)
	}
	// holder process split (slice 3, default off): this
	// process becomes the holder -- owns listener/lock,
	// spawns the brain child, forwards. A brain child
	// never re-enters here (no nested holder). If the
	// holder fails before serving (brain spawn/health),
	// it has released listener+lock and the inline daemon
	// below is the restart-shaped fallback; once it has
	// served, its exit code stands, no inline resurrection
	// beside a brain it may have left routing.
	if cfg.HolderEnabledEffective() &&
		cfg.HolderProcessSplitEffective() && !brainChild() {
		hcode, herr := runHolderProcess(cfg)
		if herr == nil {
			return hcode
		}
		if errors.Is(herr, errHolderNoFallback) {
			return hcode
		}
		Log(cfg, "holder process split failed before serving, "+
			"falling back to inline daemon (restart path): "+
			herr.Error())
	}
	st := &state{index: -1, volume: cfg.VolumeEffective(),
		repeat: "off", xfadeSecs: cfg.CrossfadeSecsEffective(),
		bootID:        fmt.Sprintf("%d-%d", t0.UnixMilli(), os.Getpid()),
		bootStartedAt: t0,
		phase:         "starting", health: "pending", library: map[string]player.Track{}}
	devAuth := newDeviceAuth()
	cfg.Bearer = devAuth.accessToken
	cfg.BearerInvalidate = devAuth.invalidate
	rt := &runtime{cfg: cfg, st: st, cmds: make(chan Cmd, 64),
		events: make(chan event, 64), done: make(chan struct{}), t0: t0}
	defer close(rt.done)
	rt.publishSnap()
	// main-loop panic: log stack + mark exit instead of
	// vanishing (goroutine panics go through rt.guard).
	defer func() {
		if r := recover(); r != nil {
			LogPanic(cfg, "daemon main loop", "fatal", r, debug.Stack())
			rt.recordExit("panic:main-loop")
			code = 2
		}
	}()

	// 1. protocol listens first, status written before any
	// network: clients see a responsive daemon immediately.
	// holder_enabled (default off): the holder owns the
	// listening socket + lock through the internal/holder
	// seams, same binary both roles (holder.go); off = the
	// inline path below, unchanged. A process-split brain
	// child listens on an ephemeral port instead (the
	// holder owns the control port), publishes it via the
	// port file, and builds no holder seam of its own.
	var ln net.Listener
	if brainChild() {
		var err error
		ln, err = net.Listen("tcp", "127.0.0.1:0")
		if err != nil {
			Log(cfg, "brain child listen failed: "+err.Error())
			return 1
		}
		st.holderGeneration = brainGeneration()
		st.holderConfigHash = holder.ConfigHash(cfg)
		st.holderRole = "brain"
		st.holderProcessSplit = true
		if pf := os.Getenv("LAPLAYA_BRAIN_PORT_FILE"); pf != "" {
			port := ln.Addr().(*net.TCPAddr).Port
			b, _ := json.Marshal(map[string]any{
				"port": port, "pid": os.Getpid()})
			if err := writeFileAtomic(pf, b); err != nil {
				Log(cfg, "brain child port file write failed: "+
					err.Error())
				_ = ln.Close()
				return 1
			}
		} else {
			Log(cfg, "brain child: LAPLAYA_BRAIN_PORT_FILE unset, "+
				"holder cannot find this brain")
		}
		Log(cfg, fmt.Sprintf("holder: brain child generation %d listening %s protocol %d state_schema %d config_hash %s",
			st.holderGeneration, ln.Addr(),
			holder.ProtocolVersion,
			holder.StateSchemaVersion, st.holderConfigHash))
	} else if cfg.HolderEnabledEffective() {
		seam, serr := newHolderSeam(rt)
		if serr != nil {
			Log(cfg, "holder seam init failed, refusing to start half-holder: "+serr.Error())
			return 1
		}
		owner, lerr := holder.ListenTCP(
			fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort))
		if lerr != nil {
			recordDuplicateSpawn(cfg, st.bootID, cfg.ControlPort, lerr)
			return 1
		}
		seam.listener = owner
		rt.holder = seam
		st.holderGeneration = seam.coord.Generation()
		st.holderConfigHash = seam.configHash
		ln = owner.Listener()
		Log(cfg, fmt.Sprintf("holder: enabled, both roles in-process, generation %d protocol %d state_schema %d config_hash %s",
			st.holderGeneration, holder.ProtocolVersion,
			holder.StateSchemaVersion, seam.configHash))
	} else {
		var err error
		ln, err = net.Listen("tcp", fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort))
		if err != nil {
			recordDuplicateSpawn(cfg, st.bootID, cfg.ControlPort, err)
			return 1
		}
	}
	defer ln.Close()
	rt.recordBoot()
	rt.loadAuditTail() // mcp audit window survives restarts
	if n, dropped := rt.restoreCards(time.Now()); n > 0 || dropped > 0 {
		Log(cfg, fmt.Sprintf(
			"pending cards restored: %d kept, %d stale dropped (brain generation %d)",
			n, dropped, rt.cardsGeneration()))
	}
	rt.loadHistoryCache()
	go rt.syncHistory() // ledger lookback cache warm
	if brainChild() {
		// holder owns the single-writer lock; a brain
		// writing/removing it would fight the holder and
		// the next generation.
	} else if rt.holder != nil {
		rt.holder.lock = &holder.FileLock{
			Path: daemonLockPath(cfg), Info: holderLockInfo(st)}
		if err := rt.holder.lock.Write(); err != nil {
			Log(cfg, "daemon lock write failed: "+err.Error())
		}
		defer func() { _ = rt.holder.lock.RemoveIfOwned() }()
	} else {
		writeDaemonLock(cfg, st)
		defer removeDaemonLock(cfg, st)
	}
	rt.guard("local-protocol", func() { ServeLocal(cfg, ln, rt.cmds) })
	// ctrl+c / SIGTERM: clean marked exit, not a vanish.
	sigCh := make(chan os.Signal, 1)
	signal.Notify(sigCh, os.Interrupt)
	rt.guard("signal", func() {
		sig := <-sigCh
		select {
		case rt.cmds <- Cmd{Cmd: "shutdown",
			Args: []byte(fmt.Sprintf(`{"reason":"signal:%s"}`, sig))}:
		case <-rt.done:
		}
	})
	if stale, _ := filepath.Glob(filepath.Join(cfg.CacheDir, "laplaya-track-*.mp3")); len(stale) > 0 {
		for _, f := range stale {
			_ = os.Remove(f) // pre-streaming download leftovers
		}
		Log(cfg, "removed pre-streaming track download files")
	}
	// bounded audio cache: drop stale .part, adopt legacy
	// files, evict unpinned over cap (audiocache.go).
	audioCachePrune(cfg)
	writeStatus(cfg, st)
	Log(cfg, fmt.Sprintf("startup: protocol listening %s in %s", ln.Addr(), rt.elapsed()))

	// 2. library from local cache synchronously (disk only),
	// then ALWAYS sync async (oz dec 18: cache_hours=24 +
	// stale=false meant a fresh-enough cache never synced at
	// startup, librarySyncedAt stayed zero so the periodic
	// resync never fired either, and newly ingested tracks
	// -- "the m00n" -- never appeared: 2218 cached vs 2355
	// api). cache-first keeps startup instant/offline-safe;
	// the async sync lands as an event and arms the periodic
	// library_refresh_mins resync.
	cacheStart := time.Now()
	tracks, stale := LoadCachedLibrary(cfg)
	for _, t := range tracks {
		st.library[t.ID] = t
	}
	Log(cfg, fmt.Sprintf("startup: library cache %d tracks in %s (stale=%v), syncing async",
		len(tracks), time.Since(cacheStart).Round(time.Millisecond), stale))
	rt.requestLibrary()

	// 3. health async; failure lands in status api_error.
	rt.requestHealth()

	// 4. audio device async behind a headless placeholder: a
	// hung/slow device can never wedge startup or the loop.
	eqState := eq.Default()
	if j := cfg.IniValue("audio", "eq_json"); j != "" {
		_ = json.Unmarshal([]byte(j), &eqState)
	}
	rt.mixer = audio.NewHeadless(eqState)
	rt.guard("mixer", func() {
		start := time.Now()
		m, err := audio.New(eqState)
		rt.events <- event{kind: "mixer", mixer: m, err: err, dur: time.Since(start)}
	})
	st.xfadeOn = cfg.CrossfadeOn
	st.xfadeSecs = cfg.CrossfadeSecsEffective()

	// player mode (station.go): [player] mode persisted by
	// station-mode verb; stream boots as station controller --
	// restore still loads the local queue, but nothing resumes
	// locally and the first radio.json poll goes out at once.
	if cfg.IniValue("player", "mode") == "cast" {
		st.mode = "cast"
	} else if cfg.IniValue("player", "mode") == "stream" {
		st.mode = "stream"
	} else {
		st.mode = "direct"
	}

	// 4b. restore last playback state (restore.go): after
	// library cache + mixer exist, before poll commands can
	// race it. playing music resumes where it left off.
	rt.restorePlayback()
	if rt.streamMode() {
		Log(cfg, "stream mode at boot: playing radio.mp3, station controller")
		rt.requestStation()
		rt.startStationAudio()
	}

	// 5. command poll goroutine (backoff inside).
	rt.guard("poll", rt.pollLoop)

	// 5b. shell watchdog: relaunch a crashed/hung wpf
	// shell (no tray) while the daemon lives. clean
	// shell exit writes state=exiting and is never
	// resurrected. [hub] shell_watchdog=false disables.
	rt.guard("shell-watchdog", rt.shellWatchdogLoop)

	// 6. card bus surface+executor when bus_url set (bus.go);
	// empty = build-91, no goroutine, no behavior change.
	rt.startBus()

	st.phase = "running"
	st.startupMS = time.Since(t0).Milliseconds()
	writeStatus(cfg, st)
	Log(cfg, fmt.Sprintf("daemon up in %s: desktop session, go engine, api %s (health/library/audio finishing async)",
		rt.elapsed(), cfg.API))

	lastTick := time.Now()
	lastHeartbeat := time.Now()
	lastStatus := time.Now()
	ticker := time.NewTicker(100 * time.Millisecond)
	defer ticker.Stop()
	for {
		select {
		case c := <-rt.cmds:
			if rt.applyCmd(c) {
				reason := st.exitReason
				if reason == "" {
					reason = "protocol-shutdown"
				}
				// flush BEFORE clearing playing so the
				// snapshot restores as playing (restore.go);
				// signal path routes through this same cmd.
				rt.flushPlaybackSnapshot()
				rt.persistCards() // cards outlive this brain
				rt.mixer.SetPlaying(false)
				st.playing = false
				writeStatus(cfg, st)
				rt.recordExit(reason)
				return 0
			}
		case ev := <-rt.events:
			rt.handleEvent(ev)
		case now := <-ticker.C:
			dt := now.Sub(lastTick).Seconds()
			lastTick = now
			rt.tick(now, dt, &lastHeartbeat, &lastStatus)
		}
	}
}

func (rt *runtime) tick(now time.Time, dt float64, lastHeartbeat, lastStatus *time.Time) {
	cfg, st := rt.cfg, rt.st
	rt.expireDialogues(now)  // approval/dialogue cards past deadline
	rt.expireViews(now)      // agent views past ttl
	rt.expireHubActions(now) // approved hub actions wpf never claimed
	rt.reconcileCards(now)   // predecessor brain writes during boot
	rt.markCardsSeen()
	rt.persistCards() // pending cards survive brain swap
	if rt.streamMode() &&
		now.Sub(st.stationPolledAt) >= time.Second {
		rt.requestStation() // radio.json advertisement, ~1s
	}
	if rt.streamMode() && st.stationAudio &&
		!st.loading && rt.mixer.DeckEnded(st.activeDeck) &&
		now.After(st.stationRetryAt) {
		Log(cfg, "station stream ended; reconnecting radio.mp3")
		rt.startStationAudio()
	}
	st.buffering = rt.mixer.Buffering(st.activeDeck)
	st.bufferedSecs = rt.mixer.BufferedSecs(st.activeDeck)
	if err := rt.mixer.TakeSeekError(st.activeDeck); err != nil {
		Log(cfg, "seek failed, resuming stream: "+err.Error())
		rt.setMessage("seek failed: " + err.Error())
	}
	if st.playing && !st.loading && !st.buffering && !rt.streamMode() {
		st.position += dt
		st.listened += dt
		if !st.counted && st.listened >= 30 {
			st.counted = true
			if t := st.current(); t != nil {
				rt.requestPlayCount(t)
			}
		}
		if st.xfadeOn && !st.fading && st.duration > 0 &&
			st.duration-st.position <= st.xfadeSecs &&
			st.repeat != "one" && len(st.queue) > 1 {
			if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
				rt.playIndex(n)
			}
		}
		if rt.mixer.DeckEnded(st.activeDeck) && st.index >= 0 && !st.fading && !st.loading && !st.buffering {
			if err := rt.mixer.DeckError(st.activeDeck); err != nil && !st.deckErrLogged {
				st.deckErrLogged = true
				Log(cfg, "stream ended with error: "+err.Error())
			}
			if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
				rt.playIndex(n)
			} else {
				st.playing = false
				st.stopped = true
				rt.mixer.SetPlaying(false)
				rt.requestHeartbeat()
			}
		}
	}
	if st.fading {
		t := math.Min(1, now.Sub(st.fadeStart).Seconds()/st.xfadeSecs)
		var g [2]float64
		g[st.fadeOut] = math.Cos(t * math.Pi / 2) // equal-power; rust had cos((1-t)...) = both decks rising
		g[st.activeDeck] = math.Sin(t * math.Pi / 2)
		rt.mixer.SetGains(g[0], g[1])
		if t >= 1 {
			rt.mixer.StopDeck(st.fadeOut)
			st.fading = false
		}
	}
	// auto stale check (oz dec 18): newly ingested tracks
	// appear without a restart/manual refresh.
	if libraryRefreshDue(cfg.LibraryRefreshMins,
		st.libraryLoading, st.librarySyncedAt, now) {
		rt.requestLibrary()
	}
	if now.Sub(*lastHeartbeat) >= time.Duration(cfg.HeartbeatMS)*time.Millisecond {
		*lastHeartbeat = now
		rt.requestHeartbeat()
	}
	if now.Sub(*lastStatus) >= time.Second {
		*lastStatus = now
		writeStatus(cfg, st)
		rt.maybeSnapshotPlayback(now, false) // restore.go
		if now.Sub(rt.lastBootTouch) >= 10*time.Second {
			rt.lastBootTouch = now
			rt.touchBootRecord()
		}
	}
}

func (rt *runtime) handleEvent(ev event) {
	cfg, st := rt.cfg, rt.st
	switch ev.kind {
	case "cast":
		rt.handleCastEvent(ev)
	case "bus":
		rt.handleBusEvent(ev.bus)
	case "bus-state":
		connected, _ := ev.bus["connected"].(bool)
		st.busConnected = connected
		writeStatus(cfg, st)
	case "bus-activate-missing":
		rt.handleBusActivateMissing(ev.bus)
	case "auth":
		if ev.status == 401 {
			msg := "device token rejected -- re-pair casu-deck in options (auth)"
			if ev.err != nil {
				msg = ev.err.Error()
				if i := strings.LastIndex(msg, ": device "); i >= 0 {
					msg = msg[i+2:]
				}
			}
			if st.authState != "expired" || st.apiError != msg {
				st.authState = "expired"
				st.apiError = msg
				Log(cfg, "auth: "+msg)
			}
		} else if st.authState == "expired" {
			st.authState = "ok"
			st.apiError = ""
			Log(cfg, "auth: token accepted again")
		}
	case "health":
		if ev.err != nil {
			st.health = "error"
			st.apiError = ev.err.Error()
			Log(cfg, fmt.Sprintf("startup: health failed in %s: %v", ev.dur.Round(time.Millisecond), ev.err))
		} else {
			st.health = "ok"
			if strings.HasPrefix(st.apiError, "api ") {
				st.apiError = ""
			}
			Log(cfg, fmt.Sprintf("startup: health ok in %s", ev.dur.Round(time.Millisecond)))
		}
	case "library":
		st.libraryLoading = false
		st.librarySyncedAt = time.Now()
		if ev.err != nil {
			Log(cfg, fmt.Sprintf("library sync failed in %s: %v (keeping %d cached tracks)",
				ev.dur.Round(time.Millisecond), ev.err, len(st.library)))
		} else {
			st.library = map[string]player.Track{}
			for _, t := range ev.tracks {
				st.library[t.ID] = t
			}
			Log(cfg, fmt.Sprintf("library synced: %d tracks in %s", len(ev.tracks), ev.dur.Round(time.Millisecond)))
		}
		if p := st.pending; p != nil {
			st.pending = nil
			rt.playTrack(p.id, p.mode, p.next)
		}
	case "heartbeat":
		st.heartbeatPending = false
		switch {
		case ev.err != nil:
			st.apiError = ev.err.Error()
			apiFailures.fail(cfg, "heartbeat", "heartbeat failed: "+ev.err.Error())
		case ev.status == 401:
			st.authState = "expired"
			st.apiError = "device token rejected -- re-pair casu-deck in options (auth)"
			apiFailures.fail(cfg, "heartbeat",
				fmt.Sprintf("heartbeat rejected (401) POST %s/now: device token rejected", cfg.API))
		case ev.status != 200:
			apiFailures.fail(cfg, "heartbeat",
				fmt.Sprintf("heartbeat rejected (%d) POST %s/now", ev.status, cfg.API))
		default:
			st.apiError = ""
			st.authState = "ok"
			apiFailures.ok(cfg, "heartbeat")
		}
	case "playcount":
		if ev.err != nil {
			Log(cfg, "play count failed: "+ev.err.Error())
		} else {
			Log(cfg, fmt.Sprintf("play counted: %s (api %d)", ev.title, ev.status))
		}
	case "mixer":
		if ev.err != nil || ev.mixer == nil {
			st.audioError = fmt.Sprint(ev.err)
			Log(cfg, fmt.Sprintf("startup: no audio output in %s: %v (daemon stays up, protocol responsive)",
				ev.dur.Round(time.Millisecond), ev.err))
		} else {
			rt.mixer = ev.mixer
			rt.mixer.SetVolume(st.volume, st.muted)
			Log(cfg, fmt.Sprintf("startup: audio ready in %s", ev.dur.Round(time.Millisecond)))
			// track streaming into placeholder deck: reopen the
			// stream into the real one at the same position
			if st.index >= 0 && !st.loading && st.current() != nil &&
				!rt.streamMode() {
				rt.playIndexAt(st.index, st.position, true)
			}
		}
	case "media":
		rt.finishMedia(ev)
	case "playlist", "playlist-save":
		rt.handlePlaylistEvent(ev)
	case "station":
		rt.handleStationEvent(ev)
	case "station-intent":
		rt.handleStationIntentEvent(ev)
	}
	writeStatus(cfg, st)
}

// playIndex: state flips immediately, stream opens async
// (headers + first frame only -- playback starts while the rest
// is still on the wire), completion event installs the deck.
// loop never blocks on media. crossfade: in-deck streams while
// out-deck keeps playing from its own buffer.
func (rt *runtime) playIndex(i int) { rt.playIndexAt(i, 0, false) }

// playIndexAt with preserve=true reopens the same track at
// startSecs without resetting listened/counted (audio-device
// swap). startSecs>0 seeks the fresh stream via range restart.
func (rt *runtime) playIndexAt(i int, startSecs float64, preserve bool) {
	cfg, st := rt.cfg, rt.st
	if i < 0 || i >= len(st.queue) {
		return
	}
	t := st.queue[i]
	st.index = i
	if !preserve {
		st.startedAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
		st.listened, st.counted = 0, false
	}
	st.position = startSecs
	st.duration = 0
	if t.DurationMS != nil {
		st.duration = *t.DurationMS / 1000
	}
	wasPlaying := st.playing && !st.fading && !st.loading && !preserve
	inDeck := st.activeDeck
	if wasPlaying && st.xfadeOn {
		inDeck = 1 - st.activeDeck
	}
	if !preserve {
		st.playing = true
	}
	st.stopped = false
	st.loading = true
	st.buffering = true
	st.deckErrLogged = false
	st.loadGen++
	gen := st.loadGen
	snap := rt.snap.Load()
	writeStatus(cfg, st)
	rt.guard("media", func() {
		start := time.Now()
		stream, dur, kind, err := openTrackStream(snap, t)
		rt.events <- event{kind: "media", gen: gen, index: i, deck: inDeck,
			stream: stream, durSecs: dur, streamKind: kind,
			startSecs: startSecs, wasPlaying: wasPlaying,
			err: err, dur: time.Since(start)}
	})
}

func (rt *runtime) finishMedia(ev event) {
	cfg, st := rt.cfg, rt.st
	if ev.gen != st.loadGen {
		if ev.stream != nil {
			ev.stream.Close() // superseded: stop its producer
		}
		return
	}
	st.loading = false
	t := st.current()
	if ev.err != nil || ev.stream == nil {
		title := ""
		if t != nil {
			title = t.Title
		}
		Log(cfg, fmt.Sprintf("stream open failed in %s (%s): %v",
			ev.dur.Round(time.Millisecond), title, ev.err))
		st.playing = false
		st.stopped = true
		st.buffering = false
		rt.mixer.SetPlaying(false)
		return
	}
	rt.mixer.Install(ev.deck, ev.stream)
	st.streamKind = ev.streamKind
	if st.duration == 0 {
		st.duration = ev.durSecs
	}
	// learned runtime lands on the queue track itself (oz
	// dec 21 2026): a track with no catalog duration_ms
	// (m3u, untimed station) shows --:-- until its stream
	// opens; writing it back + duration in the
	// queue_version signature repaints the row honestly.
	if ev.durSecs > 0 && ev.index >= 0 &&
		ev.index < len(st.queue) &&
		st.queue[ev.index].DurationMS == nil {
		ms := ev.durSecs * 1000
		st.queue[ev.index].DurationMS = &ms
	}
	if ev.wasPlaying && st.playing && st.xfadeOn && st.xfadeSecs > 0 {
		st.fadeOut = st.activeDeck
		st.activeDeck = ev.deck
		st.fading = true
		st.fadeStart = time.Now()
		var g [2]float64
		g[st.fadeOut] = 1
		rt.mixer.SetGains(g[0], g[1])
	} else {
		rt.mixer.StopDeck(1 - ev.deck)
		st.activeDeck = ev.deck
		st.fading = false
		var g [2]float64
		g[ev.deck] = 1
		rt.mixer.SetGains(g[0], g[1])
	}
	rt.mixer.SetVolume(st.volume, st.muted)
	rt.mixer.SetPlaying(st.playing) // pause during stream open respected
	// seek queued while opening, or reopen-at-position: range
	// restart on the fresh deck, buffering until it lands
	if st.hasPendingSeek {
		st.hasPendingSeek = false
		st.position = st.pendingSeek
		rt.mixer.Seek(ev.deck, st.pendingSeek)
	} else if ev.startSecs > 0 {
		rt.mixer.Seek(ev.deck, ev.startSecs)
	}
	if t != nil {
		Log(cfg, fmt.Sprintf("playing: %s -- %s (%s stream open in %s)",
			t.Title, t.Artist, ev.streamKind, ev.dur.Round(time.Millisecond)))
	}
	rt.requestHeartbeat()
}

func (rt *runtime) playTrack(id, mode string, next bool) {
	st := rt.st
	t, ok := st.library[id]
	if !ok {
		// library may still be syncing (startup) or stale:
		// fetch async and retry once, never block the loop.
		if st.pending == nil {
			st.pending = &pendingTrack{id: id, mode: mode, next: next}
			Log(rt.cfg, "track not in library yet, syncing async: "+id)
			rt.requestLibrary()
			if !st.libraryLoading {
				st.pending = nil
				Log(rt.cfg, "unknown track_id: "+id)
			}
		} else {
			Log(rt.cfg, "unknown track_id (sync already pending): "+id)
		}
		return
	}
	if mode == "play-track" {
		st.queueName = ""
		st.queue = []player.Track{t}
		rt.playIndex(0)
	} else if next && st.index >= 0 {
		st.queue = append(st.queue, player.Track{})
		copy(st.queue[st.index+2:], st.queue[st.index+1:])
		st.queue[st.index+1] = t
	} else {
		st.queue = append(st.queue, t)
		if st.index < 0 {
			rt.playIndex(0)
		}
	}
}

// playTracks: multi-select block (oz dec 18 2026).
// play-track replaces queue with the selection and
// plays the first; queue inserts/appends the whole
// block in display order (queue-next as one block,
// never reversed). single id keeps playTrack's
// library-sync pending behavior.
func (rt *runtime) playTracks(ids []string,
	mode string, next bool) {
	if len(ids) <= 1 {
		id := ""
		if len(ids) == 1 {
			id = ids[0]
		}
		rt.playTrack(id, mode, next)
		return
	}
	tracks, unknown := rt.resolveTracks(ids)
	if len(tracks) == 0 {
		rt.setMessage("no selected tracks in library " +
			"(stale? recheck library)")
		return
	}
	if mode == "play-track" {
		rt.replaceQueue(tracks, "selection", true, 0)
	} else {
		rt.appendQueue(tracks, "selection", next)
	}
	if unknown > 0 {
		rt.setMessage(fmt.Sprintf("%s (%d unknown "+
			"skipped -- library stale?)",
			rt.st.message, unknown))
	}
}

// applyCmd applies and answers the local-protocol reply channel.
func (rt *runtime) applyCmd(c Cmd) bool {
	exit, resp := rt.apply(c)
	if c.reply != nil {
		c.reply <- resp
	}
	return exit
}

// applyExec is the verb switch itself; apply (dialogue.go)
// is the mcp gate in front of it. returns (exit, response
// payload). payload nil = plain ok.
func (rt *runtime) applyExec(c Cmd) (bool, map[string]any) {
	cfg, st, mixer := rt.cfg, rt.st, rt.mixer
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	if a == nil {
		a = map[string]any{}
	}
	num := func(k string) (float64, bool) { v, ok := a[k].(float64); return v, ok }
	boolean := func(k string) (bool, bool) { v, ok := a[k].(bool); return v, ok }
	// stream mode: transport verbs become station queue intents,
	// never realtime local skips (station.go). direct mode and
	// origin "station" fall through to the local verbs below.
	if resp, handled := rt.castIntercept(c, a); handled {
		writeStatus(cfg, st)
		return false, resp
	}
	if resp, handled := rt.stationIntercept(c, a); handled {
		writeStatus(cfg, st)
		return false, resp
	}
	if isCastCmd(c.Cmd) {
		// la.cast (cast.go): async, outcome via cast
		// event -> status.cast + message.
		return false, rt.applyCast(c, a)
	}
	switch c.Cmd {
	case "station-mode":
		mode, _ := a["mode"].(string)
		rt.setStationMode(mode)
	case "play-playlist", "playlist":
		// owed desktop half of tcpbot :music playlist start
		// (station.go playPlaylistCmd); stream mode refused
		// above, direct loads + plays like playlist-load.
		resp := rt.playPlaylistCmd(a)
		writeStatus(cfg, st)
		return false, resp
	case "status":
		// canonical status read (socket, not the contested
		// file). no writeStatus: polls must not churn seq.
		return false, statusSnapshot(cfg, st)
	case "daemon-check-noop":
		return false, nil
	case "__holder-health", "__holder-drain", "__holder-reload",
		"__holder-activate":
		// holder/brain protocol (docs/hot-swap.md slice 3),
		// local origin only: remote/mcp never health-gate,
		// drain, or swap the brain. In process-split mode
		// __holder-reload is intercepted by the holder
		// before forwarding; reaching a daemon (inline, or
		// a brain child it was forwarded to) means no
		// handoff is available here and the restart path
		// stands -- said plainly, never a fake ok.
		if !localOrigin(c.Origin) {
			return false, map[string]any{"ok": false,
				"error": "holder commands are local-only"}
		}
		switch c.Cmd {
		case "__holder-activate":
			// routing flipped to this generation: card
			// expiry/persist go live (cards_persist.go).
			wasDormant := st.cardsDormant
			st.cardsDormant = false
			rt.reconcileCards(time.Now())
			rt.persistCards()
			if wasDormant {
				Log(cfg, "holder: brain activated, pending cards live")
			}
			return false, map[string]any{
				"ok": true, "generation": rt.cardsGeneration()}
		case "__holder-health":
			return false, map[string]any{
				"ok": true, "version": "go-daemon",
				"component_version": Version,
				"component_build":   componentBuildOf(Version),
				"protocol":          holder.ProtocolVersion,
				"config_hash":       holder.ConfigHash(cfg),
				"state_schema":      holder.StateSchemaVersion,
			}
		case "__holder-drain":
			// reply first, then the ordinary shutdown
			// path (flush playback snapshot, marked
			// exit). Enqueueing after a beat lets
			// ServeLocal actually write the reply
			// before the process exits -- returning
			// exit=true here races that write.
			st.exitReason = "holder-drain"
			go func() {
				time.Sleep(holderDrainReplyGrace)
				select {
				case rt.cmds <- Cmd{Cmd: "shutdown",
					Args: []byte(`{"reason":"holder-drain"}`)}:
				case <-rt.done:
				}
			}()
			return false, map[string]any{
				"ok": true, "draining": true}
		default: // __holder-reload
			return false, map[string]any{"ok": false,
				"error":    "holder process split not enabled",
				"fallback": "restart"}
		}
	case "analysis":
		// visualizer frame (oz dec 15 2026): pre/post-eq log
		// spectrum, scope, waveform peaks, levels. polled
		// ~30fps by eq/viz windows, so early return like
		// status: no writeStatus churn. local protocol only;
		// mcp origin is refused by the dialogue gate (unknown
		// verb there), audio-derived data stays on the machine.
		bands, _ := num("bands")
		scope, _ := num("scope_points")
		frame := mixer.Analysis(int(bands), int(scope))
		gains := mixer.Gains()
		eqState := mixer.EQ().State()
		return false, map[string]any{
			"ok": true, "analysis": frame,
			"playing": st.playing, "volume": st.volume,
			"muted": st.muted, "deck_gains": gains,
			"active_deck": st.activeDeck, "fading": st.fading,
			"crossfade_on": st.xfadeOn, "crossfade_secs": st.xfadeSecs,
			"eq_on": eqState.On, "eq_mode": eqState.Mode,
			"title": func() string {
				if t := st.current(); t != nil {
					return t.Title
				}
				return ""
			}(),
		}
	case "shutdown":
		if r, ok := a["reason"].(string); ok && r != "" {
			st.exitReason = "protocol-shutdown:" + r
		}
		writeStatus(cfg, st)
		return true, nil
	case "set-token":
		// wpf options re-auth / reset-auth without daemon restart.
		tok, _ := a["token"].(string)
		cfg.Token = tok
		st.authState = ""
		st.apiError = ""
		cfg.WriteINI("auth", "token", tok)
		rt.publishSnap()
		if tok == "" {
			Log(cfg, "auth token cleared via local protocol")
		} else {
			Log(cfg, "auth token updated via local protocol")
			rt.requestHealth()
		}
	case "reload-config":
		// pick up ini edits (api base, approval gate) sans restart.
		fresh := config.Load()
		cfg.API, cfg.Base = fresh.API, fresh.Base
		cfg.ApprovalMode = fresh.ApprovalMode
		cfg.ApprovalAutoApprove = fresh.ApprovalAutoApprove
		cfg.ApprovalTimeoutSecs = fresh.ApprovalTimeoutSecs
		cfg.DialogueTimeoutSecs = fresh.DialogueTimeoutSecs
		cfg.ApprovalPolicies = fresh.ApprovalPolicies
		cfg.RestoreState, cfg.RestoreStateSet =
			fresh.RestoreState, fresh.RestoreStateSet
		cfg.CastEnabled, cfg.CastEnabledSet =
			fresh.CastEnabled, fresh.CastEnabledSet
		cfg.CastDevice, cfg.CastIP =
			fresh.CastDevice, fresh.CastIP
		cfg.CastMediaAssistantID =
			fresh.CastMediaAssistantID
		cfg.StreamCache = fresh.StreamCache
		cfg.StreamCacheMaxMB = fresh.StreamCacheMaxMB
		cfg.StreamCacheTrackMaxMB =
			fresh.StreamCacheTrackMaxMB
		if rt.castSvc != nil {
			rt.castSvc.Configure(castConfigOf(cfg))
		}
		if fresh.Token != "" && fresh.Token != cfg.Token {
			cfg.Token = fresh.Token
			st.authState = ""
			st.apiError = ""
		}
		rt.publishSnap()
		Log(cfg, "config reloaded, api "+cfg.API)
		rt.requestHealth()
	case "play":
		st.playing = true
		st.stopped = false
		if !st.loading {
			mixer.SetPlaying(true)
		}
	case "pause":
		st.playing = false
		mixer.SetPlaying(false)
	case "toggle":
		st.playing = !st.playing
		if st.playing {
			st.stopped = false
		}
		if !st.loading {
			mixer.SetPlaying(st.playing)
		}
	case "stop":
		st.loadGen++ // invalidate in-flight stream open
		st.loading = false
		st.buffering = false
		st.hasPendingSeek = false
		mixer.StopDeck(0)
		mixer.StopDeck(1)
		st.fading, st.playing, st.position = false, false, 0
		st.stopped = true
		mixer.SetPlaying(false)
	case "next":
		if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
			if n == st.index {
				rt.setMessage(nextFeedback(len(st.queue), st.index, st.repeat))
			}
			rt.playIndex(n)
		} else {
			// end of queue / empty: say so, never silently replay
			rt.setMessage(nextFeedback(len(st.queue), st.index, st.repeat))
		}
	case "prev":
		if len(st.queue) == 0 {
			rt.setMessage("queue empty -- nothing previous. find a track, or build a queue (ctrl+alt+win+q)")
		} else if st.position > 3 || st.index <= 0 {
			if st.index >= 0 {
				rt.playIndex(st.index)
			}
		} else {
			rt.playIndex(st.index - 1)
		}
	case "seek":
		var target float64
		var ok bool
		if p, has := num("position"); has {
			target, ok = p, true
		} else if s, has := num("seconds"); has {
			target, ok = math.Max(0, st.position+s), true
		}
		if ok {
			target = math.Max(0, target)
			st.position = target
			if st.loading {
				// deck not installed yet: apply on stream open
				st.pendingSeek, st.hasPendingSeek = target, true
			} else {
				// async range restart; buffering until it lands
				mixer.Seek(st.activeDeck, target)
				st.buffering = true
			}
		}
	case "volume":
		if level, ok := num("level"); ok {
			st.volume = math.Min(1, math.Max(0, level))
			mixer.SetVolume(st.volume, st.muted)
		}
	case "mute":
		if v, ok := boolean("muted"); ok {
			st.muted = v
		} else {
			st.muted = !st.muted
		}
		mixer.SetVolume(st.volume, st.muted)
	case "shuffle":
		if v, ok := boolean("on"); ok {
			st.shuffle = v
		} else {
			st.shuffle = !st.shuffle
		}
	case "repeat":
		if mode, ok := a["mode"].(string); ok {
			st.repeat = mode
		} else {
			switch st.repeat {
			case "off":
				st.repeat = "all"
			case "all":
				st.repeat = "one"
			default:
				st.repeat = "off"
			}
		}
	case "play-track", "queue":
		next, _ := boolean("next")
		rt.playTracks(trackIDsArg(a), c.Cmd, next)
	default:
		if resp, handled := rt.applyQueue(c, a); handled {
			writeStatus(cfg, st)
			return false, resp
		}
	case "eq":
		var s eq.State
		if json.Unmarshal(c.Args, &s) == nil {
			s = s.Sanitized()
			b, _ := json.Marshal(s)
			cfg.WriteINI("audio", "eq_json", string(b))
			mixer.EQ().Set(s)
		}
	case "cache-pin", "cache-unpin", "cache-status":
		// explicit download/pin (audiocache.go). no args =
		// current track; {track_id} pins a library track.
		// pinning an uncached track downloads it in the
		// background; pinned plays offline even with
		// stream_cache off and is never LRU-evicted.
		if c.Cmd == "cache-status" {
			writeStatus(cfg, st)
			return false, map[string]any{
				"ok": true, "audio_cache": audioCacheStatusOf(cfg, st)}
		}
		var t *player.Track
		if id, ok := a["track_id"].(string); ok && id != "" {
			if lib, ok := st.library[id]; ok {
				t = &lib
			}
		} else {
			t = st.current()
		}
		if t == nil || !cacheableTrack(*t) {
			st.message = "nothing cacheable to pin"
			st.messageAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
			break
		}
		pinned := c.Cmd == "cache-pin"
		entry := audioCacheSetPinned(cfg, *t, pinned)
		if pinned && (entry == nil || entry.Bytes <= 0) {
			track := *t
			snap := rt.snap.Load()
			rt.guard("cache-pin", func() {
				downloadPinnedTrack(snap, track)
			})
			st.message = "downloading pinned: " + t.Title
		} else if pinned {
			st.message = "pinned: " + t.Title
		} else {
			st.message = "unpinned: " + t.Title
		}
		st.messageAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
	case "crossfade":
		if on, ok := boolean("on"); ok {
			st.xfadeOn = on
			v := "0"
			if on {
				v = "1"
			}
			cfg.WriteINI("audio", "crossfade_on", v)
		}
		if secs, ok := num("secs"); ok {
			st.xfadeSecs = math.Min(12, math.Max(0, secs))
			cfg.WriteINI("audio", "crossfade_secs", fmt.Sprint(st.xfadeSecs))
		}
	}
	writeStatus(cfg, st)
	return false, nil
}
