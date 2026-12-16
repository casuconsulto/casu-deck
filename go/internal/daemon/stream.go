package daemon

// streaming media (oz dec 14 2026): tracks play from a
// progressive http body with range-restart seek, not a local
// download. cache is opt-in ([audio] stream_cache=1, default
// off): while streaming from byte 0 the body tees to a cache
// file in the background; a completed cache file serves later
// plays locally. partial cache (seek/stop/next) is discarded.

import (
	"crypto/sha256"
	"encoding/hex"
	"fmt"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"time"

	"laplaya/internal/audio"
	"laplaya/internal/config"
	"laplaya/internal/player"
)

// streamClient: no total timeout (a stream legitimately lasts
// the whole track); header wait bounded, body stalls surface as
// buffering state and unblock on close.
// [config] stream_timeout_secs bounds the header wait
// (default 10); body has no total timeout.
func streamTransportFor(cfg *config.Config) *http.Transport {
	return &http.Transport{
		DialContext:         transport.DialContext,
		TLSHandshakeTimeout: 5 * time.Second,
		ResponseHeaderTimeout: time.Duration(
			cfg.StreamTimeoutSecsEffective()) * time.Second,
		MaxIdleConnsPerHost: 4,
	}
}

func streamCachePath(cfg *config.Config, audioURL string) string {
	sum := sha256.Sum256([]byte(audioURL))
	return filepath.Join(cfg.CacheDir, "stream-cache",
		hex.EncodeToString(sum[:8])+".mp3")
}

// cachingReader tees a byte-0 stream body to <path>.part,
// renaming to path on clean EOF. close before EOF discards.
type cachingReader struct {
	rc   io.ReadCloser
	f    *os.File
	path string
	mu   sync.Mutex
	done bool
}

func (c *cachingReader) Read(p []byte) (int, error) {
	n, err := c.rc.Read(p)
	c.mu.Lock()
	defer c.mu.Unlock()
	if c.done {
		return n, err
	}
	if n > 0 {
		if _, werr := c.f.Write(p[:n]); werr != nil {
			c.abandonLocked()
			return n, err
		}
	}
	if err == io.EOF {
		c.done = true
		c.f.Close()
		_ = os.Rename(c.path+".part", c.path)
	} else if err != nil {
		c.abandonLocked()
	}
	return n, err
}

func (c *cachingReader) abandonLocked() {
	c.done = true
	c.f.Close()
	_ = os.Remove(c.path + ".part")
}

func (c *cachingReader) Close() error {
	c.mu.Lock()
	if !c.done {
		c.abandonLocked()
	}
	c.mu.Unlock()
	return c.rc.Close()
}

func wrapCache(cfg *config.Config, audioURL string, rc io.ReadCloser) io.ReadCloser {
	path := streamCachePath(cfg, audioURL)
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		return rc
	}
	f, err := os.Create(path + ".part")
	if err != nil {
		return rc
	}
	return &cachingReader{rc: rc, f: f, path: path}
}

// httpOpener: GET with Range for offset>0. servers that ignore
// Range (200) get their body discarded up to the offset --
// streamed discard, still nothing stored. total from
// Content-Range (206) or Content-Length (200), -1 unknown.
func httpOpener(cfg *config.Config, audioURL string) audio.Opener {
	return func(offset int64) (io.ReadCloser, int64, error) {
		req, err := http.NewRequest("GET", audioURL, nil)
		if err != nil {
			return nil, -1, err
		}
		if offset > 0 {
			req.Header.Set("Range", fmt.Sprintf("bytes=%d-", offset))
		}
		resp, err := (&http.Client{
			Transport: streamTransportFor(cfg)}).Do(req)
		if err != nil {
			return nil, -1, fmt.Errorf("GET %s: %w", audioURL, err)
		}
		switch resp.StatusCode {
		case http.StatusOK:
			if offset > 0 {
				if _, err := io.CopyN(io.Discard, resp.Body, offset); err != nil {
					resp.Body.Close()
					return nil, -1, fmt.Errorf("GET %s: range ignored, discard to %d: %w",
						audioURL, offset, err)
				}
			}
			rc := resp.Body
			if cfg.StreamCache && offset == 0 {
				rc = wrapCache(cfg, audioURL, rc)
			}
			return rc, resp.ContentLength, nil
		case http.StatusPartialContent:
			total := int64(-1)
			// Content-Range: bytes <start>-<end>/<total|*>
			if cr := resp.Header.Get("Content-Range"); cr != "" {
				if _, after, ok := strings.Cut(cr, "/"); ok {
					if n, err := strconv.ParseInt(strings.TrimSpace(after), 10, 64); err == nil {
						total = n
					}
				}
			}
			return resp.Body, total, nil
		default:
			resp.Body.Close()
			return nil, -1, fmt.Errorf("GET %s -> http %d", audioURL, resp.StatusCode)
		}
	}
}

// openTrackStream prepares a streaming deck for a track:
// local file, completed stream-cache file, or http stream.
// kind: local | cache | http. runs on the media goroutine.
func openTrackStream(cfg *config.Config, t player.Track) (*audio.Stream, float64, string, error) {
	dur := 0.0
	if t.DurationMS != nil {
		dur = *t.DurationMS / 1000
	}
	if !strings.Contains(t.AudioURL, "://") {
		s, fileDur, err := audio.PrepareFile(t.AudioURL)
		if dur == 0 {
			dur = fileDur
		}
		return s, dur, "local", err
	}
	if cfg.StreamCache {
		if _, err := os.Stat(streamCachePath(cfg, t.AudioURL)); err == nil {
			s, fileDur, err := audio.PrepareFile(streamCachePath(cfg, t.AudioURL))
			if err == nil {
				if dur == 0 {
					dur = fileDur
				}
				return s, dur, "cache", nil
			}
			// corrupt cache: drop it, fall through to http
			_ = os.Remove(streamCachePath(cfg, t.AudioURL))
		}
	}
	s, err := audio.OpenStream(httpOpener(cfg, t.AudioURL), dur)
	return s, dur, "http", err
}
