package daemon

// bounded audio cache (oz dec 22 2026): cap + LRU, pinned
// never evicted, per-track cap, pinned offline play with
// auto-cache off, station radio never cached, deck
// user-agent on stream GETs.

import (
	"bytes"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

func writeCacheFile(t *testing.T, cfg *config.Config, url string, size int, mtime time.Time) {
	t.Helper()
	path := streamCachePath(cfg, url)
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, make([]byte, size), 0o644); err != nil {
		t.Fatal(err)
	}
	if err := os.Chtimes(path, mtime, mtime); err != nil {
		t.Fatal(err)
	}
}

func TestAudioCacheLRUEvictsOldestUnpinned(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir(), StreamCache: true,
		StreamCacheMaxMB: 1} // 1 MiB cap
	now := time.Now()
	old := player.Track{ID: "old", AudioURL: "https://x/old.mp3"}
	mid := player.Track{ID: "mid", AudioURL: "https://x/mid.mp3"}
	pinned := player.Track{ID: "pin", AudioURL: "https://x/pin.mp3"}
	// legacy files (no index): adopted with mtime recency
	writeCacheFile(t, cfg, old.AudioURL, 600<<10, now.Add(-3*time.Hour))
	writeCacheFile(t, cfg, mid.AudioURL, 600<<10, now.Add(-2*time.Hour))
	writeCacheFile(t, cfg, pinned.AudioURL, 600<<10, now.Add(-4*time.Hour))
	audioCacheSetPinned(cfg, pinned, true)
	// registering a fresh track pushes unpinned over cap:
	// oldest unpinned (old) goes, pinned (oldest overall)
	// and mid stay
	fresh := player.Track{ID: "new", AudioURL: "https://x/new.mp3"}
	writeCacheFile(t, cfg, fresh.AudioURL, 100<<10, now)
	audioCacheRegister(cfg, fresh, 100<<10)
	for _, tc := range []struct {
		track player.Track
		want  bool
	}{{old, false}, {mid, true}, {pinned, true}, {fresh, true}} {
		_, err := os.Stat(streamCachePath(cfg, tc.track.AudioURL))
		if (err == nil) != tc.want {
			t.Fatalf("%s present=%v want %v", tc.track.ID, err == nil, tc.want)
		}
	}
	st := audioCacheStatsOf(cfg)
	if st.Pinned != 1 || st.Tracks != 3 {
		t.Fatalf("stats %+v", st)
	}
}

func TestAudioCachePerTrackCapAbandonsTee(t *testing.T) {
	b := toneBytes(t)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		http.ServeContent(w, r, "tone.mp3", time.Time{}, bytes.NewReader(b))
	}))
	defer srv.Close()
	track := player.Track{ID: "a", AudioURL: srv.URL + "/tone.mp3"}
	// track cap smaller than the body (1 byte via MB floor is
	// too coarse; use a tiny cap through the reader directly)
	cfg := &config.Config{CacheDir: t.TempDir(), StreamCache: true,
		StreamCacheTrackMaxMB: 1}
	if int64(len(b)) <= cfg.StreamCacheTrackMaxBytes() {
		// tone fixture fits 1MiB: exercise the reader cap
		// directly instead of the config floor
		path := streamCachePath(cfg, track.AudioURL)
		_ = os.MkdirAll(filepath.Dir(path), 0o755)
		f, _ := os.Create(path + ".part")
		cr := &cachingReader{
			rc: io.NopCloser(bytes.NewReader(b)), f: f,
			path: path, maxBytes: 100}
		got, err := io.ReadAll(cr)
		if err != nil || !bytes.Equal(got, b) {
			t.Fatalf("playback body altered: %v %d bytes", err, len(got))
		}
		cr.Close()
		if _, err := os.Stat(path); !os.IsNotExist(err) {
			t.Fatal("over-cap tee left a cache file")
		}
		if _, err := os.Stat(path + ".part"); !os.IsNotExist(err) {
			t.Fatal("over-cap tee left .part")
		}
	}
}

func TestPinnedPlaysOfflineWithAutoCacheOff(t *testing.T) {
	b := toneBytes(t)
	var ua string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		ua = r.Header.Get("User-Agent")
		http.ServeContent(w, r, "tone.mp3", time.Time{}, bytes.NewReader(b))
	}))
	defer srv.Close()
	dur := 4000.0
	track := player.Track{ID: "a", Title: "t",
		AudioURL: srv.URL + "/tone.mp3", DurationMS: &dur}
	cfg := &config.Config{CacheDir: t.TempDir()} // auto-cache OFF

	// pin intent + explicit download
	audioCacheSetPinned(cfg, track, true)
	downloadPinnedTrack(cfg, track)
	if ua != streamUserAgent() {
		t.Fatalf("pin download user-agent %q", ua)
	}
	if e := audioCacheLookup(cfg, track.AudioURL); e == nil ||
		!e.Pinned || e.Bytes != int64(len(b)) {
		t.Fatalf("pinned entry %+v", e)
	}
	// server gone: pinned file still plays, kind=cache
	srv.Close()
	s, _, kind, err := openTrackStream(cfg, track)
	if err != nil || kind != "cache" {
		t.Fatal(kind, err)
	}
	s.Close()
	if e := audioCacheLookup(cfg, track.AudioURL); e.Plays != 1 {
		t.Fatalf("plays not counted: %+v", e)
	}
}

func TestStationRadioNeverCached(t *testing.T) {
	if cacheableTrack(player.Track{
		ID:       "station:radio",
		AudioURL: "https://api.example/player/radio.mp3"}) {
		t.Fatal("station radio cacheable")
	}
	if cacheableTrack(player.Track{
		ID: "x", AudioURL: "https://x/radio.mp3"}) {
		t.Fatal("radio.mp3 cacheable")
	}
	if !cacheableTrack(player.Track{
		ID: "x", AudioURL: "https://x/track.mp3"}) {
		t.Fatal("normal track not cacheable")
	}
}

func TestStreamGetCarriesDeckUserAgent(t *testing.T) {
	b := toneBytes(t)
	var ua string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		ua = r.Header.Get("User-Agent")
		http.ServeContent(w, r, "tone.mp3", time.Time{}, bytes.NewReader(b))
	}))
	defer srv.Close()
	cfg := &config.Config{CacheDir: t.TempDir()}
	rc, _, err := httpOpener(cfg,
		player.Track{AudioURL: srv.URL + "/tone.mp3"})(0)
	if err != nil {
		t.Fatal(err)
	}
	_, _ = io.ReadAll(rc)
	rc.Close()
	if ua != "casu-deck-daemon/"+Version {
		t.Fatalf("stream user-agent %q", ua)
	}
}
