package daemon

// bounded audio cache (oz dec 22 2026: "it's not just the
// browser there's also the local casu-deck player playing
// audio and that would need its own specific caching
// mechanism"). shared policy with web la.playa: recent/
// frequent tracks auto-cache under a total cap with LRU
// eviction, a per-track cap keeps station streams and long
// mixes out, explicit pinned downloads are never evicted
// and play offline even when auto-cache is off.
//
// layout: <cache_dir>/stream-cache/<sha256(url)[:8]>.mp3
// (unchanged from the dec 14 opt-in tee) plus index.json
// sidecar {url, track_id, title, bytes, pinned, plays,
// cached_at, last_played_at}. pre-index cache files are
// adopted on scan with mtime as last-played. the index is
// advisory: a missing/corrupt index rebuilds from disk,
// a missing file drops its entry.

import (
	"encoding/json"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"sync"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

type audioCacheEntry struct {
	URL          string `json:"url,omitempty"`
	TrackID      string `json:"track_id,omitempty"`
	Title        string `json:"title,omitempty"`
	Bytes        int64  `json:"bytes"`
	Pinned       bool   `json:"pinned,omitempty"`
	Plays        int    `json:"plays,omitempty"`
	CachedAt     int64  `json:"cached_at,omitempty"`
	LastPlayedAt int64  `json:"last_played_at,omitempty"`
}

type audioCacheIndex struct {
	Entries map[string]*audioCacheEntry `json:"entries"`
}

// one mutex for all cache-dir index io: tee completion,
// cache hits, pin/unpin, eviction and status stats are all
// short file ops; playback never holds it while streaming.
var audioCacheMu sync.Mutex

// status writes happen ~1/s and on every command; they must
// not do disk io (glob + index read per write perturbed
// media-event interleaving in station tests, dec 22 2026).
// stats/lookup serve a 5s in-memory snapshot, invalidated
// by every mutation (register/pin/prune).
var audioCacheSnap struct {
	dir     string
	at      time.Time
	stats   audioCacheStats
	entries map[string]audioCacheEntry
}

func invalidateAudioCacheSnapLocked() {
	audioCacheSnap.at = time.Time{}
}

func audioCacheSnapshotLocked(cfg *config.Config) {
	if audioCacheSnap.dir == cfg.CacheDir &&
		time.Since(audioCacheSnap.at) < 5*time.Second {
		return
	}
	idx := loadAudioCacheIndexLocked(cfg)
	st := audioCacheStats{
		Enabled:  cfg.StreamCache,
		MaxBytes: cfg.StreamCacheMaxBytes(),
		TrackMax: cfg.StreamCacheTrackMaxBytes(),
	}
	entries := map[string]audioCacheEntry{}
	for key, e := range idx.Entries {
		entries[key] = *e
		if e.Bytes <= 0 {
			continue
		}
		st.Tracks++
		st.Bytes += e.Bytes
		if e.Pinned {
			st.Pinned++
			st.PinnedBytes += e.Bytes
		}
	}
	audioCacheSnap.dir = cfg.CacheDir
	audioCacheSnap.at = time.Now()
	audioCacheSnap.stats = st
	audioCacheSnap.entries = entries
}

func audioCacheDir(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "stream-cache")
}

func audioCacheKey(audioURL string) string {
	return strings.TrimSuffix(
		filepath.Base(streamCachePath(
			&config.Config{CacheDir: "."}, audioURL)), ".mp3")
}

// loadAudioCacheIndexLocked: index.json merged with what's
// actually on disk. caller holds audioCacheMu.
func loadAudioCacheIndexLocked(cfg *config.Config) *audioCacheIndex {
	idx := &audioCacheIndex{Entries: map[string]*audioCacheEntry{}}
	if b, err := os.ReadFile(filepath.Join(
		audioCacheDir(cfg), "index.json")); err == nil {
		_ = json.Unmarshal(b, idx)
		if idx.Entries == nil {
			idx.Entries = map[string]*audioCacheEntry{}
		}
	}
	files, _ := filepath.Glob(filepath.Join(audioCacheDir(cfg), "*.mp3"))
	onDisk := map[string]bool{}
	for _, f := range files {
		key := strings.TrimSuffix(filepath.Base(f), ".mp3")
		onDisk[key] = true
		fi, err := os.Stat(f)
		if err != nil {
			continue
		}
		e := idx.Entries[key]
		if e == nil {
			// legacy pre-index file: adopt, mtime = recency
			e = &audioCacheEntry{
				CachedAt:     fi.ModTime().Unix(),
				LastPlayedAt: fi.ModTime().Unix(),
			}
			idx.Entries[key] = e
		}
		e.Bytes = fi.Size()
	}
	for key, e := range idx.Entries {
		if !onDisk[key] && !e.Pinned {
			delete(idx.Entries, key)
		}
		// pinned-but-missing stays: pin intent survives a
		// deleted file and re-downloads on next pin/play.
	}
	return idx
}

func saveAudioCacheIndexLocked(cfg *config.Config, idx *audioCacheIndex) {
	dir := audioCacheDir(cfg)
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return
	}
	b, err := json.MarshalIndent(idx, "", " ")
	if err != nil {
		return
	}
	tmp := filepath.Join(dir, "index.json.tmp")
	if os.WriteFile(tmp, b, 0o644) == nil {
		_ = os.Rename(tmp, filepath.Join(dir, "index.json"))
	}
}

// evictAudioCacheLocked: LRU over unpinned entries until
// unpinned bytes fit the cap. pinned never evicted and do
// not count against the auto-cache cap. returns evicted keys.
func evictAudioCacheLocked(cfg *config.Config, idx *audioCacheIndex) []string {
	var total int64
	var unpinned []string
	for key, e := range idx.Entries {
		if e.Pinned {
			continue
		}
		total += e.Bytes
		unpinned = append(unpinned, key)
	}
	if total <= cfg.StreamCacheMaxBytes() {
		return nil
	}
	// least-recently-played first; plays break ties toward
	// keeping frequent tracks (shared recent/frequent policy)
	sort.Slice(unpinned, func(i, j int) bool {
		a, b := idx.Entries[unpinned[i]], idx.Entries[unpinned[j]]
		if a.LastPlayedAt != b.LastPlayedAt {
			return a.LastPlayedAt < b.LastPlayedAt
		}
		return a.Plays < b.Plays
	})
	var evicted []string
	for _, key := range unpinned {
		if total <= cfg.StreamCacheMaxBytes() {
			break
		}
		_ = os.Remove(filepath.Join(audioCacheDir(cfg), key+".mp3"))
		total -= idx.Entries[key].Bytes
		delete(idx.Entries, key)
		evicted = append(evicted, key)
	}
	return evicted
}

// audioCacheRegister: a tee/download completed. records the
// entry (preserving pin/plays), then evicts to cap.
func audioCacheRegister(cfg *config.Config, t player.Track, bytes int64) {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	idx := loadAudioCacheIndexLocked(cfg)
	key := audioCacheKey(t.AudioURL)
	now := time.Now().Unix()
	e := idx.Entries[key]
	if e == nil {
		e = &audioCacheEntry{CachedAt: now}
		idx.Entries[key] = e
	}
	e.URL, e.TrackID, e.Title = t.AudioURL, t.ID, t.Title
	e.Bytes = bytes
	e.LastPlayedAt = now
	evictAudioCacheLocked(cfg, idx)
	saveAudioCacheIndexLocked(cfg, idx)
	invalidateAudioCacheSnapLocked()
}

// audioCacheTouch: cache hit served a play.
func audioCacheTouch(cfg *config.Config, audioURL string) {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	idx := loadAudioCacheIndexLocked(cfg)
	if e := idx.Entries[audioCacheKey(audioURL)]; e != nil {
		e.Plays++
		e.LastPlayedAt = time.Now().Unix()
		saveAudioCacheIndexLocked(cfg, idx)
		invalidateAudioCacheSnapLocked()
	}
}

// audioCacheLookup: entry for a url, nil if not cached.
// a pinned entry with no file reports Bytes 0.
func audioCacheLookup(cfg *config.Config, audioURL string) *audioCacheEntry {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	audioCacheSnapshotLocked(cfg)
	if e, ok := audioCacheSnap.entries[audioCacheKey(audioURL)]; ok {
		cp := e
		return &cp
	}
	return nil
}

// audioCacheSetPinned flips the pin. pinning a track that is
// not on disk records intent; the caller kicks the download.
func audioCacheSetPinned(cfg *config.Config, t player.Track, pinned bool) *audioCacheEntry {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	idx := loadAudioCacheIndexLocked(cfg)
	key := audioCacheKey(t.AudioURL)
	e := idx.Entries[key]
	if e == nil {
		e = &audioCacheEntry{CachedAt: time.Now().Unix()}
		idx.Entries[key] = e
	}
	e.URL, e.TrackID, e.Title = t.AudioURL, t.ID, t.Title
	e.Pinned = pinned
	if !pinned {
		// unpinning returns it to the LRU pool; evict now
		// if that puts the cache over cap
		evictAudioCacheLocked(cfg, idx)
	}
	saveAudioCacheIndexLocked(cfg, idx)
	invalidateAudioCacheSnapLocked()
	if cur := idx.Entries[key]; cur != nil {
		cp := *cur
		return &cp
	}
	return nil
}

// audioCachePrune: startup sweep -- drop stale .part files,
// adopt legacy files, evict to cap. safe when cache is off
// (pinned files still bounded by nothing, unpinned legacy
// files still get capped).
func audioCachePrune(cfg *config.Config) {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	parts, _ := filepath.Glob(filepath.Join(audioCacheDir(cfg), "*.part"))
	for _, p := range parts {
		_ = os.Remove(p)
	}
	idx := loadAudioCacheIndexLocked(cfg)
	evictAudioCacheLocked(cfg, idx)
	saveAudioCacheIndexLocked(cfg, idx)
	invalidateAudioCacheSnapLocked()
}

type audioCacheStats struct {
	Enabled     bool  `json:"enabled"`
	Tracks      int   `json:"tracks"`
	Pinned      int   `json:"pinned"`
	Bytes       int64 `json:"bytes"`
	PinnedBytes int64 `json:"pinned_bytes"`
	MaxBytes    int64 `json:"max_bytes"`
	TrackMax    int64 `json:"track_max_bytes"`
}

func audioCacheStatsOf(cfg *config.Config) audioCacheStats {
	audioCacheMu.Lock()
	defer audioCacheMu.Unlock()
	audioCacheSnapshotLocked(cfg)
	st := audioCacheSnap.stats
	// enabled/caps are config, not disk state: always fresh
	st.Enabled = cfg.StreamCache
	st.MaxBytes = cfg.StreamCacheMaxBytes()
	st.TrackMax = cfg.StreamCacheTrackMaxBytes()
	return st
}

// downloadPinnedTrack: explicit download for a pin whose file
// is not on disk yet. whole-file GET to .part, rename on
// clean EOF, register. bypasses the per-track auto cap --
// pinning is an explicit user choice. runs on its own
// goroutine; failure leaves the pin intent in the index.
func downloadPinnedTrack(cfg *config.Config, t player.Track) {
	path := streamCachePath(cfg, t.AudioURL)
	if _, err := os.Stat(path); err == nil {
		return
	}
	req, err := http.NewRequest("GET", t.AudioURL, nil)
	if err != nil {
		return
	}
	req.Header.Set("User-Agent", streamUserAgent())
	resp, err := (&http.Client{
		Transport: streamTransportFor(cfg)}).Do(req)
	if err != nil {
		Log(cfg, "audio cache pin download failed: "+err.Error())
		return
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		Log(cfg, "audio cache pin download: http "+
			resp.Status+" for "+t.Title)
		return
	}
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return
	}
	f, err := os.Create(path + ".part")
	if err != nil {
		return
	}
	n, err := io.Copy(f, resp.Body)
	f.Close()
	if err != nil {
		_ = os.Remove(path + ".part")
		Log(cfg, "audio cache pin download failed: "+err.Error())
		return
	}
	if err := os.Rename(path+".part", path); err != nil {
		_ = os.Remove(path + ".part")
		return
	}
	audioCacheRegister(cfg, t, n)
	Log(cfg, "audio cache pinned download complete: "+t.Title)
}

// cacheableTrack: station radio is an endless stream, never
// a cacheable track (pre-cap, stream_cache + station mode
// grew a .part forever).
func cacheableTrack(t player.Track) bool {
	return strings.Contains(t.AudioURL, "://") &&
		t.ID != "station:radio" &&
		!strings.HasSuffix(
			strings.SplitN(t.AudioURL, "?", 2)[0], "/radio.mp3")
}
