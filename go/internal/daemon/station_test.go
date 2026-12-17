package daemon

// station announcer contract, controller half (oz dec 17 2026
// 00:51 cst): stream-mode skip sends a queue intent and never
// skips locally -- not on ack, not on failure. display mirrors
// radio.json current/next/phase and flips only on the
// advertised switch-complete. direct mode unchanged.

import (
	"encoding/json"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

func stationRuntime(t *testing.T) *runtime {
	t.Helper()
	cfg := &config.Config{API: "https://api.example.test/player",
		Base: "https://example.test", Token: "tok",
		CacheDir: t.TempDir(), Dir: t.TempDir(),
		PollMS: 2000, HeartbeatMS: 5000}
	rt := testRuntime(cfg)
	rt.st.queue = []player.Track{
		{ID: "suno:a", Title: "A Song", Artist: "oz"},
		{ID: "suno:b", Title: "B Song", Artist: "oz"},
	}
	rt.st.index = 0
	rt.st.library["suno:a"] = rt.st.queue[0]
	rt.st.library["suno:b"] = rt.st.queue[1]
	return rt
}

// drain async events until an intent ack lands (a successful
// ack triggers a station poll whose event interleaves), applying
// each. with no intent in flight this drains one poll event.
func applyNextEvent(t *testing.T, rt *runtime) event {
	t.Helper()
	deadline := time.After(2 * time.Second)
	for {
		select {
		case ev := <-rt.events:
			rt.handleEvent(ev)
			if ev.kind == "station-intent" || !rt.st.stationSending {
				// poll events queued behind the ack: drain
				// any already-arrived ones so the next
				// applyCmd starts from a clean channel
				for {
					select {
					case extra := <-rt.events:
						rt.handleEvent(extra)
					default:
						return ev
					}
				}
			}
		case <-deadline:
			t.Fatal("no event")
			return event{}
		}
	}
}

func TestStationParseAndLabel(t *testing.T) {
	s := parseStationState(map[string]any{
		"phase": "announcing",
		"current": map[string]any{"track_id": "suno:a",
			"title": "A Song", "artist": "oz", "is_playing": true},
		"next": map[string]any{"track_id": "suno:b",
			"title": "B Song", "artist": "oz"},
		"pending":   map[string]any{"intent_id": "i1", "action": "next"},
		"switch_id": float64(17),
	})
	if s == nil || !s.switching() || s.SwitchID != "17" ||
		s.PendingAction != "next" {
		t.Fatalf("parse: %+v", s)
	}
	if got := stationLabel(s); !strings.Contains(got, "announcing") ||
		!strings.Contains(got, "up next: B Song") ||
		!strings.Contains(got, "now: A Song") {
		t.Fatalf("label holds current through announce: %q", got)
	}
	// flat /now fallback shape
	now := parseStationState(map[string]any{
		"track":      map[string]any{"track_id": "suno:a", "title": "A Song", "artist": "oz"},
		"is_playing": true, "position": float64(9), "stale": false,
	})
	if now.Phase != "playing" || now.Current.Position != 9 {
		t.Fatalf("flat now: %+v", now)
	}
	stale := parseStationState(map[string]any{
		"track":      map[string]any{"track_id": "suno:a", "title": "A Song"},
		"is_playing": true, "stale": true,
	})
	if stale.Phase != "off-air" {
		t.Fatalf("stale phase: %q", stale.Phase)
	}
	if parseStationState(nil) != nil {
		t.Fatal("nil state must parse nil")
	}
}

func TestStationSwitchComplete(t *testing.T) {
	ann := parseStationState(map[string]any{
		"phase": "announcing", "switch_id": float64(17),
		"current": map[string]any{"track_id": "suno:a", "title": "A"},
		"next":    map[string]any{"track_id": "suno:b", "title": "B"},
	})
	xf := parseStationState(map[string]any{
		"phase": "crossfading", "switch_id": float64(17),
		"current": map[string]any{"track_id": "suno:a", "title": "A"},
		"next":    map[string]any{"track_id": "suno:b", "title": "B"},
	})
	done := parseStationState(map[string]any{
		"phase": "playing", "switch_id": float64(18),
		"current": map[string]any{"track_id": "suno:b", "title": "B"},
	})
	if stationSwitchComplete(ann, xf) {
		t.Fatal("still switching is not complete")
	}
	if !stationSwitchComplete(xf, done) {
		t.Fatal("phase exit + switch_id + track change completes")
	}
	if stationSwitchComplete(done, done) {
		t.Fatal("steady state is not a switch")
	}
}

func TestStreamModeSkipSendsIntentNeverLocal(t *testing.T) {
	rt := stationRuntime(t)
	var got []string
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		got = append(got, body["action"].(string)+"|"+
			body["next_track_id"].(string)+"|"+body["next_title"].(string))
		return 202, map[string]any{"ok": true}, nil
	}
	rt.stationFetcher = func() (int, map[string]any, error) {
		return 200, map[string]any{"phase": "playing",
			"current": map[string]any{"track_id": "suno:a",
				"title": "A Song", "artist": "oz", "is_playing": true}}, nil
	}
	rt.setStationMode("stream") // polls radio.json via the stub
	applyNextEvent(t, rt)
	if rt.st.station == nil || rt.st.station.Current == nil {
		t.Fatal("station state not applied")
	}

	// next: intent out, local index/queue untouched, display
	// still on A until radio.json advertises the switch
	rt.applyCmd(Cmd{Cmd: "next"})
	applyNextEvent(t, rt) // intent ack
	if len(got) != 1 || got[0] != "next|suno:b|B Song" {
		t.Fatalf("intent: %v", got)
	}
	if rt.st.index != 0 || rt.st.playing {
		t.Fatalf("local skip happened: index=%d playing=%v",
			rt.st.index, rt.st.playing)
	}
	snap := statusSnapshot(rt.cfg, rt.st)
	if snap["mode"] != "stream" || snap["title"] != "A Song" {
		t.Fatalf("status mirrors station current: %v %v",
			snap["mode"], snap["title"])
	}
	if !strings.Contains(rt.st.message, "skip queued") {
		t.Fatalf("ack message: %q", rt.st.message)
	}

	// announcing: display holds A, phase + next advertised;
	// another skip is refused while switching
	rt.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "announcing",
			"switch_id": float64(17),
			"current": map[string]any{"track_id": "suno:a",
				"title": "A Song", "artist": "oz", "is_playing": true},
			"next": map[string]any{"track_id": "suno:b",
				"title": "B Song", "artist": "oz"}}})
	snap = statusSnapshot(rt.cfg, rt.st)
	stMap, _ := snap["station"].(map[string]any)
	if snap["title"] != "A Song" || stMap["phase"] != "announcing" {
		t.Fatalf("announcing display: title=%v station=%v",
			snap["title"], stMap)
	}
	rt.applyCmd(Cmd{Cmd: "next"})
	if len(got) != 1 {
		t.Fatalf("skip during announce must not send: %v", got)
	}

	// switch-complete advertisement flips the display to B
	rt.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "playing",
			"switch_id": float64(18),
			"current": map[string]any{"track_id": "suno:b",
				"title": "B Song", "artist": "oz", "is_playing": true}}})
	snap = statusSnapshot(rt.cfg, rt.st)
	if snap["title"] != "B Song" || snap["track_id"] != "suno:b" {
		t.Fatalf("display flips on switch-complete: %v", snap["title"])
	}
	if !strings.Contains(rt.st.message, "station switched") {
		t.Fatalf("switch message: %q", rt.st.message)
	}

	// play-track + queue-play become play-track intents
	rt.applyCmd(Cmd{Cmd: "play-track",
		Args: json.RawMessage(`{"track_id":"suno:a"}`)})
	applyNextEvent(t, rt)
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":1}`)})
	applyNextEvent(t, rt)
	if len(got) != 3 || got[1] != "play-track|suno:a|A Song" ||
		got[2] != "play-track|suno:b|B Song" {
		t.Fatalf("play-track intents: %v", got)
	}
	if rt.st.index != 0 {
		t.Fatal("local index moved in stream mode")
	}

	// transport refusals are honest, nothing plays locally
	for _, verb := range []string{"play", "pause", "toggle", "seek", "stop"} {
		rt.applyCmd(Cmd{Cmd: verb})
		if rt.st.playing {
			t.Fatalf("%s started local playback in stream mode", verb)
		}
		if !strings.Contains(rt.st.message, "stream mode") {
			t.Fatalf("%s message: %q", verb, rt.st.message)
		}
	}
	// heartbeat suppressed: station owns /now
	rt.requestHeartbeat()
	if rt.st.heartbeatPending {
		t.Fatal("heartbeat fired in stream mode")
	}
}

func TestStreamModeIntentFailureNoLocalFallback(t *testing.T) {
	for _, status := range []int{401, 404, 409, 501, 503, 500} {
		rt := stationRuntime(t)
		rt.st.mode = "stream"
		rt.stationPoster = func(map[string]any) (int, map[string]any, error) {
			return status, map[string]any{"error": "detail"}, nil
		}
		rt.applyCmd(Cmd{Cmd: "next"})
		applyNextEvent(t, rt)
		if rt.st.index != 0 || rt.st.playing {
			t.Fatalf("http %d: local fallback skip happened", status)
		}
		if !strings.Contains(rt.st.message, "station") {
			t.Fatalf("http %d message: %q", status, rt.st.message)
		}
	}
	if !strings.Contains(stationIntentError(404), "not live yet") ||
		!strings.Contains(stationIntentError(401), "log in as oz") {
		t.Fatal("error copy")
	}
}

func TestDirectModeSkipUnchanged(t *testing.T) {
	rt := stationRuntime(t)
	sent := false
	rt.stationPoster = func(map[string]any) (int, map[string]any, error) {
		sent = true
		return 200, nil, nil
	}
	rt.applyCmd(Cmd{Cmd: "next"}) // direct: instant local skip
	if sent {
		t.Fatal("direct mode sent a station intent")
	}
	if rt.st.index != 1 || !rt.st.playing {
		t.Fatalf("direct next: index=%d playing=%v",
			rt.st.index, rt.st.playing)
	}
	snap := statusSnapshot(rt.cfg, rt.st)
	if snap["mode"] != "direct" || snap["title"] != "B Song" {
		t.Fatalf("direct status: %v %v", snap["mode"], snap["title"])
	}
	// origin station executes locally even in stream mode
	rt.st.mode = "stream"
	rt.st.playing = false
	rt.applyCmd(Cmd{Cmd: "prev", Origin: "station"})
	if rt.st.index != 0 {
		t.Fatalf("station-origin prev must execute: index=%d", rt.st.index)
	}
}

func TestPlayPlaylistDaemonSide(t *testing.T) {
	rt := stationRuntime(t)
	// sys: resolves locally, replaces queue, plays
	_, resp := rt.applyExec(Cmd{Cmd: "play-playlist",
		Args: json.RawMessage(
			`{"playlist_id":"sys:all","title":"all"}`)})
	if resp["ok"] != true {
		t.Fatalf("sys play-playlist: %v", resp)
	}
	if len(rt.st.queue) != 2 || !rt.st.playing {
		t.Fatalf("queue loaded+playing: %d %v",
			len(rt.st.queue), rt.st.playing)
	}
	// tcpbot alias + name arg, unknown sys id honest failure
	_, resp = rt.applyExec(Cmd{Cmd: "playlist",
		Args: json.RawMessage(
			`{"playlist_id":"sys:nope","name":"nope"}`)})
	if resp["ok"] != false {
		t.Fatalf("unknown sys playlist must fail: %v", resp)
	}
	// missing id
	_, resp = rt.applyExec(Cmd{Cmd: "play-playlist",
		Args: json.RawMessage(`{}`)})
	if resp["ok"] != false {
		t.Fatalf("missing playlist_id must fail: %v", resp)
	}
	// stream mode: refused, no local load
	rt.st.mode = "stream"
	rt.st.playing = false
	before := len(rt.st.queue)
	rt.applyCmd(Cmd{Cmd: "play-playlist",
		Args: json.RawMessage(`{"playlist_id":"sys:all"}`)})
	if rt.st.playing || len(rt.st.queue) != before ||
		!strings.Contains(rt.st.message, "stream mode") {
		t.Fatalf("stream play-playlist must refuse: %q", rt.st.message)
	}
}
