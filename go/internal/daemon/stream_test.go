package daemon

import (
	"bytes"
	"encoding/json"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

func toneBytes(t *testing.T) []byte {
	t.Helper()
	b, err := os.ReadFile("testdata/tone.mp3")
	if err != nil {
		t.Fatal(err)
	}
	return b
}

// range request honored: body from offset, total parsed.
func TestHTTPOpenerRange(t *testing.T) {
	b := toneBytes(t)
	var gotRange string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotRange = r.Header.Get("Range")
		http.ServeContent(w, r, "tone.mp3", time.Time{}, bytes.NewReader(b))
	}))
	defer srv.Close()
	cfg := &config.Config{CacheDir: t.TempDir()}
	rc, total, err := httpOpener(cfg, player.Track{AudioURL: srv.URL + "/tone.mp3"})(1000)
	if err != nil {
		t.Fatal(err)
	}
	defer rc.Close()
	body, _ := io.ReadAll(rc)
	if gotRange != "bytes=1000-" {
		t.Fatalf("range header %q", gotRange)
	}
	if total != int64(len(b)) || !bytes.Equal(body, b[1000:]) {
		t.Fatalf("total %d body %d bytes", total, len(body))
	}
}

// server ignores Range (200 full body): discard to offset,
// still nothing stored.
func TestHTTPOpenerRangeIgnored(t *testing.T) {
	b := toneBytes(t)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Length", strconv.Itoa(len(b)))
		w.Write(b)
	}))
	defer srv.Close()
	cfg := &config.Config{CacheDir: t.TempDir()}
	rc, total, err := httpOpener(cfg, player.Track{AudioURL: srv.URL + "/tone.mp3"})(1000)
	if err != nil {
		t.Fatal(err)
	}
	defer rc.Close()
	body, _ := io.ReadAll(rc)
	if total != int64(len(b)) || !bytes.Equal(body, b[1000:]) {
		t.Fatalf("total %d body %d bytes", total, len(body))
	}
}

// opt-in cache: full stream tees to cache file, next play is
// local; partial stream leaves nothing behind.
func TestStreamCacheOptIn(t *testing.T) {
	b := toneBytes(t)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		http.ServeContent(w, r, "tone.mp3", time.Time{}, bytes.NewReader(b))
	}))
	defer srv.Close()
	url := srv.URL + "/tone.mp3"
	dur := 4000.0
	track := player.Track{ID: "a", Title: "t", AudioURL: url, DurationMS: &dur}

	// default off: no cache file after a full play-open
	cfg := &config.Config{CacheDir: t.TempDir()}
	s, _, kind, err := openTrackStream(cfg, track)
	if err != nil || kind != "http" {
		t.Fatal(kind, err)
	}
	s.Close()
	if _, err := os.Stat(streamCachePath(cfg, url)); !os.IsNotExist(err) {
		t.Fatal("cache written while stream_cache off")
	}

	// on: consume opener body to EOF -> cache complete
	cfg.StreamCache = true
	rc, _, err := httpOpener(cfg, track)(0)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := io.ReadAll(rc); err != nil {
		t.Fatal(err)
	}
	rc.Close()
	cached, err := os.ReadFile(streamCachePath(cfg, url))
	if err != nil || !bytes.Equal(cached, b) {
		t.Fatalf("cache file: %v %d bytes", err, len(cached))
	}
	s, _, kind, err = openTrackStream(cfg, track)
	if err != nil || kind != "cache" {
		t.Fatal(kind, err)
	}
	s.Close()

	// partial: read a bit, close -> no cache, no .part
	cfg2 := &config.Config{CacheDir: t.TempDir(), StreamCache: true}
	rc, _, err = httpOpener(cfg2, track)(0)
	if err != nil {
		t.Fatal(err)
	}
	io.ReadFull(rc, make([]byte, 100))
	rc.Close()
	if _, err := os.Stat(streamCachePath(cfg2, url)); !os.IsNotExist(err) {
		t.Fatal("partial stream left cache file")
	}
	if _, err := os.Stat(streamCachePath(cfg2, url) + ".part"); !os.IsNotExist(err) {
		t.Fatal("partial stream left .part file")
	}
}

// oz dec 14: play starts while the body is still downloading;
// no track file is written locally.
func TestPlayIndexStreamsBeforeBodyComplete(t *testing.T) {
	b := toneBytes(t)
	release := make(chan struct{})
	var once sync.Once
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "audio/mpeg")
		w.Write(b[:16384])
		w.(http.Flusher).Flush()
		<-release // rest of the track still "on the wire"
		w.Write(b[16384:])
	}))
	defer srv.Close()
	defer once.Do(func() { close(release) })

	cfg := &config.Config{API: srv.URL + "/player", Base: srv.URL,
		CacheDir: t.TempDir(), PollMS: 2000, HeartbeatMS: 5000}
	rt := testRuntime(cfg)
	dur := 4000.0
	rt.st.queue = []player.Track{{ID: "a", Title: "t", Artist: "x",
		AudioURL: srv.URL + "/tone.mp3", DurationMS: &dur}}
	rt.playIndex(0)
	if !rt.st.loading {
		t.Fatal("loading not set during stream open")
	}
	select {
	case ev := <-rt.events:
		rt.handleEvent(ev)
	case <-time.After(3 * time.Second):
		t.Fatal("stream open waited for full body (download-then-play)")
	}
	if rt.st.loading || !rt.st.playing || rt.st.streamKind != "http" {
		t.Fatalf("state after stream open: loading=%v playing=%v kind=%q",
			rt.st.loading, rt.st.playing, rt.st.streamKind)
	}
	if stale, _ := filepath.Glob(filepath.Join(cfg.CacheDir, "laplaya-track-*.mp3")); len(stale) > 0 {
		t.Fatalf("track downloaded locally: %v", stale)
	}
	once.Do(func() { close(release) })
	rt.apply(Cmd{Cmd: "stop"})
}

// status carries buffering/stream fields for clients.
func TestBufferingStatusFields(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	st := &state{index: 0, playing: true, buffering: true, bufferedSecs: 1.25,
		streamKind: "http", repeat: "off", phase: "running",
		library: map[string]player.Track{},
		queue:   []player.Track{{ID: "1", Title: "t", Artist: "x"}}}
	writeStatus(cfg, st)
	raw, err := os.ReadFile(filepath.Join(cfg.CacheDir, "laplaya-status.json"))
	if err != nil {
		t.Fatal(err)
	}
	var m map[string]any
	if json.Unmarshal(raw, &m) != nil {
		t.Fatalf("torn status: %s", raw)
	}
	if m["buffering"] != true || m["stream_kind"] != "http" ||
		m["state"] != "playing" || !strings.Contains(string(raw), "buffered_secs") {
		t.Fatalf("buffering status wrong: %v", m)
	}
}
