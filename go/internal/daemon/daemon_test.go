package daemon

import (
	"bufio"
	"encoding/json"
	"fmt"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"laplaya/internal/audio"
	"laplaya/internal/config"
	"laplaya/internal/eq"
	"laplaya/internal/player"
)

// protocol proof: example client shape against go daemon socket
func TestLocalProtocolExampleClient(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	cmds := make(chan Cmd, 4)
	go ServeLocal(&config.Config{CacheDir: t.TempDir()}, ln, cmds)
	for _, line := range []string{
		`{"cmd": "next", "args": {}}`,
		`{"cmd": "volume", "args": {"level": 0.5}}`,
		`{"cmd": "eq", "args": {"v":2,"on":true,"mode":"graphic","gain":0,"graphic":{"count":3,"gains":[1,0,-1]},"parametric":{"filters":[]}}}`,
	} {
		conn, err := net.Dial("tcp", ln.Addr().String())
		if err != nil {
			t.Fatal(err)
		}
		fmt.Fprintln(conn, line)
		resp, _ := bufio.NewReader(conn).ReadString('\n')
		conn.Close()
		if strings.TrimSpace(resp) != `{"ok":true}` {
			t.Fatalf("resp %q", resp)
		}
	}
	if (<-cmds).Cmd != "next" || (<-cmds).Cmd != "volume" || (<-cmds).Cmd != "eq" {
		t.Fatal("cmd order")
	}
}

func TestHealthCheckExactURL(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/player/health" {
			t.Errorf("path %s", r.URL.Path)
			w.WriteHeader(404)
			return
		}
		w.Write([]byte(`{"ok":true}`))
	}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL + "/player", CacheDir: t.TempDir()}
	if err := HealthCheck(cfg); err != nil {
		t.Fatal(err)
	}
	bad := &config.Config{API: "http://127.0.0.1:1/player", CacheDir: t.TempDir()}
	err := HealthCheck(bad)
	if err == nil || !strings.Contains(err.Error(), "http://127.0.0.1:1/player/health") {
		t.Fatalf("error must carry exact url: %v", err)
	}
}

// --- startup freeze regression (oz dec 13 2026) ---
// hanging api/media must never block protocol, loop, or status.

func hangingServer(t *testing.T, body string) (*httptest.Server, func()) {
	t.Helper()
	releaseCh := make(chan struct{})
	var once sync.Once
	release := func() { once.Do(func() { close(releaseCh) }) }
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		<-releaseCh
		w.Write([]byte(body))
	}))
	t.Cleanup(func() { release(); srv.Close() })
	return srv, release
}

func testRuntime(cfg *config.Config) *runtime {
	st := &state{index: -1, volume: 0.8, repeat: "off", phase: "running",
		health: "pending", library: map[string]player.Track{}}
	rt := &runtime{cfg: cfg, st: st, mixer: audio.NewHeadless(eq.Default()),
		cmds: make(chan Cmd, 64), events: make(chan event, 64),
		done: make(chan struct{}), t0: time.Now()}
	// phone_push defaults on; tests must never post card
	// live/resolved to the real relay. phone tests override
	// with a capturing hook.
	rt.phonePoster = func(string, map[string]any) {}
	rt.publishSnap()
	return rt
}

func TestPollBackoff(t *testing.T) {
	base := 2 * time.Second
	if pollDelay(base, 0) != base || pollDelay(base, 1) != 4*time.Second ||
		pollDelay(base, 3) != 16*time.Second || pollDelay(base, 99) != 60*time.Second {
		t.Fatal("backoff sequence/cap wrong")
	}
}

func TestHealthAndLibraryAsyncAgainstHangingServer(t *testing.T) {
	srv, _ := hangingServer(t, `[{"id":"a","title":"t","artist":"x","audio_url":"http://x/a.mp3"}]`)
	cfg := &config.Config{API: srv.URL + "/player", Base: srv.URL,
		CacheDir: t.TempDir(), PollMS: 2000, HeartbeatMS: 5000, CacheHours: 24}
	rt := testRuntime(cfg)
	start := time.Now()
	rt.requestHealth()
	rt.requestLibrary()
	if time.Since(start) > 500*time.Millisecond {
		t.Fatal("health/library request blocked on hanging server")
	}
	if !rt.st.libraryLoading {
		t.Fatal("libraryLoading not set")
	}
	// status writable/responsive while both hang
	writeStatus(cfg, rt.st)
}

func TestHeartbeatSingleFlightAsync(t *testing.T) {
	srv, _ := hangingServer(t, `{}`)
	cfg := &config.Config{API: srv.URL + "/player", Base: srv.URL, Token: "tok",
		CacheDir: t.TempDir(), PollMS: 2000, HeartbeatMS: 5000}
	rt := testRuntime(cfg)
	rt.st.queue = []player.Track{{ID: "a", Title: "t", Artist: "x"}}
	rt.st.index = 0
	start := time.Now()
	rt.requestHeartbeat()
	rt.requestHeartbeat() // single-flight: no second goroutine
	if time.Since(start) > 500*time.Millisecond {
		t.Fatal("heartbeat blocked loop")
	}
	if !rt.st.heartbeatPending {
		t.Fatal("heartbeatPending not set")
	}
}

func TestPlayIndexStreamOpenAsync(t *testing.T) {
	srv, release := hangingServer(t, "not mp3")
	cfg := &config.Config{API: srv.URL + "/player", Base: srv.URL,
		CacheDir: t.TempDir(), PollMS: 2000, HeartbeatMS: 5000}
	rt := testRuntime(cfg)
	rt.st.queue = []player.Track{{ID: "a", Title: "t", Artist: "x", AudioURL: srv.URL + "/a.mp3"}}
	start := time.Now()
	rt.playIndex(0)
	if time.Since(start) > 500*time.Millisecond {
		t.Fatal("playIndex blocked on stream open")
	}
	if !rt.st.loading || rt.st.index != 0 {
		t.Fatal("loading state not set")
	}
	// pause during stream open respected, stale gen ignored
	rt.apply(Cmd{Cmd: "pause"})
	release()
	ev := <-rt.events
	rt.handleEvent(ev) // junk media: load fails, playing stays false
	if rt.st.loading || rt.st.playing {
		t.Fatal("media completion did not settle state")
	}
}

func TestServeLocalBusyAndMalformed(t *testing.T) {
	old := enqueueTimeout
	enqueueTimeout = 100 * time.Millisecond
	defer func() { enqueueTimeout = old }()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go ServeLocal(&config.Config{CacheDir: t.TempDir()}, ln, make(chan Cmd)) // unbuffered, nobody receiving
	for line, want := range map[string]string{
		`{"cmd":"next","args":{}}`: `"error":"busy"`,
		`garbage`:                  `"error":"bad request"`,
	} {
		conn, err := net.Dial("tcp", ln.Addr().String())
		if err != nil {
			t.Fatal(err)
		}
		start := time.Now()
		fmt.Fprintln(conn, line)
		resp, _ := bufio.NewReader(conn).ReadString('\n')
		conn.Close()
		if !strings.Contains(resp, want) {
			t.Fatalf("%s -> %q want %s", line, resp, want)
		}
		if time.Since(start) > 2*time.Second {
			t.Fatal("protocol response hung")
		}
	}
}

func TestLoadLibraryFallsBackToCacheOnFetchFailure(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(500)
	}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL + "/player", Base: srv.URL,
		CacheDir: t.TempDir(), CacheHours: 24}
	os.WriteFile(libraryCachePath(cfg),
		[]byte(`[{"id":"a","title":"cached","artist":"x","audio_url":"http://x/a.mp3"}]`), 0o644)
	tracks := LoadLibrary(cfg, true)
	if len(tracks) != 1 || tracks[0].Title != "cached" {
		t.Fatalf("cache fallback broken: %+v", tracks)
	}
}

// oz dec 13 flicker: paused track must stay in status across
// heartbeat/library events, with explicit state=paused.
func TestPausedStatusSticky(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	st := &state{index: 0, playing: false, repeat: "off", phase: "running",
		library: map[string]player.Track{},
		queue:   []player.Track{{ID: "1", Title: "Arms Dealer", Artist: "0xdade"}}}
	rt := &runtime{cfg: cfg, st: st, mixer: audio.NewHeadless(eq.Default())}
	read := func() map[string]any {
		b, err := os.ReadFile(filepath.Join(cfg.CacheDir, "laplaya-status.json"))
		if err != nil {
			t.Fatal(err)
		}
		var m map[string]any
		if json.Unmarshal(b, &m) != nil {
			t.Fatalf("torn status: %s", b)
		}
		return m
	}
	writeStatus(cfg, st)
	if m := read(); m["title"] != "Arms Dealer" || m["state"] != "paused" || m["is_playing"] != false {
		t.Fatalf("paused status wrong: %v", m)
	}
	// boot_id names the process epoch: seq/version reset on
	// restart, clients gate per-boot (oz dec 14 queue freeze)
	boot1, _ := read()["boot_id"].(string)
	if boot1 == "" {
		t.Fatal("status missing boot_id")
	}
	writeStatus(cfg, st)
	if read()["boot_id"] != boot1 {
		t.Fatal("boot_id must be stable within one daemon process")
	}
	// heartbeat failure + library sync must not clear the track
	rt.handleEvent(event{kind: "heartbeat", err: fmt.Errorf("boom")})
	rt.handleEvent(event{kind: "library", tracks: []player.Track{{ID: "2", Title: "x"}}})
	if m := read(); m["title"] != "Arms Dealer" || m["state"] != "paused" {
		t.Fatalf("paused track cleared by events: %v", m)
	}
	// stop keeps title, state=stopped; play -> playing
	rt.apply(Cmd{Cmd: "stop"})
	if m := read(); m["title"] != "Arms Dealer" || m["state"] != "stopped" {
		t.Fatalf("stop status wrong: %v", m)
	}
	rt.apply(Cmd{Cmd: "play"})
	if m := read(); m["state"] != "playing" {
		t.Fatalf("play status wrong: %v", m)
	}
	if _, err := os.Stat(filepath.Join(cfg.CacheDir, "laplaya-status.json.tmp")); !os.IsNotExist(err) {
		t.Fatal("tmp status file left behind")
	}
}

// atomic write must never truncate the destination on failure:
// a torn read is what made the client flicker to a stale file.
func TestWriteFileAtomicFailureKeepsDestination(t *testing.T) {
	dir := t.TempDir()
	dest := filepath.Join(dir, "status.json")
	os.WriteFile(dest, []byte(`{"title":"keep"}`), 0o644)
	if err := writeFileAtomic(dest, []byte(`{"title":"new"}`)); err != nil {
		t.Fatal(err)
	}
	b, _ := os.ReadFile(dest)
	if string(b) != `{"title":"new"}` {
		t.Fatalf("atomic write: %s", b)
	}
	// rename onto an existing directory fails; dest must survive
	blocker := filepath.Join(dir, "blocker")
	os.Mkdir(blocker, 0o755)
	os.WriteFile(filepath.Join(blocker, "x"), []byte("x"), 0o644)
	if err := writeFileAtomic(blocker, []byte("nope")); err == nil {
		t.Fatal("expected rename failure")
	}
	if fi, err := os.Stat(filepath.Join(blocker, "x")); err != nil || fi.IsDir() {
		t.Fatal("destination clobbered on failed atomic write")
	}
}

func TestLibraryRefreshDue(t *testing.T) {
	now := time.Now()
	if !libraryRefreshDue(15, false, now.Add(-16*time.Minute), now) {
		t.Fatal("stale library should refresh")
	}
	if libraryRefreshDue(15, false, now.Add(-time.Minute), now) ||
		libraryRefreshDue(0, false, now.Add(-time.Hour), now) ||
		libraryRefreshDue(15, true, now.Add(-time.Hour), now) ||
		libraryRefreshDue(15, true, time.Time{}, now) {
		t.Fatal("fresh/off/loading must not refresh")
	}
	// never synced this boot (fresh cache at startup) is
	// due: exempting it let the daemon library drift
	// behind the shell's forever (oz dec 18 unknown track)
	if !libraryRefreshDue(15, false, time.Time{}, now) {
		t.Fatal("never-synced must refresh")
	}
}
