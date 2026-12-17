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
		nextID, _ := body["next_track_id"].(string)
		nextTitle, _ := body["next_title"].(string)
		got = append(got, body["action"].(string)+"|"+
			nextID+"|"+nextTitle)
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
	if rt.st.index != 0 || !rt.st.stationAudio {
		t.Fatalf("local skip / no radio deck: index=%d audio=%v",
			rt.st.index, rt.st.stationAudio)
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

	// play-track becomes a play-track intent; queue-play on
	// the station's current track resumes locally and sends
	// nothing (oz dec 17 13:56 cst: never queue it as new)
	rt.applyCmd(Cmd{Cmd: "play-track",
		Args: json.RawMessage(`{"track_id":"suno:a"}`)})
	applyNextEvent(t, rt)
	// ack poll stub re-advertises A; station is really on B
	rt.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "playing",
			"current": map[string]any{"track_id": "suno:b",
				"title": "B Song", "artist": "oz",
				"is_playing": true}}})
	rt.st.playing = false // paused locally
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":1}`)})
	if len(got) != 2 || got[1] != "play-track|suno:a|A Song" {
		t.Fatalf("current queue-play must not intent: %v", got)
	}
	if !rt.st.playing {
		t.Fatal("current queue-play must resume local listening")
	}
	// queue-play on a non-current row still intents
	rt.st.queue = append(rt.st.queue,
		player.Track{ID: "suno:c", Title: "C Song", Artist: "oz"})
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":2}`)})
	applyNextEvent(t, rt)
	if len(got) != 3 || got[2] != "play-track|suno:c|C Song" {
		t.Fatalf("non-current queue-play intent: %v", got)
	}
	if rt.st.index != 1 {
		t.Fatal("queue-play moved local index off station current")
	}

	// transport = local listening control (oz dec 17 no-sound:
	// stream mode plays radio.mp3; pause is local only)
	rt.applyCmd(Cmd{Cmd: "pause"})
	if rt.st.playing {
		t.Fatal("pause must pause local stream deck")
	}
	rt.applyCmd(Cmd{Cmd: "play"})
	if !rt.st.playing || !rt.st.stationAudio {
		t.Fatal("play must resume station audio")
	}
	rt.applyCmd(Cmd{Cmd: "seek"})
	if !strings.Contains(rt.st.message, "no seek") {
		t.Fatalf("seek message: %q", rt.st.message)
	}
	// queue add + play artist become station intents (dec 17)
	rt.applyCmd(Cmd{Cmd: "queue",
		Args: json.RawMessage(`{"track_id":"suno:b"}`)})
	applyNextEvent(t, rt)
	if !strings.Contains(rt.st.message, "queued on the station") {
		t.Fatalf("queue-add ack: %q", rt.st.message)
	}
	rt.st.library["sc:h1"] = player.Track{ID: "sc:h1",
		Title: "H1", Artist: "888hgc", Source: "soundcloud"}
	rt.applyCmd(Cmd{Cmd: "playlist-load",
		Args: json.RawMessage(
			`{"playlist_id":"sys:artist:888hgc","play":true}`)})
	applyNextEvent(t, rt)
	if !strings.Contains(rt.st.message, "playlist sent") {
		t.Fatalf("play-artist ack: %q", rt.st.message)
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
		if rt.st.index != 0 {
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
	// stream mode: playlist intent to station (oz dec 17)
	rt.st.mode = "stream"
	var actions []string
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		actions = append(actions, body["action"].(string))
		return 202, map[string]any{"ok": true}, nil
	}
	rt.applyCmd(Cmd{Cmd: "play-playlist",
		Args: json.RawMessage(`{"playlist_id":"sys:all"}`)})
	applyNextEvent(t, rt)
	if len(actions) != 1 || actions[0] != "playlist" ||
		!strings.Contains(rt.st.message, "playlist sent") {
		t.Fatalf("stream play-playlist intent: %v %q",
			actions, rt.st.message)
	}
}

// stream queue sync (oz dec 17 13:44 cst): local queue/index
// follow the station current like direct mode; absent track
// inserted after current position, upcoming queue intact.
func TestStreamQueueSync(t *testing.T) {
	rt := stationRuntime(t)
	rt.st.mode = "stream"
	rt.st.listened, rt.st.counted = 42, true
	poll := func(id, title string, pos float64) {
		rt.handleStationEvent(event{kind: "station", status: 200,
			station: map[string]any{"phase": "playing",
				"current": map[string]any{"track_id": id,
					"title": title, "artist": "oz",
					"position": pos, "duration": 200.0,
					"is_playing": true}}})
	}
	// station on B (in queue at 1): index moves, state resets
	poll("suno:b", "B Song", 30)
	if rt.st.index != 1 || rt.st.position != 30 ||
		rt.st.duration != 200 || rt.st.listened != 0 ||
		rt.st.counted {
		t.Fatalf("sync to queued track: index=%d pos=%v dur=%v listened=%v counted=%v",
			rt.st.index, rt.st.position, rt.st.duration,
			rt.st.listened, rt.st.counted)
	}
	// same track again: position drift only, no queue growth
	poll("suno:b", "B Song", 55)
	if rt.st.index != 1 || rt.st.position != 55 ||
		len(rt.st.queue) != 2 {
		t.Fatalf("drift sync: index=%d pos=%v qlen=%d",
			rt.st.index, rt.st.position, len(rt.st.queue))
	}
	// absent track (not in library): inserted after current,
	// built from advertisement, index on it
	poll("suno:z", "Z Song", 5)
	if len(rt.st.queue) != 3 || rt.st.index != 2 ||
		rt.st.queue[2].ID != "suno:z" ||
		rt.st.queue[2].Title != "Z Song" ||
		rt.st.queue[2].DurationMS == nil ||
		*rt.st.queue[2].DurationMS != 200000 {
		t.Fatalf("absent insert: index=%d queue=%+v",
			rt.st.index, rt.st.queue)
	}
	// absent but in library: full library track inserted
	rt.st.library["suno:c"] = player.Track{ID: "suno:c",
		Title: "C Song", Artist: "oz", AudioURL: "https://x/c.mp3"}
	poll("suno:c", "C Song", 0)
	if rt.st.index != 3 || rt.st.queue[3].AudioURL == "" {
		t.Fatalf("library insert: index=%d queue=%+v",
			rt.st.index, rt.st.queue)
	}
	// back to A (earlier in queue): index wraps to it
	poll("suno:a", "A Song", 10)
	if rt.st.index != 0 {
		t.Fatalf("wrap to earlier track: index=%d", rt.st.index)
	}
	// off-air: queue/index untouched
	rt.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "off-air"}})
	if rt.st.index != 0 || len(rt.st.queue) != 4 {
		t.Fatalf("off-air touched queue: index=%d qlen=%d",
			rt.st.index, len(rt.st.queue))
	}
	// direct mode: no sync even if a station event arrives
	rt.st.mode = "direct"
	poll("suno:b", "B Song", 99)
	if rt.st.index != 0 {
		t.Fatalf("direct mode synced: index=%d", rt.st.index)
	}
}

// queue preserved (oz dec 17 13:55 cst): station queue is
// merged into local queue, never replaces it. playing an
// absent track with an empty/minimal station queue keeps
// every local track; missing station tracks build up.
func TestStationQueueTailMirror(t *testing.T) {
	rt := stationRuntime(t) // [A B] index 0
	rt.st.mode = "stream"
	// oz scenario: big local queue, play absent track,
	// station advertises empty queue
	for _, id := range []string{"suno:h1", "suno:h2", "suno:h3"} {
		rt.st.queue = append(rt.st.queue,
			player.Track{ID: id, Title: id})
	}
	ev := func(m map[string]any) {
		rt.handleStationEvent(event{kind: "station", status: 200,
			station: m})
	}
	tr := func(id, title string) map[string]any {
		return map[string]any{"track_id": id, "title": title,
			"artist": "oz", "is_playing": true}
	}
	ids := func() string {
		out := []string{}
		for _, t2 := range rt.st.queue {
			out = append(out, t2.ID)
		}
		return strings.Join(out, ",")
	}
	ev(map[string]any{"phase": "playing",
		"current": tr("suno:chatwoods", "Chat Woods Freestyle"),
		"queue":   []any{}})
	if ids() != "suno:a,suno:chatwoods,suno:b,suno:h1,suno:h2,suno:h3" ||
		rt.st.index != 1 {
		t.Fatalf("queue cleared: %s index=%d", ids(), rt.st.index)
	}
	// station queue with a missing track: builds up after
	// current, local tail intact after it, no duplicates
	ev(map[string]any{"phase": "playing",
		"current": tr("suno:chatwoods", "Chat Woods Freestyle"),
		"queue": []any{tr("suno:new", "New"),
			tr("suno:b", "B Song")}})
	if ids() != "suno:a,suno:chatwoods,suno:new,suno:b,suno:h1,suno:h2,suno:h3" {
		t.Fatalf("merge build-up: %s", ids())
	}
	// jump back to an earlier local track: index moves,
	// queue untouched even with empty station queue
	ev(map[string]any{"phase": "playing",
		"current": tr("suno:h2", "h2"), "queue": []any{}})
	if rt.st.index != 5 || len(rt.st.queue) != 7 {
		t.Fatalf("jump: index=%d len=%d %s",
			rt.st.index, len(rt.st.queue), ids())
	}
	// no queue[]: untouched
	ev(map[string]any{"phase": "playing",
		"current": tr("suno:h2", "h2")})
	if len(rt.st.queue) != 7 {
		t.Fatalf("unknown queue truncated: %s", ids())
	}
}
