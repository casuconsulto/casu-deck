package daemon

// station announcer contract, controller half (oz dec 17 2026
// 00:51 cst; spec: player docs/radio-stream.md "station
// announcer contract", mirrored in assets/station.js).
//
// stream mode: this daemon is a controller + display for the
// server-side station, never a second realtime source.
// next/prev/play-track (and queue-play) POST a queue intent to
// /player/radio/queue and do NOT skip locally -- not even when
// the POST fails. the server crossfades+announces+switches,
// then advertises the completed switch in GET /player/radio.json
// (current/next/phase/switch_id), which we poll ~1s; only that
// advertisement updates the now-playing display. entering stream
// mode stops the local decks and suppresses heartbeat/play-count
// (the station owns /now; a stale local heartbeat would fight
// it). direct mode is the existing player, untouched.
//
// mode persists in laplaya-remote.ini [player] mode (written,
// like [audio] eq_json; default direct -- desktop is oz's dj
// deck until he flips it). verb: station-mode {mode}.

import (
	"fmt"
	"math/rand"
	"strings"
	"time"

	"laplaya/internal/player"
)

type stationTrack struct {
	ID        string
	Title     string
	Artist    string
	Position  float64
	Duration  float64
	IsPlaying bool
	StartedAt string
}

type stationState struct {
	Phase         string // off-air|idle|playing|paused|announcing|crossfading|unknown-ish verbatim
	Current       *stationTrack
	Next          *stationTrack
	PendingAction string
	PendingIntent string
	SwitchID      string // normalized; "" = server didn't send one
	UpdatedAt     string
	Error         string // last poll/intent failure, display-honest
	FetchedAt     time.Time
}

func (s *stationState) switching() bool {
	return s != nil && (s.Phase == "announcing" || s.Phase == "crossfading")
}

func stationStr(m map[string]any, keys ...string) string {
	for _, k := range keys {
		if v, ok := m[k].(string); ok && v != "" {
			return v
		}
	}
	return ""
}

func stationNum(m map[string]any, k string) float64 {
	if v, ok := m[k].(float64); ok {
		return v
	}
	return 0
}

func parseStationTrack(raw any) *stationTrack {
	m, ok := raw.(map[string]any)
	if !ok {
		return nil
	}
	t := &stationTrack{
		ID:        stationStr(m, "track_id", "id"),
		Title:     stationStr(m, "title"),
		Artist:    stationStr(m, "artist"),
		Position:  stationNum(m, "position"),
		Duration:  stationNum(m, "duration"),
		StartedAt: stationStr(m, "started_at"),
	}
	t.IsPlaying, _ = m["is_playing"].(bool)
	if t.ID == "" && t.Title == "" {
		return nil
	}
	return t
}

// parseStationState: radio.json, defensively (aliases
// current_track/next_track, state for phase, flat /now shape).
// unknown phases survive verbatim-ish; only
// announcing/crossfading mean switching. mirrors station.js.
func parseStationState(d map[string]any) *stationState {
	if d == nil {
		return nil
	}
	s := &stationState{FetchedAt: time.Now()}
	s.Current = parseStationTrack(d["current"])
	if s.Current == nil {
		s.Current = parseStationTrack(d["current_track"])
	}
	flat := false
	if s.Current == nil {
		s.Current = parseStationTrack(d["track"])
		flat = s.Current != nil
	}
	if flat {
		s.Current.IsPlaying, _ = d["is_playing"].(bool)
		s.Current.Position = stationNum(d, "position")
		s.Current.Duration = stationNum(d, "duration")
		s.Current.StartedAt = stationStr(d, "started_at")
	}
	s.Next = parseStationTrack(d["next"])
	if s.Next == nil {
		s.Next = parseStationTrack(d["next_track"])
	}
	if p, ok := d["pending"].(map[string]any); ok {
		s.PendingAction = stationStr(p, "action")
		s.PendingIntent = stationStr(p, "intent_id", "id")
	}
	switch v := d["switch_id"].(type) {
	case float64:
		s.SwitchID = fmt.Sprintf("%v", v)
	case string:
		s.SwitchID = v
	}
	s.UpdatedAt = stationStr(d, "updated_at")
	phase := strings.ToLower(strings.ReplaceAll(
		stationStr(d, "phase", "state"), "_", "-"))
	stale, _ := d["stale"].(bool)
	if phase == "" {
		switch {
		case stale || s.Current == nil:
			phase = "off-air"
		case s.Current.IsPlaying:
			phase = "playing"
		default:
			phase = "paused"
		}
	}
	if stale && phase == "playing" {
		phase = "off-air"
	}
	s.Phase = phase
	return s
}

// stationSwitchComplete: phase left announcing/crossfading, or
// switch_id / current track changed. this event -- not the
// intent ack -- updates the local display.
func stationSwitchComplete(prev, next *stationState) bool {
	if prev == nil || next == nil {
		return false
	}
	if prev.switching() && !next.switching() {
		return true
	}
	if prev.SwitchID != "" && next.SwitchID != "" &&
		prev.SwitchID != next.SwitchID {
		return true
	}
	return prev.Current != nil && next.Current != nil &&
		prev.Current.ID != "" && next.Current.ID != "" &&
		prev.Current.ID != next.Current.ID
}

func stationTrackLabel(t *stationTrack) string {
	if t == nil {
		return ""
	}
	if t.Artist != "" {
		return t.Title + " -- " + t.Artist
	}
	return t.Title
}

// stationLabel: the readout line. current stays now-playing
// through announce/crossfade; phase + next ride along.
func stationLabel(s *stationState) string {
	if s == nil || s.Phase == "off-air" || s.Current == nil {
		if s != nil && s.switching() && s.Next != nil {
			return s.Phase + " -- up next: " + stationTrackLabel(s.Next)
		}
		return "off air -- oz is not playing"
	}
	cur := stationTrackLabel(s.Current)
	switch s.Phase {
	case "announcing":
		next := stationTrackLabel(s.Next)
		if next == "" {
			next = "…"
		}
		return "announcing -- up next: " + next + " · now: " + cur
	case "crossfading":
		next := stationTrackLabel(s.Next)
		if next == "" {
			next = "…"
		}
		return "crossfading to " + next + " · now: " + cur
	case "paused":
		return "paused -- " + cur
	case "playing", "idle":
		return "live -- " + cur
	default:
		return s.Phase + " -- " + cur
	}
}

// stationIntentError: every failure ends the same -- nothing
// skipped locally, the station keeps playing.
func stationIntentError(status int) string {
	switch {
	case status == 401 || status == 403:
		return "station refused the skip -- log in as oz (options) to control the station"
	case status == 404 || status == 501:
		return "station queue not live yet -- skip not sent, nothing skipped locally"
	case status == 409:
		return "station refused the skip (already switching, or next/previous unknown) -- nothing skipped locally"
	case status == 503:
		// server may offer fallback:"local"; stream mode never
		// skips realtime (oz dec 17), so we refuse it plainly.
		return "station announcer unavailable -- skip not sent, nothing skipped locally (stream mode never realtime)"
	case status == 0:
		return "station unreachable -- skip not sent, nothing skipped locally"
	default:
		return fmt.Sprintf(
			"station skip failed (http %d) -- nothing skipped locally", status)
	}
}

func stationTrackSnapshot(t *stationTrack) any {
	if t == nil {
		return nil
	}
	return map[string]any{
		"track_id": t.ID, "title": t.Title, "artist": t.Artist,
		"position": t.Position, "duration": t.Duration,
		"is_playing": t.IsPlaying, "started_at": t.StartedAt,
	}
}

// stationSnapshot: status.station for wpf. nil in direct mode
// with no poll yet; mode itself rides status.mode always.
func stationSnapshot(st *state) any {
	s := st.station
	if s == nil {
		return nil
	}
	return map[string]any{
		"phase": s.Phase, "label": stationLabel(s),
		"current":        stationTrackSnapshot(s.Current),
		"next":           stationTrackSnapshot(s.Next),
		"pending_action": s.PendingAction,
		"switch_id":      s.SwitchID,
		"error":          s.Error,
		"updated_at":     s.UpdatedAt,
	}
}

func (rt *runtime) streamMode() bool { return rt.st.mode == "stream" }

// setStationMode flips direct<->stream. entering stream stops
// local playback (decks, auto-advance, heartbeat all key off
// st.playing / streamMode) and starts polling the station;
// leaving keeps the local queue exactly where it was, paused.
func (rt *runtime) setStationMode(mode string) {
	cfg, st := rt.cfg, rt.st
	if mode != "stream" && mode != "direct" {
		rt.setMessage("station-mode: mode must be stream or direct")
		return
	}
	if st.mode == mode {
		if mode == "stream" {
			rt.requestStation()
		}
		return
	}
	st.mode = mode
	cfg.WriteINI("player", "mode", mode)
	if mode == "stream" {
		st.loadGen++ // invalidate in-flight stream open
		st.loading, st.buffering, st.fading = false, false, false
		st.hasPendingSeek = false
		rt.mixer.StopDeck(0)
		rt.mixer.StopDeck(1)
		st.playing = false
		st.stopped = true
		rt.mixer.SetPlaying(false)
		rt.setMessage("stream mode -- following the station; " +
			"skip sends a queue intent (announce + crossfade), never instant")
		rt.requestStation()
	} else {
		rt.setMessage("direct mode -- local queue, instant skip")
	}
	Log(cfg, "player mode: "+mode)
}

// requestStation polls radio.json async, single-flight. a
// 404/501 (server side not landed yet) degrades to /now for the
// readout -- display only; skip stays intent-only either way.
func (rt *runtime) requestStation() {
	if rt.st.stationPolling {
		return
	}
	rt.st.stationPolling = true
	rt.st.stationPolledAt = time.Now()
	snap := rt.snap.Load()
	fetch := rt.stationFetcher
	rt.guard("station-poll", func() {
		var status int
		var data map[string]any
		var err error
		if fetch != nil {
			status, data, err = fetch()
		} else {
			status, data, err = apiCall(snap, apiTimeoutFor(snap),
				"GET", "/api/player/radio.json", nil)
			if err == nil && (status == 404 || status == 501) {
				status, data, err = apiCall(snap, apiTimeoutFor(snap),
					"GET", "/api/player/now", nil)
			}
		}
		rt.events <- event{kind: "station", status: status,
			station: data, err: err}
	})
}

func (rt *runtime) handleStationEvent(ev event) {
	st := rt.st
	st.stationPolling = false
	if ev.err != nil || ev.status != 200 {
		if st.station == nil {
			st.station = &stationState{Phase: "unknown"}
		}
		if ev.err != nil {
			st.station.Error = "station poll failed: " + ev.err.Error()
		} else {
			st.station.Error = fmt.Sprintf(
				"station poll http %d (radio.json)", ev.status)
		}
		return
	}
	next := parseStationState(ev.station)
	if next == nil {
		return
	}
	prev := st.station
	st.station = next
	if stationSwitchComplete(prev, next) && next.Current != nil {
		// the advertised switch landed: display flips now
		rt.setMessage("station switched -- " +
			stationTrackLabel(next.Current))
	}
}

// sendStationIntent POSTs the queue intent async. target, when
// known locally (queue next/prev, play-track), rides as explicit
// next_track_id -- it wins over the server resolving action
// next/prev from heartbeat/history. the ack (200/202) means
// queued, not switched; phase/display come from radio.json.
func (rt *runtime) sendStationIntent(action string, target *player.Track) {
	st := rt.st
	if st.station.switching() {
		rt.setMessage("station is " + st.station.Phase +
			" -- skip already in flight, wait for the switch")
		return
	}
	if st.stationSending {
		rt.setMessage("skip already sending to the station…")
		return
	}
	st.stationSending = true
	rt.setMessage("sending " + action + " to the station…")
	snap := rt.snap.Load()
	poster := rt.stationPoster
	body := map[string]any{"action": action, "origin": "desktop"}
	if target != nil {
		body["track_id"] = target.ID
		body["next_track_id"] = target.ID
		body["title"] = target.Title
		body["next_title"] = target.Title
		body["next_artist"] = target.Artist
	}
	if cur := st.current(); cur != nil {
		body["current_track_id"] = cur.ID
	}
	if st.station != nil && st.station.Current != nil {
		body["current_track_id"] = st.station.Current.ID
		body["position_s"] = st.station.Current.Position
	}
	if snap.Token != "" {
		body["token"] = snap.Token
	}
	rt.guard("station-intent", func() {
		var status int
		var data map[string]any
		var err error
		if poster != nil {
			status, data, err = poster(body)
		} else {
			status, data, err = apiCall(snap, apiTimeoutFor(snap),
				"POST", "/api/player/radio/queue", body)
		}
		rt.events <- event{kind: "station-intent", status: status,
			err: err, title: action, station: data}
	})
}

func (rt *runtime) handleStationIntentEvent(ev event) {
	rt.st.stationSending = false
	if ev.err != nil {
		rt.setMessage(stationIntentError(0))
		Log(rt.cfg, "station intent "+ev.title+" failed: "+ev.err.Error())
		return
	}
	if ev.status != 200 && ev.status != 202 {
		msg := stationIntentError(ev.status)
		if detail := stationStr(ev.station, "error"); detail != "" {
			msg += " (" + detail + ")"
		}
		rt.setMessage(msg)
		Log(rt.cfg, fmt.Sprintf("station intent %s -> http %d",
			ev.title, ev.status))
		return
	}
	rt.setMessage("skip queued -- station will announce + crossfade")
	rt.requestStation()
}

// stationIntercept: in stream mode, transport verbs become
// station intents (or honest refusals) instead of realtime
// local playback. origin "station" executes locally -- that is
// the server's switch-complete instruction, by contract.
// returns (response, handled).
func (rt *runtime) stationIntercept(c Cmd, a map[string]any) (map[string]any, bool) {
	if !rt.streamMode() || c.Origin == "station" {
		return nil, false
	}
	st := rt.st
	ok := func() (map[string]any, bool) {
		return map[string]any{"ok": true, "message": st.message}, true
	}
	switch c.Cmd {
	case "next":
		// explicit target from the local queue when known;
		// bare action (server resolves heartbeat next) when
		// the queue is empty / source is another session.
		var target *player.Track
		if len(st.queue) > 0 {
			n := player.ResolveNext(len(st.queue), st.index,
				st.repeat, st.shuffle, rand.Float64())
			if n < 0 || n == st.index {
				rt.setMessage(nextFeedback(
					len(st.queue), st.index, st.repeat))
				return ok()
			}
			target = &st.queue[n]
		}
		rt.sendStationIntent("next", target)
		return ok()
	case "prev":
		var target *player.Track
		if st.index > 0 && st.index < len(st.queue) {
			target = &st.queue[st.index-1]
		}
		rt.sendStationIntent("prev", target)
		return ok()
	case "play-track":
		id, _ := a["track_id"].(string)
		if id == "" {
			return map[string]any{"ok": false,
				"error": "play-track: track_id required"}, true
		}
		title, _ := a["title"].(string)
		target := &player.Track{ID: id, Title: title}
		if t, found := st.library[id]; found {
			target = &t
		}
		rt.sendStationIntent("play-track", target)
		return ok()
	case "queue-play", "play-index":
		f, isNum := a["index"].(float64)
		i := int(f)
		if !isNum || i < 0 || i >= len(st.queue) {
			return map[string]any{"ok": false,
				"error": "queue-play: index out of range"}, true
		}
		t := st.queue[i]
		rt.sendStationIntent("play-track", &t)
		return ok()
	case "queue", "playlist-load", "play-playlist", "playlist",
		"queue-build", "m3u-load":
		rt.setMessage("stream mode -- the queue is the station's; " +
			"play-track asks the station, or flip to direct to load locally")
		return ok()
	case "play", "pause", "toggle", "seek", "stop":
		rt.setMessage("stream mode -- the station controls playback; " +
			"next/prev send a queue intent, direct mode for local control")
		return ok()
	}
	return nil, false
}

// playPlaylistCmd: the owed desktop half of tcpbot :music
// playlist start (player docs/radio-stream.md). remote
// play-playlist / playlist {playlist_id, title|name, shuffle}
// resolves like playlist-load: sys: ids locally, else
// GET /player/playlist?id=, replace queue, play. in stream
// mode stationIntercept refuses it before here (the station's
// queue is the server's to load).
func (rt *runtime) playPlaylistCmd(a map[string]any) map[string]any {
	st := rt.st
	id, _ := a["playlist_id"].(string)
	if id == "" {
		id, _ = a["id"].(string)
	}
	if id == "" {
		return map[string]any{"ok": false,
			"error": "play-playlist: playlist_id required"}
	}
	shuffle, _ := a["shuffle"].(bool)
	if strings.HasPrefix(id, "sys:") {
		sp := findSystemPlaylist(st.library, id)
		if sp == nil {
			rt.setMessage("play-playlist: unknown system playlist: " + id)
			return map[string]any{"ok": false, "error": st.message}
		}
		tracks := append([]player.Track{}, sp.Tracks...)
		if shuffle {
			rand.Shuffle(len(tracks), func(i, j int) {
				tracks[i], tracks[j] = tracks[j], tracks[i]
			})
		}
		rt.replaceQueue(tracks, sp.Name, true, 0)
		return rt.queueSnapshot()
	}
	name, _ := a["title"].(string)
	if name == "" {
		name, _ = a["name"].(string)
	}
	if name == "" {
		name = id
	}
	rt.setMessage("loading playlist " + name + "…")
	rt.requestPlaylistLoad(id, shuffle, true, false, false)
	return map[string]any{"ok": true, "message": st.message}
}
