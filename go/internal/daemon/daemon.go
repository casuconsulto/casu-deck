// Package daemon: desktop session, go engine. registers
// sid/class/label, polls api commands target=desktop (server
// partitions by session), heartbeats now, counts plays at 30s.
// local control json-lines 127.0.0.1:control_port, identical
// verbs/status to rust (docs/local-protocol.md).
package daemon

import (
	"bufio"
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"math"
	"math/rand"
	"net"
	"net/http"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"time"

	"laplaya/internal/audio"
	"laplaya/internal/config"
	"laplaya/internal/eq"
	"laplaya/internal/player"
)

type Cmd struct {
	Cmd  string          `json:"cmd"`
	Args json.RawMessage `json:"args"`
}

func Log(cfg *config.Config, msg string) {
	line := fmt.Sprintf("[%s] %s\n", time.Now().UTC().Format("2006-01-02T15:04:05.000Z"), msg)
	fmt.Fprint(os.Stderr, line)
	if f, err := os.OpenFile(filepath.Join(cfg.CacheDir, "laplaya-daemon.log"),
		os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o644); err == nil {
		f.WriteString(line)
		f.Close()
	}
}

// API: path written /api/player/...; cfg.API is resolved root.
// exact url in errors, never silent unreachable (oz dec 13).
func API(cfg *config.Config, method, path string, body any) (int, map[string]any, error) {
	suffix := strings.TrimPrefix(path, "/api/player")
	u := cfg.API + suffix
	var rdr io.Reader
	if body != nil {
		b, _ := json.Marshal(body)
		rdr = bytes.NewReader(b)
	}
	req, err := http.NewRequest(method, u, rdr)
	if err != nil {
		return 0, nil, fmt.Errorf("%s %s: %w", method, u, err)
	}
	if body != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	resp, err := (&http.Client{Timeout: 15 * time.Second}).Do(req)
	if err != nil {
		return 0, nil, fmt.Errorf("%s %s: %w", method, u, err)
	}
	defer resp.Body.Close()
	var data map[string]any
	_ = json.NewDecoder(resp.Body).Decode(&data)
	return resp.StatusCode, data, nil
}

// HealthCheck startup: exact url + error surfaced in log/status.
func HealthCheck(cfg *config.Config) error {
	u := cfg.API + "/health"
	resp, err := (&http.Client{Timeout: 10 * time.Second}).Get(u)
	if err != nil {
		return fmt.Errorf("api unreachable: GET %s: %w", u, err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 {
		return fmt.Errorf("api unhealthy: GET %s -> http %d", u, resp.StatusCode)
	}
	Log(cfg, "api health ok: GET "+u+" -> 200")
	return nil
}

func LoadLibrary(cfg *config.Config, force bool) []player.Track {
	cache := filepath.Join(cfg.CacheDir, "data-cache.json")
	stale := force
	if fi, err := os.Stat(cache); err != nil ||
		time.Since(fi.ModTime()) >= time.Duration(cfg.CacheHours)*time.Hour {
		stale = true
	}
	if stale {
		u := cfg.Base + "/data.json"
		resp, err := (&http.Client{Timeout: 60 * time.Second}).Get(u)
		if err != nil {
			Log(cfg, fmt.Sprintf("library sync failed: GET %s: %v", u, err))
		} else {
			b, _ := io.ReadAll(resp.Body)
			resp.Body.Close()
			if len(b) > 0 {
				_ = os.WriteFile(cache, b, 0o644)
			}
		}
	}
	b, err := os.ReadFile(cache)
	if err != nil {
		return nil
	}
	var tracks []player.Track
	_ = json.Unmarshal(b, &tracks)
	return tracks
}

type state struct {
	queue      []player.Track
	index      int
	playing    bool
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
}

func (st *state) current() *player.Track {
	if st.index >= 0 && st.index < len(st.queue) {
		return &st.queue[st.index]
	}
	return nil
}

func heartbeat(cfg *config.Config, st *state) {
	t := st.current()
	if t == nil || cfg.Token == "" {
		return
	}
	status, _, err := API(cfg, "POST", "/api/player/now", map[string]any{
		"track_id": t.ID, "title": t.Title, "artist": t.Artist,
		"is_playing": st.playing,
		"position":   math.Round(st.position*10) / 10,
		"duration":   math.Round(st.duration*10) / 10,
		"started_at": st.startedAt,
		"sid":        cfg.SessionID, "oztoken": cfg.Token,
		"device_class": cfg.SessionClass, "label": cfg.SessionLabel,
		"queue_position": st.index + 1, "queue_total": len(st.queue),
		"shuffle": st.shuffle, "repeat": st.repeat,
	})
	if err != nil {
		st.apiError = err.Error()
		Log(cfg, "heartbeat failed: "+err.Error())
	} else if status != 200 {
		Log(cfg, fmt.Sprintf("heartbeat rejected (%d) POST %s/now", status, cfg.API))
	} else {
		st.apiError = ""
	}
}

func writeStatus(cfg *config.Config, st *state) {
	t := st.current()
	title, artist, id := "", "", ""
	if t != nil {
		title, artist, id = t.Title, t.Artist, t.ID
	}
	q := []map[string]any{}
	for i, tr := range st.queue {
		if i >= 100 {
			break
		}
		q = append(q, map[string]any{"id": tr.ID, "title": tr.Title, "artist": tr.Artist})
	}
	status := map[string]any{
		"ok": true, "daemon": true, "engine": "go",
		"title": title, "artist": artist, "track_id": id,
		"is_playing": st.playing, "stale": false,
		"position": math.Round(st.position*10) / 10,
		"duration": math.Round(st.duration*10) / 10,
		"volume":   st.volume, "muted": st.muted,
		"shuffle": st.shuffle, "repeat": st.repeat,
		"queue_position": st.index + 1, "queue_total": len(st.queue),
		"queue": q, "index": st.index,
		"api_base": cfg.API, "api_error": st.apiError,
		"updated_at": time.Now().UTC().Format("2006-01-02T15:04:05.000Z"),
	}
	b, _ := json.Marshal(status)
	_ = os.WriteFile(filepath.Join(cfg.CacheDir, "laplaya-status.json"), b, 0o644)
}

// ServeLocal: json-lines local protocol, one request per line,
// one {"ok":true} response. identical to rust.
func ServeLocal(ln net.Listener, cmds chan<- Cmd) {
	for {
		conn, err := ln.Accept()
		if err != nil {
			return
		}
		go func(conn net.Conn) {
			defer conn.Close()
			line, _ := bufio.NewReader(conn).ReadString('\n')
			var c Cmd
			if json.Unmarshal([]byte(line), &c) == nil && c.Cmd != "" {
				cmds <- c
			}
			conn.Write([]byte("{\"ok\":true}\n"))
		}(conn)
	}
}

func Run(cfg *config.Config) int {
	cmds := make(chan Cmd, 64)

	// startup health: exact url + error, no silent unreachable
	st := &state{index: -1, volume: 0.8, repeat: "off", xfadeSecs: 4}
	if err := HealthCheck(cfg); err != nil {
		st.apiError = err.Error()
		Log(cfg, err.Error())
		fmt.Fprintln(os.Stderr, err)
	}

	// local control
	ln, err := net.Listen("tcp", fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort))
	if err != nil {
		Log(cfg, fmt.Sprintf("control port %d busy (daemon already running?): %v", cfg.ControlPort, err))
		return 1
	}
	go ServeLocal(ln, cmds)

	// api command poll target=desktop session partition
	go func() {
		for {
			if cfg.Token != "" {
				q := url.Values{
					"oztoken": {cfg.Token}, "sid": {cfg.SessionID},
					"class": {cfg.SessionClass}, "label": {cfg.SessionLabel},
				}
				status, data, err := API(cfg, "GET", "/api/player/command?"+q.Encode(), nil)
				if err != nil {
					Log(cfg, "command poll failed: "+err.Error())
				} else if status == 401 {
					Log(cfg, fmt.Sprintf("command poll 401 GET %s/command: token expired?", cfg.API))
				}
				if arr, ok := data["cmds"].([]any); ok {
					for _, item := range arr {
						if m, ok := item.(map[string]any); ok {
							args, _ := json.Marshal(m["args"])
							if name, ok := m["cmd"].(string); ok {
								cmds <- Cmd{Cmd: name, Args: args}
							}
						}
					}
				}
			}
			time.Sleep(time.Duration(cfg.PollMS) * time.Millisecond)
		}
	}()

	eqState := eq.Default()
	if j := cfg.IniValue("audio", "eq_json"); j != "" {
		_ = json.Unmarshal([]byte(j), &eqState)
	}
	mixer, err := audio.New(eqState)
	if err != nil {
		Log(cfg, "no audio output: "+err.Error())
		return 1
	}
	st.library = map[string]player.Track{}
	for _, t := range LoadLibrary(cfg, false) {
		st.library[t.ID] = t
	}
	st.xfadeOn = cfg.IniValue("audio", "crossfade_on") == "1"
	if v := cfg.IniValue("audio", "crossfade_secs"); v != "" {
		fmt.Sscanf(v, "%f", &st.xfadeSecs)
	}
	Log(cfg, "daemon up: desktop session, go engine, api "+cfg.API)
	writeStatus(cfg, st)

	lastTick := time.Now()
	lastHeartbeat := time.Now()
	lastStatus := time.Now()
	for {
		select {
		case c := <-cmds:
			if apply(cfg, st, mixer, c) {
				Log(cfg, "daemon shutdown via local protocol")
				mixer.SetPlaying(false)
				st.playing = false
				writeStatus(cfg, st)
				return 0
			}
		default:
		}
		now := time.Now()
		dt := now.Sub(lastTick).Seconds()
		lastTick = now
		if st.playing {
			st.position += dt
			st.listened += dt
			if !st.counted && st.listened >= 30 {
				st.counted = true
				if t := st.current(); t != nil {
					status, _, err := API(cfg, "POST", "/api/player/play", map[string]any{
						"track_id": t.ID, "listened_seconds": int(st.listened),
						"sid": cfg.SessionID, "oztoken": cfg.Token,
					})
					if err != nil {
						Log(cfg, "play count failed: "+err.Error())
					} else {
						Log(cfg, fmt.Sprintf("play counted: %s (api %d)", t.Title, status))
					}
				}
			}
			if st.xfadeOn && !st.fading && st.duration > 0 &&
				st.duration-st.position <= st.xfadeSecs &&
				st.repeat != "one" && len(st.queue) > 1 {
				if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
					playIndex(cfg, st, mixer, n)
				}
			}
			if mixer.DeckEnded(st.activeDeck) && st.index >= 0 && !st.fading {
				if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
					playIndex(cfg, st, mixer, n)
				} else {
					st.playing = false
					mixer.SetPlaying(false)
					heartbeat(cfg, st)
				}
			}
		}
		if st.fading {
			t := math.Min(1, now.Sub(st.fadeStart).Seconds()/st.xfadeSecs)
			var g [2]float64
			g[st.fadeOut] = math.Cos(t * math.Pi / 2) // equal-power; rust had cos((1-t)...) = both decks rising
			g[st.activeDeck] = math.Sin(t * math.Pi / 2)
			mixer.SetGains(g[0], g[1])
			if t >= 1 {
				mixer.StopDeck(st.fadeOut)
				st.fading = false
			}
		}
		if now.Sub(lastHeartbeat) >= time.Duration(cfg.HeartbeatMS)*time.Millisecond {
			lastHeartbeat = now
			heartbeat(cfg, st)
		}
		if now.Sub(lastStatus) >= time.Second {
			lastStatus = now
			writeStatus(cfg, st)
		}
		time.Sleep(100 * time.Millisecond)
	}
}

func playIndex(cfg *config.Config, st *state, mixer *audio.Mixer, i int) {
	if i < 0 || i >= len(st.queue) {
		return
	}
	t := st.queue[i]
	st.index = i
	st.startedAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
	st.listened, st.counted, st.position = 0, false, 0
	st.duration = 0
	if t.DurationMS != nil {
		st.duration = *t.DurationMS / 1000
	}
	wasPlaying := st.playing && !st.fading
	inDeck := st.activeDeck
	if wasPlaying && st.xfadeOn {
		inDeck = 1 - st.activeDeck
	}
	// cache-to-file per deck (fade-safe), seek reliable
	path := filepath.Join(cfg.CacheDir, fmt.Sprintf("laplaya-track-%d.mp3", inDeck))
	resp, err := (&http.Client{Timeout: 120 * time.Second}).Get(t.AudioURL)
	downloaded := false
	if err != nil {
		Log(cfg, fmt.Sprintf("media download failed: GET %s: %v", t.AudioURL, err))
	} else {
		b, _ := io.ReadAll(resp.Body)
		resp.Body.Close()
		if len(b) > 0 && os.WriteFile(path, b, 0o644) == nil {
			downloaded = true
		}
	}
	if !downloaded {
		st.playing = false
		mixer.SetPlaying(false)
		writeStatus(cfg, st)
		return
	}
	dur, err := mixer.Load(inDeck, path)
	if err != nil {
		Log(cfg, fmt.Sprintf("media failed: %s (%s): %v", t.Title, t.AudioURL, err))
		st.playing = false
		mixer.SetPlaying(false)
		writeStatus(cfg, st)
		return
	}
	if st.duration == 0 {
		st.duration = dur
	}
	if wasPlaying && st.xfadeOn && st.xfadeSecs > 0 {
		st.fadeOut = st.activeDeck
		st.activeDeck = inDeck
		st.fading = true
		st.fadeStart = time.Now()
		var g [2]float64
		g[st.fadeOut] = 1
		mixer.SetGains(g[0], g[1])
	} else {
		mixer.StopDeck(1 - inDeck)
		st.activeDeck = inDeck
		st.fading = false
		var g [2]float64
		g[inDeck] = 1
		mixer.SetGains(g[0], g[1])
	}
	mixer.SetVolume(st.volume, st.muted)
	mixer.SetPlaying(true)
	st.playing = true
	Log(cfg, fmt.Sprintf("playing: %s -- %s", t.Title, t.Artist))
	heartbeat(cfg, st)
	writeStatus(cfg, st)
}

// apply returns true when daemon should exit (shutdown verb).
func apply(cfg *config.Config, st *state, mixer *audio.Mixer, c Cmd) bool {
	var a map[string]any
	_ = json.Unmarshal(c.Args, &a)
	if a == nil {
		a = map[string]any{}
	}
	num := func(k string) (float64, bool) { v, ok := a[k].(float64); return v, ok }
	boolean := func(k string) (bool, bool) { v, ok := a[k].(bool); return v, ok }
	switch c.Cmd {
	case "shutdown":
		writeStatus(cfg, st)
		return true
	case "set-token":
		// wpf options re-auth / reset-auth without daemon restart.
		tok, _ := a["token"].(string)
		cfg.Token = tok
		cfg.WriteINI("auth", "token", tok)
		if tok == "" {
			Log(cfg, "auth token cleared via local protocol")
		} else {
			Log(cfg, "auth token updated via local protocol")
		}
	case "reload-config":
		// pick up ini edits (api base etc) without restart.
		fresh := config.Load()
		cfg.API, cfg.Base = fresh.API, fresh.Base
		if fresh.Token != "" {
			cfg.Token = fresh.Token
		}
		Log(cfg, "config reloaded, api "+cfg.API)
	case "play":
		st.playing = true
		mixer.SetPlaying(true)
	case "pause":
		st.playing = false
		mixer.SetPlaying(false)
	case "toggle":
		st.playing = !st.playing
		mixer.SetPlaying(st.playing)
	case "stop":
		mixer.StopDeck(0)
		mixer.StopDeck(1)
		st.fading, st.playing, st.position = false, false, 0
		mixer.SetPlaying(false)
	case "next":
		if n := player.ResolveNext(len(st.queue), st.index, st.repeat, st.shuffle, rand.Float64()); n >= 0 {
			playIndex(cfg, st, mixer, n)
		}
	case "prev":
		if st.position > 3 || st.index <= 0 {
			if st.index >= 0 {
				playIndex(cfg, st, mixer, st.index)
			}
		} else {
			playIndex(cfg, st, mixer, st.index-1)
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
			mixer.Seek(st.activeDeck, math.Max(0, target))
			st.position = target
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
		id, _ := a["track_id"].(string)
		if _, ok := st.library[id]; !ok {
			st.library = map[string]player.Track{}
			for _, t := range LoadLibrary(cfg, true) {
				st.library[t.ID] = t
			}
		}
		t, ok := st.library[id]
		if !ok {
			Log(cfg, "unknown track_id: "+id)
			break
		}
		if c.Cmd == "play-track" {
			st.queue = []player.Track{t}
			playIndex(cfg, st, mixer, 0)
		} else if next, _ := boolean("next"); next && st.index >= 0 {
			st.queue = append(st.queue, player.Track{})
			copy(st.queue[st.index+2:], st.queue[st.index+1:])
			st.queue[st.index+1] = t
		} else {
			st.queue = append(st.queue, t)
			if st.index < 0 {
				playIndex(cfg, st, mixer, 0)
			}
		}
	case "eq":
		var s eq.State
		if json.Unmarshal(c.Args, &s) == nil {
			s = s.Sanitized()
			b, _ := json.Marshal(s)
			cfg.WriteINI("audio", "eq_json", string(b))
			mixer.EQ().Set(s)
		}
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
	return false
}
