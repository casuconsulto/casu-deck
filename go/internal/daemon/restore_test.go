package daemon

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

func restoreTestCfg(dir string) *config.Config {
	return &config.Config{CacheDir: dir, Dir: dir}
}

func restoreTestTracks() []player.Track {
	dur := 200000.0
	return []player.Track{
		{ID: "a", Title: "first", Artist: "x",
			AudioURL: "http://127.0.0.1:1/a.mp3", DurationMS: &dur},
		{ID: "b", Title: "second", Artist: "y",
			AudioURL: "http://127.0.0.1:1/b.mp3", DurationMS: &dur},
	}
}

func writeRawSnapshot(t *testing.T, cfg *config.Config, body string) {
	t.Helper()
	if err := os.WriteFile(playbackSnapshotPath(cfg),
		[]byte(body), 0o644); err != nil {
		t.Fatal(err)
	}
}

func TestPlaybackSnapshotRoundtrip(t *testing.T) {
	cfg := restoreTestCfg(t.TempDir())
	now := time.Date(2026, 12, 16, 21, 32, 0, 0, time.UTC)
	want := playbackSnapshot{
		Schema: 1, SavedAt: now.Format(time.RFC3339),
		Queue: restoreTestTracks(), Index: 1,
		QueueName: "mix", Playing: true, Position: 42.5,
		Duration: 200, Volume: 0.35, Muted: true,
		Shuffle: true, Repeat: "all", XfadeOn: true,
		XfadeSecs: 6.5, Listened: 42.5, Counted: true,
	}
	if err := writePlaybackSnapshot(cfg, want); err != nil {
		t.Fatal(err)
	}
	// unique tmp must not linger
	left, _ := filepath.Glob(filepath.Join(cfg.CacheDir, "*.tmp-*"))
	if len(left) != 0 {
		t.Fatalf("tmp leftovers %v", left)
	}
	got, reason := loadPlaybackSnapshot(cfg, now)
	if got == nil || reason != "" {
		t.Fatalf("load = %v, %q", got, reason)
	}
	if got.Schema != 1 || got.SavedAt != want.SavedAt ||
		len(got.Queue) != 2 || got.Queue[1].ID != "b" ||
		got.Index != 1 || got.QueueName != "mix" ||
		!got.Playing || got.Stopped || got.Position != 42.5 ||
		got.Duration != 200 || got.Volume != 0.35 ||
		!got.Muted || !got.Shuffle || got.Repeat != "all" ||
		!got.XfadeOn || got.XfadeSecs != 6.5 ||
		got.Listened != 42.5 || !got.Counted {
		t.Fatalf("roundtrip mismatch: %+v", got)
	}
}

func TestPlaybackSnapshotMissingCorruptFutureStale(t *testing.T) {
	cfg := restoreTestCfg(t.TempDir())
	now := time.Date(2026, 12, 16, 21, 32, 0, 0, time.UTC)
	if snap, reason := loadPlaybackSnapshot(cfg, now); snap != nil || reason != "" {
		t.Fatalf("missing = %v, %q; want nil, no reason", snap, reason)
	}
	cases := []struct{ name, body, wantReason string }{
		{"corrupt", "{nope", "corrupt"},
		{"future", `{"schema":2,"saved_at":"2026-12-16T21:00:00Z","queue":[]}`,
			"future schema 2"},
		{"stale", `{"schema":1,"saved_at":"2026-12-08T21:00:00Z","queue":[]}`,
			"stale"},
		{"bad saved_at", `{"schema":1,"saved_at":"whenever","queue":[]}`,
			"corrupt"},
		{"no saved_at", `{"schema":1,"queue":[]}`, "corrupt"},
		{"schema-less no queue", `{"index":0}`, "corrupt"},
	}
	for _, c := range cases {
		writeRawSnapshot(t, cfg, c.body)
		snap, reason := loadPlaybackSnapshot(cfg, now)
		if snap != nil || !strings.Contains(reason, c.wantReason) {
			t.Errorf("%s: load = %v, %q; want nil, reason ~ %q",
				c.name, snap, reason, c.wantReason)
		}
	}
	// 6 days old is still a restart, not a previous life
	writeRawSnapshot(t, cfg,
		`{"schema":1,"saved_at":"2026-12-10T21:32:00Z","queue":[]}`)
	if snap, reason := loadPlaybackSnapshot(cfg, now); snap == nil || reason != "" {
		t.Fatalf("6d old rejected: %v, %q", snap, reason)
	}
}

func TestPlaybackSnapshotV0Migrate(t *testing.T) {
	cfg := restoreTestCfg(t.TempDir())
	now := time.Date(2026, 12, 16, 21, 32, 0, 0, time.UTC)
	// no schema, no saved_at, but queue fields present
	writeRawSnapshot(t, cfg, `{"queue":[{"id":"a","title":"t",`+
		`"artist":"x","audio_url":"http://127.0.0.1:1/a.mp3"}],`+
		`"index":0,"playing":true,"position":12,"volume":0.5}`)
	snap, reason := loadPlaybackSnapshot(cfg, now)
	if snap == nil || reason != "" {
		t.Fatalf("v0 load = %v, %q", snap, reason)
	}
	if snap.Schema != 1 || len(snap.Queue) != 1 ||
		!snap.Playing || snap.Position != 12 {
		t.Fatalf("v0 migrated wrong: %+v", snap)
	}
	// explicit schema 0 migrates the same way
	writeRawSnapshot(t, cfg, `{"schema":0,"queue":[],"index":-1}`)
	if snap, reason := loadPlaybackSnapshot(cfg, now); snap == nil || reason != "" {
		t.Fatalf("schema 0 load = %v, %q", snap, reason)
	}
}

func TestPlaybackSnapshotClamp(t *testing.T) {
	snap := &playbackSnapshot{Queue: restoreTestTracks(), Index: 99}
	if got := snap.clampedIndex(); got != 1 {
		t.Errorf("index 99 -> %d, want 1", got)
	}
	snap.Index = -5
	if got := snap.clampedIndex(); got != 0 {
		t.Errorf("index -5 -> %d, want 0", got)
	}
	snap.Queue = nil
	snap.Index = 3
	if got := snap.clampedIndex(); got != -1 {
		t.Errorf("empty queue index -> %d, want -1", got)
	}
	cases := []struct{ pos, dur, want float64 }{
		{42, 200, 42},
		{200, 200, 199}, // == duration clamps inside
		{999, 200, 199},
		{-3, 200, 0},
		{999, 0, 999}, // unknown duration: keep
		{0.4, 0.5, 0.4},
		{10, 0.5, 0},
	}
	for _, c := range cases {
		if got := clampedPosition(c.pos, c.dur); got != c.want {
			t.Errorf("clampedPosition(%v,%v) = %v, want %v",
				c.pos, c.dur, got, c.want)
		}
	}
}

func TestRestorePlaybackPlayingAndStopped(t *testing.T) {
	now := time.Now().UTC()
	mk := func(stopped bool) (*runtime, *config.Config) {
		cfg := restoreTestCfg(t.TempDir())
		snap := playbackSnapshot{
			Schema: 1, SavedAt: now.Format(time.RFC3339),
			Queue: restoreTestTracks(), Index: 1,
			QueueName: "mix", Playing: !stopped,
			Stopped: stopped, Position: 42, Duration: 200,
			Volume: 0.35, Shuffle: true, Repeat: "all",
			XfadeOn: true, XfadeSecs: 6, Listened: 42,
			Counted: true,
		}
		if err := writePlaybackSnapshot(cfg, snap); err != nil {
			t.Fatal(err)
		}
		return testRuntime(cfg), cfg
	}
	// playing: state flips immediately, stream opens async
	// (127.0.0.1:1 refuses; event stays buffered unread).
	rt, _ := mk(false)
	rt.restorePlayback()
	st := rt.st
	if !st.playing || st.stopped || st.index != 1 ||
		st.position != 42 || len(st.queue) != 2 ||
		st.queueName != "mix" || st.volume != 0.35 ||
		!st.shuffle || st.repeat != "all" || !st.xfadeOn ||
		st.xfadeSecs != 6 || st.listened != 42 || !st.counted ||
		!st.loading {
		t.Fatalf("playing restore: %+v", st)
	}
	// stopped: queue/index/position back, no stream opened.
	rt, _ = mk(true)
	rt.restorePlayback()
	st = rt.st
	if st.playing || !st.stopped || st.index != 1 ||
		st.position != 42 || st.duration != 200 || st.loading {
		t.Fatalf("stopped restore: %+v", st)
	}
	// corrupt snapshot: clean start, state untouched.
	cfg := restoreTestCfg(t.TempDir())
	writeRawSnapshot(t, cfg, "{nope")
	rt = testRuntime(cfg)
	rt.restorePlayback()
	if rt.st.index != -1 || len(rt.st.queue) != 0 || rt.st.playing {
		t.Fatalf("corrupt restore touched state: %+v", rt.st)
	}
}

func TestSnapshotDebounceAndFlush(t *testing.T) {
	cfg := restoreTestCfg(t.TempDir())
	rt := testRuntime(cfg)
	rt.st.queue = restoreTestTracks()
	rt.st.index = 0
	rt.st.playing = true
	rt.st.position = 10
	t0 := time.Date(2026, 12, 16, 21, 32, 0, 0, time.UTC)
	read := func() string {
		b, err := os.ReadFile(playbackSnapshotPath(cfg))
		if err != nil {
			t.Fatal(err)
		}
		return string(b)
	}
	rt.maybeSnapshotPlayback(t0, false)
	first := read()
	// same signature, position +4s: no rewrite
	rt.st.position = 14
	rt.maybeSnapshotPlayback(t0.Add(time.Second), false)
	if read() != first {
		t.Fatal("debounce rewrote inside 5s position window")
	}
	// position +5s since last write: rewrite
	rt.st.position = 15
	rt.maybeSnapshotPlayback(t0.Add(2*time.Second), false)
	if read() == first {
		t.Fatal("position +5s did not rewrite")
	}
	// signature change rewrites immediately
	second := read()
	rt.st.volume = 0.5
	rt.maybeSnapshotPlayback(t0.Add(3*time.Second), false)
	if read() == second {
		t.Fatal("signature change did not rewrite")
	}
	// unchanged signature + <5s drift: no rewrite, but the
	// shutdown flush force-writes the playing state as-is.
	rt.st.position = 17
	third := read()
	rt.maybeSnapshotPlayback(t0.Add(4*time.Second), false)
	if read() != third {
		t.Fatal("small position drift rewrote without force")
	}
	rt.st.position = 17.5
	rt.flushPlaybackSnapshot()
	snap, reason := loadPlaybackSnapshot(cfg, time.Now())
	if snap == nil || reason != "" || !snap.Playing ||
		snap.Position != 17.5 {
		t.Fatalf("flush snapshot = %+v, %q", snap, reason)
	}
}

func TestRestoreStateDisabled(t *testing.T) {
	dir := t.TempDir()
	cfg := restoreTestCfg(dir)
	cfg.RestoreState, cfg.RestoreStateSet = false, true
	if cfg.RestoreStateEffective() {
		t.Fatal("explicit false must disable")
	}
	if !(&config.Config{}).RestoreStateEffective() {
		t.Fatal("zero-value config must default restore on")
	}
	// no write, even forced
	rt := testRuntime(cfg)
	rt.st.queue = restoreTestTracks()
	rt.st.index = 0
	rt.st.playing = true
	rt.flushPlaybackSnapshot()
	if _, err := os.Stat(playbackSnapshotPath(cfg)); !os.IsNotExist(err) {
		t.Fatalf("disabled restore wrote snapshot: %v", err)
	}
	// no restore, even with a valid snapshot on disk
	snap := playbackSnapshot{Schema: 1,
		SavedAt: time.Now().UTC().Format(time.RFC3339),
		Queue:   restoreTestTracks(), Index: 0, Playing: true}
	if err := writePlaybackSnapshot(cfg, snap); err != nil {
		t.Fatal(err)
	}
	rt = testRuntime(cfg)
	rt.restorePlayback()
	if rt.st.index != -1 || len(rt.st.queue) != 0 || rt.st.playing {
		t.Fatalf("disabled restore applied snapshot: %+v", rt.st)
	}
}

func TestRestoreStateConfigKnob(t *testing.T) {
	dir := t.TempDir()
	t.Setenv("LAPLAYA_DIR", dir)
	t.Setenv("LAPLAYA_RESTORE_STATE", "")
	if err := os.WriteFile(filepath.Join(dir,
		"laplaya-remote.ini"),
		[]byte("[hub]\nrestore_state=false\n"), 0o644); err != nil {
		t.Fatal(err)
	}
	if config.Load().RestoreStateEffective() {
		t.Fatal("ini restore_state=false ignored")
	}
	// env wins over ini
	t.Setenv("LAPLAYA_RESTORE_STATE", "true")
	if !config.Load().RestoreStateEffective() {
		t.Fatal("env LAPLAYA_RESTORE_STATE=true must win")
	}
	// invalid value: warning + default true
	t.Setenv("LAPLAYA_RESTORE_STATE", "maybe")
	cfg := config.Load()
	if !cfg.RestoreStateEffective() || len(cfg.Warnings) != 1 {
		t.Fatalf("invalid restore_state: effective=%v warnings=%v",
			cfg.RestoreStateEffective(), cfg.Warnings)
	}
}

// oz dec 17 14:04 cst: update restart changed song +
// completely rebuilt queue. stream restore = exact queue
// order/index/position/mode, no local reopen, first station
// advertisement never rebuilds (same track drift only,
// different current display-only), later switches sync.
func TestRestoreStreamExactQueueNoRebuild(t *testing.T) {
	cfg := restoreTestCfg(t.TempDir())
	tracks := append(restoreTestTracks(),
		player.Track{ID: "c", Title: "third", Artist: "z"})
	snap := playbackSnapshot{
		Schema: 1, SavedAt: time.Now().UTC().Format(time.RFC3339),
		Queue: tracks, Index: 1, QueueName: "hgc",
		Playing: true, Position: 42, Duration: 200,
		Volume: 0.5, Mode: "stream", StationID: "b",
	}
	if err := writePlaybackSnapshot(cfg, snap); err != nil {
		t.Fatal(err)
	}
	rt := testRuntime(cfg)
	rt.st.mode = "direct" // snapshot mode wins exact
	rt.restorePlayback()
	st := rt.st
	if st.mode != "stream" || !st.playing || st.loading ||
		st.index != 1 || st.position != 42 ||
		len(st.queue) != 3 || st.queue[0].ID != "a" ||
		st.queue[1].ID != "b" || st.queue[2].ID != "c" ||
		!st.restoreBootSync {
		t.Fatalf("stream restore not exact: %+v", st)
	}
	poll := func(id string, pos float64, queue []any) {
		rt.handleStationEvent(event{kind: "station", status: 200,
			station: map[string]any{"phase": "playing",
				"current": map[string]any{"track_id": id,
					"title": id, "position": pos,
					"duration": 200.0, "is_playing": true},
				"queue": queue}})
	}
	// first advertisement, same track + station tail that
	// would rebuild: drift only, exact order/index kept.
	poll("b", 47, []any{map[string]any{"track_id": "zz",
		"title": "zz"}})
	if st.index != 1 || st.position != 47 || len(st.queue) != 3 ||
		st.queue[2].ID != "c" || st.restoreBootSync {
		t.Fatalf("boot advertisement rebuilt queue: %+v", st.queue)
	}
	// genuine later switch syncs normally (index follows).
	poll("c", 3, []any{})
	if st.index != 2 || st.position != 3 {
		t.Fatalf("later switch did not sync: index=%d pos=%v",
			st.index, st.position)
	}
	// different station current on boot: display only.
	rt2 := testRuntime(cfg)
	rt2.restorePlayback()
	rt2.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "playing",
			"current": map[string]any{"track_id": "other",
				"title": "other", "position": 9.0,
				"duration": 100.0, "is_playing": true},
			"queue": []any{map[string]any{"track_id": "zz",
				"title": "zz"}}}})
	if rt2.st.index != 1 || len(rt2.st.queue) != 3 ||
		rt2.st.queue[1].ID != "b" || rt2.st.position != 42 {
		t.Fatalf("boot differing current rebuilt: index=%d queue=%+v pos=%v",
			rt2.st.index, rt2.st.queue, rt2.st.position)
	}
	// snapshot roundtrip carries mode/station.
	st.mode = "stream"
	got := snapshotFromState(st, time.Now())
	if got.Mode != "stream" || got.StationID == "" {
		t.Fatalf("snapshot mode/station: %+v", got)
	}
}
