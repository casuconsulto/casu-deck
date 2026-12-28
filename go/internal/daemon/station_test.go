package daemon

// station announcer contract, controller half (oz dec 17 2026
// 00:51 cst): stream-mode skip sends a queue intent and never
// skips locally -- not on ack, not on failure. display mirrors
// radio.json current/next/phase and flips only on the
// advertised switch-complete. direct mode unchanged.

import (
	"encoding/json"
	"strings"
	"sync"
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
	var bodies []map[string]any
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		nextID, _ := body["next_track_id"].(string)
		nextTitle, _ := body["next_title"].(string)
		got = append(got, body["action"].(string)+"|"+
			nextID+"|"+nextTitle)
		bodies = append(bodies, body)
		return 202, map[string]any{"ok": true}, nil
	}
	// fetcher advertises the station's current track;
	// the test flips it when the switch completes.
	// a stub frozen on A made ack polls re-advertise
	// A after the switch, so whether the local index
	// sat at 0 or 1 depended on poll timing (dec 28
	// 2026 flake, build-go f5272e7 + local repro).
	var fetchMu sync.Mutex
	fetchID, fetchTitle := "suno:a", "A Song"
	rt.stationFetcher = func() (int, map[string]any, error) {
		fetchMu.Lock()
		defer fetchMu.Unlock()
		return 200, map[string]any{"phase": "playing",
			"current": map[string]any{"track_id": fetchID,
				"title": fetchTitle, "artist": "oz", "is_playing": true}}, nil
	}
	setFetchCurrent := func(id, title string) {
		fetchMu.Lock()
		defer fetchMu.Unlock()
		fetchID, fetchTitle = id, title
	}
	rt.setStationMode("stream") // queue-sync + polls radio.json
	// ack + poll race: drain until the poll lands
	for i := 0; i < 5 && (rt.st.station == nil ||
		rt.st.station.Current == nil); i++ {
		applyNextEvent(t, rt)
	}
	if rt.st.station == nil || rt.st.station.Current == nil {
		t.Fatal("station state not applied")
	}
	// entering stream: server adopts local queue first
	if len(got) != 1 || got[0] != "queue-sync||" ||
		queueBodyIDs(t, bodies[0]) != "suno:a,suno:b" ||
		bodies[0]["queue_index"] != 0 {
		t.Fatalf("entering queue-sync: %v %v", got, bodies)
	}

	// next: intent out, local index/queue untouched, display
	// still on A until radio.json advertises the switch
	rt.applyCmd(Cmd{Cmd: "next"})
	applyNextEvent(t, rt) // intent ack
	if len(got) != 2 || got[1] != "next|suno:b|B Song" {
		t.Fatalf("intent: %v", got)
	}
	if queueBodyIDs(t, bodies[1]) != "suno:a,suno:b" ||
		bodies[1]["queue_index"] != 1 {
		t.Fatalf("next queue state: %v", bodies[1])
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
	if len(got) != 2 {
		t.Fatalf("skip during announce must not send: %v", got)
	}

	// switch-complete advertisement flips the display to B;
	// ack polls advertise B from here on
	setFetchCurrent("suno:b", "B Song")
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
	// station is on B (a stale pre-flip poll may have
	// re-advertised A during the ack drain; this
	// advertisement is the station's real current)
	rt.handleStationEvent(event{kind: "station", status: 200,
		station: map[string]any{"phase": "playing",
			"current": map[string]any{"track_id": "suno:b",
				"title": "B Song", "artist": "oz",
				"is_playing": true}}})
	// paused + stopped locally (radio stream open
	// failure sets both): still a local resume,
	// never a station re-queue intent
	rt.st.playing = false
	rt.st.stopped = true
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":1}`)})
	if len(got) != 3 || got[2] != "play-track|suno:a|A Song" {
		t.Fatalf("current queue-play must not intent: %v", got)
	}
	if !rt.st.playing || rt.st.stopped {
		t.Fatal("current queue-play must resume local listening")
	}
	// queue-play on a non-current row still intents
	rt.st.queue = append(rt.st.queue,
		player.Track{ID: "suno:c", Title: "C Song", Artist: "oz"})
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":2}`)})
	applyNextEvent(t, rt)
	if len(got) != 4 || got[3] != "play-track|suno:c|C Song" {
		t.Fatalf("non-current queue-play intent: %v", got)
	}
	if bodies[2]["queue_index"] != 0 || bodies[3]["queue_index"] != 2 {
		t.Fatalf("play-track queue_index: %v %v",
			bodies[2]["queue_index"], bodies[3]["queue_index"])
	}
	// index sits on the station-synced current (B,
	// index 1): queue-play intents never move it
	// locally, only station advertisements do
	if rt.st.index != 1 {
		t.Fatalf("queue-play moved local index in stream mode: %d", rt.st.index)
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

// queueBodyIDs: queue_tracks track_ids joined, for body-shape
// assertions. fails the test when the field is absent/not a
// list (explicitly-empty must still be present).
func queueBodyIDs(t *testing.T, body map[string]any) string {
	t.Helper()
	raw, ok := body["queue_tracks"].([]any)
	if !ok {
		t.Fatalf("queue_tracks missing/not a list: %v", body)
	}
	ids := []string{}
	for _, v := range raw {
		m, _ := v.(map[string]any)
		id, _ := m["track_id"].(string)
		if _, has := m["duration_s"]; !has {
			t.Fatalf("queue_tracks entry lacks duration_s: %v", m)
		}
		ids = append(ids, id)
	}
	return strings.Join(ids, ",")
}

// queue preservation regressions (oz dec 17): local
// [A B C D] index 0, station current A with empty queue +
// advertised next B keeps the whole queue; station queue [X]
// builds up to [A X B C D] and repeated polls are idempotent.
func TestStationQueuePreserveRegressions(t *testing.T) {
	rt := stationRuntime(t) // [A B] index 0
	rt.st.mode = "stream"
	for _, id := range []string{"suno:c", "suno:d"} {
		rt.st.queue = append(rt.st.queue,
			player.Track{ID: id, Title: id, Artist: "oz"})
	}
	ids := func() string {
		out := []string{}
		for _, tr := range rt.st.queue {
			out = append(out, tr.ID)
		}
		return strings.Join(out, ",")
	}
	tr := func(id string) map[string]any {
		return map[string]any{"track_id": id, "title": id,
			"artist": "oz", "is_playing": true}
	}
	ev := func(m map[string]any) {
		rt.handleStationEvent(event{kind: "station", status: 200,
			station: m})
	}
	ev(map[string]any{"phase": "playing", "current": tr("suno:a"),
		"next": tr("suno:b"), "queue": []any{}})
	if ids() != "suno:a,suno:b,suno:c,suno:d" || rt.st.index != 0 {
		t.Fatalf("empty queue + next B cleared queue: %s index=%d",
			ids(), rt.st.index)
	}
	ev(map[string]any{"phase": "playing", "current": tr("suno:a"),
		"queue": []any{tr("suno:x")}})
	if ids() != "suno:a,suno:x,suno:b,suno:c,suno:d" {
		t.Fatalf("station queue [X] merge: %s", ids())
	}
	ev(map[string]any{"phase": "playing", "current": tr("suno:a"),
		"queue": []any{tr("suno:x")}})
	if ids() != "suno:a,suno:x,suno:b,suno:c,suno:d" {
		t.Fatalf("repeated poll not idempotent: %s", ids())
	}
}

// intent body shapes (oz dec 17): every transport/edit intent
// carries flat queue_tracks (full local queue after the
// edit/jump) + queue_index (target/current position).
func TestStationIntentQueueBodies(t *testing.T) {
	rt := stationRuntime(t) // [A B] index 0
	rt.st.queue = append(rt.st.queue,
		player.Track{ID: "suno:c", Title: "C Song", Artist: "oz"})
	rt.st.library["suno:c"] = rt.st.queue[2]
	rt.st.index = 1
	rt.st.mode = "stream"
	var bodies []map[string]any
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		bodies = append(bodies, body)
		return 202, map[string]any{"ok": true}, nil
	}
	rt.stationFetcher = func() (int, map[string]any, error) {
		return 200, map[string]any{"phase": "off-air"}, nil
	}
	send := func(cmd, args string) map[string]any {
		t.Helper()
		before := len(bodies)
		c := Cmd{Cmd: cmd}
		if args != "" {
			c.Args = json.RawMessage(args)
		}
		rt.applyCmd(c)
		applyNextEvent(t, rt)
		if len(bodies) != before+1 {
			t.Fatalf("%s: %d intents sent", cmd, len(bodies)-before)
		}
		return bodies[len(bodies)-1]
	}
	check := func(what string, body map[string]any,
		action, ids string, index int) {
		t.Helper()
		if body["action"] != action ||
			queueBodyIDs(t, body) != ids ||
			body["queue_index"] != index {
			t.Fatalf("%s: action=%v tracks=%s index=%v, want %s %s %d",
				what, body["action"], queueBodyIDs(t, body),
				body["queue_index"], action, ids, index)
		}
	}
	// next from index 1 targets C at 2; local index unmoved
	check("next", send("next", ""), "next",
		"suno:a,suno:b,suno:c", 2)
	// prev targets A at 0
	check("prev", send("prev", ""), "prev",
		"suno:a,suno:b,suno:c", 0)
	// play-track absent D: inserted after current (index 1),
	// queue preserved, queue_index = its position
	rt.st.library["suno:d"] = player.Track{ID: "suno:d",
		Title: "D Song", Artist: "oz"}
	check("play-track", send("play-track", `{"track_id":"suno:d"}`),
		"play-track", "suno:a,suno:b,suno:d,suno:c", 2)
	// queue-play row 3 = C
	check("queue-play", send("queue-play", `{"index":3}`),
		"play-track", "suno:a,suno:b,suno:d,suno:c", 3)
	// queue-add appends, index stays current
	rt.st.library["suno:e"] = player.Track{ID: "suno:e",
		Title: "E Song", Artist: "oz"}
	check("queue-add", send("queue-add", `{"track_id":"suno:e"}`),
		"queue-add", "suno:a,suno:b,suno:d,suno:c,suno:e", 1)
	// queue-next inserts after current, never appends
	rt.st.library["suno:f"] = player.Track{ID: "suno:f",
		Title: "F Song", Artist: "oz"}
	check("queue-next",
		send("queue-add", `{"track_id":"suno:f","next":true}`),
		"queue-next", "suno:a,suno:b,suno:f,suno:d,suno:c,suno:e", 1)
	// playlist replaces queue, index 0 (sys:all sorted by title)
	check("playlist",
		send("playlist-load", `{"playlist_id":"sys:all"}`),
		"playlist",
		"suno:a,suno:b,suno:c,suno:d,suno:e,suno:f", 0)
	// edits sync: remove row 0, move last to 1, clear empty
	check("queue-remove", send("queue-remove", `{"index":0}`),
		"queue-sync", "suno:b,suno:c,suno:d,suno:e,suno:f", 0)
	check("queue-move", send("queue-move", `{"from":4,"to":1}`),
		"queue-sync", "suno:b,suno:f,suno:c,suno:d,suno:e", 0)
	body := send("queue-clear", `{"keep_current":false}`)
	check("queue-clear", body, "queue-sync", "", -1)
	if len(rt.st.queue) != 0 || rt.st.index != -1 {
		t.Fatalf("clear local state: qlen=%d index=%d",
			len(rt.st.queue), rt.st.index)
	}
}

// double-click current queue row resumes (oz dec 17): stream
// mode resumes local listening with no intent/queue mutation.
func TestStreamQueuePlayCurrentResumes(t *testing.T) {
	rt := stationRuntime(t)
	rt.st.mode = "stream"
	rt.st.stationAudio = true
	rt.st.playing = false
	sent := false
	rt.stationPoster = func(map[string]any) (int, map[string]any, error) {
		sent = true
		return 202, nil, nil
	}
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: json.RawMessage(`{"index":0}`)})
	if sent {
		t.Fatal("queue-play current sent a station intent")
	}
	if !rt.st.playing || rt.st.index != 0 || len(rt.st.queue) != 2 {
		t.Fatalf("resume: playing=%v index=%d qlen=%d",
			rt.st.playing, rt.st.index, len(rt.st.queue))
	}
}

// stream queue-sort + multi-select delete sync to station
// (oz dec 17 gap: sort/remove-many landed direct-only).
func TestStreamQueueSortAndRemoveManySync(t *testing.T) {
	rt := stationRuntime(t) // [A B] index 0
	rt.st.queue = append(rt.st.queue,
		player.Track{ID: "suno:c", Title: "C Song", Artist: "oz"})
	rt.st.mode = "stream"
	rt.st.playing = true
	var bodies []map[string]any
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		bodies = append(bodies, body)
		return 202, map[string]any{"ok": true}, nil
	}
	rt.stationFetcher = func() (int, map[string]any, error) {
		return 200, map[string]any{"phase": "off-air"}, nil
	}
	rt.applyCmd(Cmd{Cmd: "queue-sort",
		Args: json.RawMessage(`{"sort":"title:desc"}`)})
	applyNextEvent(t, rt)
	body := bodies[len(bodies)-1]
	if body["action"] != "queue-sync" ||
		queueBodyIDs(t, body) != "suno:c,suno:b,suno:a" ||
		body["queue_index"] != 2 || rt.st.index != 2 {
		t.Fatalf("stream sort sync: tracks=%s index=%v local=%d",
			queueBodyIDs(t, body), body["queue_index"], rt.st.index)
	}
	// remove-many incl. current (protected while playing):
	// C+B go, A stays current, sync carries [A] index 0
	rt.applyCmd(Cmd{Cmd: "queue-remove-many",
		Args: json.RawMessage(`{"indices":[0,1,2]}`)})
	applyNextEvent(t, rt)
	body = bodies[len(bodies)-1]
	if body["action"] != "queue-sync" ||
		queueBodyIDs(t, body) != "suno:a" ||
		body["queue_index"] != 0 {
		t.Fatalf("stream remove-many sync: tracks=%s index=%v",
			queueBodyIDs(t, body), body["queue_index"])
	}
}
