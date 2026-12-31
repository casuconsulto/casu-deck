package daemon

// station announcer contract, controller half (oz dec 17 2026
// 00:51 cst; spec: player docs/radio-stream.md "station
// announcer contract", mirrored in assets/station.js).
//
// stream mode: this daemon plays radio.mp3 locally (oz dec 17:
// controller-only was no-sound) and is controller + display for
// the server-side station, never a second realtime source.
// next/prev/play-track (and queue-play) POST a queue intent to
// /player/radio/queue and do NOT skip locally -- not even when
// the POST fails. the server crossfades+announces+switches,
// then advertises the completed switch in GET /player/radio.json
// (current/next/phase/switch_id), which we poll ~1s; only that
// advertisement updates the now-playing display and syncs the
// local queue/index to the station current (oz dec 17 13:44:
// absent track inserted, local state maintained like direct).
// entering stream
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
	Queue         []*stationTrack // station queue after current
	QueueKnown    bool            // radio.json carried queue[] (vs /now fallback)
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
		Artist:    renameArtist(stationStr(m, "artist")),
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
	if rawQ, ok := d["queue"].([]any); ok {
		s.QueueKnown = true
		for _, raw := range rawQ {
			if t := parseStationTrack(raw); t != nil && t.ID != "" {
				s.Queue = append(s.Queue, t)
			}
		}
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
	q := []any{}
	for _, t := range s.Queue {
		q = append(q, stationTrackSnapshot(t))
	}
	return map[string]any{
		"phase": s.Phase, "label": stationLabel(s),
		"current":        stationTrackSnapshot(s.Current),
		"next":           stationTrackSnapshot(s.Next),
		"queue":          q,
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
	if mode != "stream" && mode != "direct" &&
		mode != "cast" {
		rt.setMessage("station-mode: mode must be " +
			"stream, direct, or cast")
		return
	}
	prevMode := st.mode
	if st.mode == mode {
		if mode == "stream" {
			if len(st.queue) > 0 {
				rt.sendStationQueueSync()
			}
			rt.requestStation()
			if !st.stationAudio {
				rt.startStationAudio()
			}
		}
		return
	}
	st.mode = mode
	cfg.WriteINI("player", "mode", mode)
	if mode == "cast" {
		// cast mode (oz dec 18 14:29 cst): playback
		// on the tv. from stream: cast the station
		// stream itself. else cast queue from index.
		st.loadGen++
		st.stationAudio = false
		st.loading, st.buffering, st.fading =
			false, false, false
		rt.mixer.StopDeck(0)
		rt.mixer.StopDeck(1)
		rt.mixer.SetPlaying(false)
		if prevMode == "stream" {
			rt.setMessage("cast mode -- station " +
				"stream on the tv")
			rt.applyCast(Cmd{Cmd: "cast-stream"}, nil)
		} else {
			rt.setMessage("cast mode -- queue " +
				"plays on the tv; transport " +
				"controls the tv")
			rt.castQueueFrom(st.index)
		}
	} else if mode == "stream" {
		st.loadGen++ // invalidate in-flight stream open
		st.loading, st.buffering, st.fading = false, false, false
		st.hasPendingSeek = false
		rt.mixer.StopDeck(0)
		rt.mixer.StopDeck(1)
		rt.setMessage("stream mode -- playing the station; " +
			"skip sends a queue intent (announce + crossfade), never instant")
		// server adopts the local queue before the mirror
		// starts merging station state into it (oz dec 17).
		// empty local queue sends nothing: the station may be
		// playing someone else's queue, don't clear it.
		if len(st.queue) > 0 {
			rt.sendStationQueueSync()
		}
		rt.requestStation()
		rt.startStationAudio()
	} else {
		st.loadGen++
		st.stationAudio = false
		st.loading, st.buffering, st.fading = false, false, false
		st.playing, st.stopped = false, true
		rt.mixer.StopDeck(0)
		rt.mixer.StopDeck(1)
		rt.mixer.SetPlaying(false)
		rt.setMessage("direct mode -- local queue, instant skip")
	}
	Log(cfg, "player mode: "+mode)
}

// startStationAudio: radio.mp3 into deck 0 through the normal
// streaming path (eq/volume/analysis all apply). reconnects
// from tick when the deck ends/errors.
func (rt *runtime) startStationAudio() {
	cfg, st := rt.cfg, rt.st
	st.stationAudio = true
	st.playing, st.stopped = true, false
	st.loading, st.buffering = true, true
	st.fading = false
	st.activeDeck = 0
	st.streamKind = "radio"
	st.stationRetryAt = time.Now().Add(5 * time.Second)
	st.loadGen++
	gen := st.loadGen
	snap := rt.snap.Load()
	url := cfg.API + "/radio.mp3"
	rt.guard("media", func() {
		start := time.Now()
		stream, dur, kind, err := openTrackStream(snap, player.Track{
			ID: "station:radio", Title: "la.playa radio",
			AudioURL: url,
		})
		rt.events <- event{kind: "media", gen: gen, index: st.index,
			deck: 0, stream: stream, durSecs: dur, streamKind: kind,
			err: err, dur: time.Since(start)}
	})
	Log(cfg, "station audio: opening "+url)
}

func stationTrackBody(t player.Track) map[string]any {
	body := map[string]any{
		"track_id": t.ID, "title": t.Title, "artist": t.Artist,
		"duration_s": 0.0,
	}
	if t.DurationMS != nil {
		body["duration_s"] = *t.DurationMS / 1000
	}
	return body
}

// attachQueueState: flat queue_tracks + queue_index ride
// every intent (oz dec 17): queue_tracks is the FULL local
// queue after the edit/jump, queue_index the current/target
// position in it, so the server adopts local queue state
// instead of guessing from heartbeat/history. force sends an
// explicitly empty queue_tracks (queue-clear); otherwise an
// empty local queue omits the fields (bare next/prev with no
// local queue must not clear the station's).
func (rt *runtime) attachQueueState(extra map[string]any,
	index int, force bool) {
	if len(rt.st.queue) == 0 && !force {
		return
	}
	list := make([]any, 0, len(rt.st.queue))
	for _, t := range rt.st.queue {
		list = append(list, stationTrackBody(t))
	}
	extra["queue_tracks"] = list
	extra["queue_index"] = index
}

// sendStationTracks: queue-add / queue-next / playlist intents.
// index is the queue_index the server should land on (current
// index for adds, 0 for a fresh playlist).
func (rt *runtime) sendStationTracks(action string,
	tracks []player.Track, label string, index int) {
	if len(tracks) == 0 {
		rt.setMessage("station " + action + ": nothing to queue")
		return
	}
	list := make([]any, 0, len(tracks))
	for _, t := range tracks {
		list = append(list, stationTrackBody(t))
	}
	extra := map[string]any{"tracks": list}
	rt.attachQueueState(extra, index, false)
	rt.sendStationIntentBody(action, extra, label)
}

// sendStationQueueSync: queue edit (remove/clear/move) or
// entering stream mode -- server adopts the local queue as-is,
// explicitly empty after a full clear.
func (rt *runtime) sendStationQueueSync() {
	extra := map[string]any{}
	rt.attachQueueState(extra, rt.st.index, true)
	rt.sendStationIntentBody("queue-sync", extra, "")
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
	rt.syncStationQueue(next)
	if stationSwitchComplete(prev, next) && next.Current != nil {
		// the advertised switch landed: display flips now
		rt.setMessage("station switched -- " +
			stationTrackLabel(next.Current))
	}
}

// syncStationQueue (oz dec 17 13:44 cst): in stream mode the
// local queue mirrors what the station is playing, with the
// same local state direct mode maintains -- index on the
// current track, position/duration tracking the advertisement,
// listened/counted reset on track change. a station track
// absent from the queue is inserted right after the current
// position (library-resolved when known, else built from the
// advertisement) so the upcoming queue survives intact after
// it. ideally the stream only plays what this player queued,
// making this a no-op index move; when another session drives
// the station, local state still follows. queue_version and
// the continuous restore snapshot pick the change up from
// state, no extra plumbing. local listening pause (st.playing)
// is untouched -- that controls the radio.mp3 deck, not the
// station. announcing/crossfading sync to Current (still
// playing); the switch-complete poll moves index to the new
// track. off-air / no current: queue left exactly as-is.
func (rt *runtime) syncStationQueue(next *stationState) {
	st := rt.st
	if !rt.streamMode() || next == nil || next.Current == nil ||
		next.Current.ID == "" || next.Phase == "off-air" {
		return
	}
	cur := next.Current
	if st.restoreBootSync {
		// first advertisement after snapshot restore: exact
		// restored queue order/index stand (oz dec 17 14:04
		// restart completely rebuilt queue). same track =
		// position/duration drift only, no tail merge; a
		// different station current is display state only --
		// never insert/reorder/rebuild, never send an intent
		// to pull the station back. later genuine switches
		// sync normally.
		st.restoreBootSync = false
		if c := st.current(); c != nil && c.ID == cur.ID {
			st.position = cur.Position
			if cur.Duration > 0 {
				st.duration = cur.Duration
				// advertised runtime lands on the queue
				// track (oz dec 21 2026) so its row
				// stops showing --:-- once known
				if c.DurationMS == nil {
					ms := cur.Duration * 1000
					c.DurationMS = &ms
				}
			}
		} else {
			Log(rt.cfg, "stream restore: station current "+
				cur.ID+" differs from restored queue; "+
				"exact queue/index kept, no rebuild")
		}
		return
	}
	if c := st.current(); c != nil && c.ID == cur.ID {
		// already synced: track position/duration drift only
		st.position = cur.Position
		if cur.Duration > 0 {
			st.duration = cur.Duration
			if c.DurationMS == nil {
				ms := cur.Duration * 1000
				c.DurationMS = &ms
			}
		}
		rt.applyStationTail(next)
		return
	}
	// find in queue: nearest match at/after the current index
	// (duplicates resolve forward, like direct advance), else
	// the first match overall.
	found := -1
	for i := st.index; i < len(st.queue); i++ {
		if i >= 0 && st.queue[i].ID == cur.ID {
			found = i
			break
		}
	}
	if found < 0 {
		for i, t := range st.queue {
			if t.ID == cur.ID {
				found = i
				break
			}
		}
	}
	if found < 0 {
		t, ok := st.library[cur.ID]
		if !ok {
			t = player.Track{ID: cur.ID, Title: cur.Title,
				Artist: cur.Artist, Source: "station"}
			if cur.Duration > 0 {
				ms := cur.Duration * 1000
				t.DurationMS = &ms
			}
		}
		at := st.index + 1
		if at < 0 {
			at = 0
		}
		if at > len(st.queue) {
			at = len(st.queue)
		}
		st.queue = append(st.queue, player.Track{})
		copy(st.queue[at+1:], st.queue[at:])
		st.queue[at] = t
		found = at
		Log(rt.cfg, "stream queue sync: added "+cur.ID+
			" ("+stationTrackLabel(cur)+") at "+fmt.Sprint(at))
	}
	st.index = found
	st.position = cur.Position
	st.duration = cur.Duration
	st.listened = 0
	st.counted = false
	st.startedAt = cur.StartedAt
	rt.applyStationTail(next)
}

// resolveStationTrack: full local file/track when the library
// has it, else synthesized from station metadata.
func (rt *runtime) resolveStationTrack(t *stationTrack) player.Track {
	if lib, ok := rt.st.library[t.ID]; ok {
		return normalizeTrackArtist(lib)
	}
	out := player.Track{ID: t.ID, Title: t.Title, Artist: t.Artist,
		Source: "station"}
	if t.Duration > 0 {
		ms := t.Duration * 1000
		out.DurationMS = &ms
	}
	return out
}

// applyStationTail: merge, never replace (oz dec 17 13:55
// cst: playing a track cleared his queue to first+current).
// the station has no notion of the local queue; local queue
// is authoritative and builds up as station tracks arrive.
// station queue/next tracks missing locally insert right
// after the current index in station order; every existing
// local track survives in place. server matching local
// queue state rides intent queue_tracks (below).
func (rt *runtime) applyStationTail(next *stationState) {
	st := rt.st
	if !next.QueueKnown || st.index < 0 || st.index >= len(st.queue) {
		return
	}
	want := next.Queue
	if len(want) == 0 && next.Next != nil && next.Next.ID != "" {
		want = []*stationTrack{next.Next}
	}
	at := st.index + 1
	for _, t := range want {
		if t == nil || t.ID == "" {
			continue
		}
		present := false
		for i := st.index + 1; i < len(st.queue); i++ {
			if st.queue[i].ID == t.ID {
				present = true
				break
			}
		}
		if present {
			continue
		}
		st.queue = append(st.queue, player.Track{})
		copy(st.queue[at+1:], st.queue[at:])
		st.queue[at] = rt.resolveStationTrack(t)
		at++
	}
}

// sendStationIntent POSTs the queue intent async. target, when
// known locally (queue next/prev, play-track), rides as explicit
// next_track_id -- it wins over the server resolving action
// next/prev from heartbeat/history. the ack (200/202) means
// queued, not switched; phase/display come from radio.json.
func (rt *runtime) sendStationIntent(action string,
	target *player.Track, index int) {
	extra := map[string]any{}
	// server matches local queue state (oz dec 17): full local
	// queue + target index ride every transport intent; jumps
	// tell the server where in the queue we landed.
	rt.attachQueueState(extra, index, false)
	if target != nil {
		extra["track_id"] = target.ID
		extra["next_track_id"] = target.ID
		extra["title"] = target.Title
		extra["next_title"] = target.Title
		extra["next_artist"] = target.Artist
		if target.DurationMS != nil {
			extra["next_duration_s"] = *target.DurationMS / 1000
		}
	}
	rt.sendStationIntentBody(action, extra, "")
}

func (rt *runtime) sendStationIntentBody(action string,
	extra map[string]any, label string) {
	st := rt.st
	if st.station.switching() &&
		action != "queue-add" && action != "queue-next" &&
		action != "queue-sync" {
		rt.setMessage("station is " + st.station.Phase +
			" -- skip already in flight, wait for the switch")
		return
	}
	if st.stationSending {
		if action == "queue-sync" {
			// local edit already applied; the in-flight intent
			// (and every later one) carries the full queue, so
			// the server still converges. don't clobber the
			// edit's message with a skip warning.
			Log(rt.cfg, "queue-sync coalesced into in-flight intent")
			return
		}
		rt.setMessage("skip already sending to the station…")
		return
	}
	st.stationSending = true
	rt.setMessage("sending " + action + " to the station…")
	snap := rt.snap.Load()
	poster := rt.stationPoster
	body := map[string]any{"action": action, "origin": "desktop"}
	for k, v := range extra {
		body[k] = v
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
	switch ev.title {
	case "queue-add":
		rt.setMessage("queued on the station")
	case "queue-next":
		rt.setMessage("queued next on the station")
	case "queue-sync":
		rt.setMessage("station queue synced to local queue")
	case "playlist":
		rt.setMessage("playlist sent -- station will announce + crossfade")
	default:
		rt.setMessage("skip queued -- station will announce + crossfade")
	}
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
		targetIndex := st.index
		if len(st.queue) > 0 {
			n := player.ResolveNext(len(st.queue), st.index,
				st.repeat, st.shuffle, rand.Float64())
			if n < 0 || n == st.index {
				rt.setMessage(nextFeedback(
					len(st.queue), st.index, st.repeat))
				return ok()
			}
			target = &st.queue[n]
			targetIndex = n
		}
		rt.sendStationIntent("next", target, targetIndex)
		return ok()
	case "prev":
		var target *player.Track
		targetIndex := st.index
		if st.index > 0 && st.index < len(st.queue) {
			target = &st.queue[st.index-1]
			targetIndex = st.index - 1
		}
		rt.sendStationIntent("prev", target, targetIndex)
		return ok()
	case "play-track":
		if ids := trackIDsArg(a); len(ids) > 1 {
			// multi-select: block lands after current
			// in display order, station plays first;
			// full queue rides the intent.
			tracks, _ := rt.resolveTracks(ids)
			if len(tracks) == 0 {
				return map[string]any{"ok": false,
					"error": "play-track: no known " +
						"track_ids"}, true
			}
			at := st.index + 1
			if at < 0 {
				at = 0
			}
			if at > len(st.queue) {
				at = len(st.queue)
			}
			merged := make([]player.Track, 0,
				len(st.queue)+len(tracks))
			merged = append(merged, st.queue[:at]...)
			merged = append(merged, tracks...)
			merged = append(merged, st.queue[at:]...)
			st.queue = merged
			target := tracks[0]
			rt.sendStationIntent("play-track",
				&target, at)
			return ok()
		}
		// single selection arrives as track_ids[1] from the
		// library window (multi-select shape); bare track_id
		// is the older single shape. both must work here --
		// len>1 above is only the block path (oz dec 18:
		// "track_id required" on every single play).
		ids := trackIDsArg(a)
		id := ""
		if len(ids) == 1 {
			id = ids[0]
		}
		if id == "" {
			return map[string]any{"ok": false,
				"error": "play-track: track_id required"}, true
		}
		title, _ := a["title"].(string)
		target := player.Track{ID: id, Title: title}
		if t, found := st.library[id]; found {
			target = t
		}
		// queue preservation (oz dec 17): the track joins the
		// local queue (inserted after current when absent,
		// like the station-sync insert) instead of replacing
		// it the way direct-mode play-track does; queue_index
		// tells the server where it landed.
		pos := -1
		for i := st.index; i < len(st.queue); i++ {
			if i >= 0 && st.queue[i].ID == id {
				pos = i
				break
			}
		}
		if pos < 0 {
			for i, t := range st.queue {
				if t.ID == id {
					pos = i
					break
				}
			}
		}
		if pos < 0 {
			at := st.index + 1
			if at < 0 {
				at = 0
			}
			if at > len(st.queue) {
				at = len(st.queue)
			}
			st.queue = append(st.queue, player.Track{})
			copy(st.queue[at+1:], st.queue[at:])
			st.queue[at] = target
			pos = at
		} else {
			target = st.queue[pos]
		}
		rt.sendStationIntent("play-track", &target, pos)
		return ok()
	case "queue-play", "play-index":
		f, isNum := a["index"].(float64)
		i := int(f)
		if !isNum || i < 0 || i >= len(st.queue) {
			return map[string]any{"ok": false,
				"error": "queue-play: index out of range"}, true
		}
		t := st.queue[i]
		// current track (oz dec 17 13:56 cst): resume local
		// listening, never send a play-track intent that
		// queues it as a new one on the station. stopped
		// included: a radio stream open failure sets
		// stopped (finishMedia), and queue-play on the
		// current track then is a local resume/reopen,
		// not a station re-queue (dec 28 2026 flake:
		// media-error event drained before queue-play
		// flipped this into an intent).
		isCurrent := i == st.index ||
			(st.station != nil && st.station.Current != nil &&
				st.station.Current.ID == t.ID)
		if isCurrent {
			if st.playing && st.stationAudio && !st.stopped {
				rt.setMessage("already playing " + t.Title)
			} else if !st.stationAudio || st.stopped {
				rt.startStationAudio()
				rt.setMessage("resumed " + t.Title)
			} else {
				st.playing, st.stopped = true, false
				rt.mixer.SetPlaying(true)
				rt.setMessage("resumed " + t.Title)
			}
			return ok()
		}
		rt.sendStationIntent("play-track", &t, i)
		return ok()
	case "queue", "queue-add":
		// oz dec 17: queue add in stream mode queues on the
		// station, it does not fail/refuse.
		if ids := trackIDsArg(a); len(ids) > 1 {
			tracks, _ := rt.resolveTracks(ids)
			if len(tracks) == 0 {
				return map[string]any{"ok": false,
					"error": "queue: no known " +
						"track_ids"}, true
			}
			next, _ := a["next"].(bool)
			action := "queue-add"
			if next {
				action = "queue-next"
			}
			rt.appendQueue(tracks, "selection", next)
			rt.sendStationTracks(action, tracks,
				"selection", st.index)
			return ok()
		}
		ids := trackIDsArg(a)
		id := ""
		if len(ids) == 1 {
			id = ids[0]
		}
		t, found := st.library[id]
		if !found {
			// shell library can be ahead of the daemon's
			// (new ingests): resync so the retry lands.
			rt.requestLibrary()
			return map[string]any{"ok": false,
				"error": "queue: unknown track_id " + id +
					" (library resyncing -- try again)"}, true
		}
		next, _ := a["next"].(bool)
		action := "queue-add"
		if next {
			action = "queue-next"
		}
		// keep local queue mirror for next-target resolution;
		// queue-next inserts after current, queue-add appends.
		// existing queue always preserved (oz dec 17 13:55).
		if next && st.index >= 0 && st.index < len(st.queue) {
			at := st.index + 1
			st.queue = append(st.queue, player.Track{})
			copy(st.queue[at+1:], st.queue[at:])
			st.queue[at] = t
		} else {
			st.queue = append(st.queue, t)
		}
		rt.sendStationTracks(action, []player.Track{t}, t.Title,
			st.index)
		return ok()
	case "queue-sort", "queue-remove-many",
		"queue-remove-tracks":
		// sort / multi-select delete (oz dec 17): direct-mode
		// handlers are playback-safe (sort preserves current,
		// remove-many protects it), so apply locally then
		// sync queue_tracks+queue_index to the station.
		resp, _ := rt.applyQueue(c, a)
		if resp != nil && resp["ok"] == true {
			rt.sendStationQueueSync()
		}
		return resp, true
	case "queue-remove", "queue-clear", "queue-move":
		// queue edits apply locally exactly like direct mode
		// (minus local playback), then a queue-sync intent
		// makes the server adopt the edited queue (oz dec 17:
		// edits/clear/remove/reorder all sync; a full clear
		// sends queue_tracks explicitly empty).
		integer := func(k string) (int, bool) {
			v, ok := a[k].(float64)
			return int(v), ok
		}
		switch c.Cmd {
		case "queue-remove":
			i, isNum := integer("index")
			if !isNum || i < 0 || i >= len(st.queue) {
				return map[string]any{"ok": false,
					"error": "queue-remove: index out of range"}, true
			}
			removed := st.queue[i]
			st.queue = append(st.queue[:i], st.queue[i+1:]...)
			switch {
			case len(st.queue) == 0:
				st.index = -1
			case i < st.index:
				st.index--
			case i == st.index && st.index >= len(st.queue):
				st.index = len(st.queue) - 1
			}
			rt.setMessage("removed from queue: " + removed.Title)
		case "queue-clear":
			keepCurrent, hasKeep := a["keep_current"].(bool)
			if (!hasKeep || keepCurrent) && st.current() != nil {
				cur := *st.current()
				st.queue = []player.Track{cur}
				st.index = 0
				rt.setMessage("queue cleared (kept current track)")
			} else {
				st.queue = nil
				st.index = -1
				rt.setMessage("queue cleared")
			}
			st.queueName = ""
		case "queue-move":
			from, ok1 := integer("from")
			to, ok2 := integer("to")
			if !ok1 || !ok2 || from < 0 || from >= len(st.queue) ||
				to < 0 || to >= len(st.queue) {
				return map[string]any{"ok": false,
					"error": "queue-move: from/to out of range"}, true
			}
			t := st.queue[from]
			st.queue = append(st.queue[:from], st.queue[from+1:]...)
			st.queue = append(st.queue, player.Track{})
			copy(st.queue[to+1:], st.queue[to:])
			st.queue[to] = t
			switch { // keep index glued to the playing track
			case from == st.index:
				st.index = to
			case from < st.index && to >= st.index:
				st.index--
			case from > st.index && to <= st.index:
				st.index++
			}
			rt.setMessage("moved in queue: " + t.Title)
		}
		rt.sendStationQueueSync()
		return rt.queueSnapshot(), true
	case "playlist-load", "play-playlist", "playlist":
		// play artist / play playlist (oz dec 17): resolve
		// locally, send playlist intent; station switches to
		// first track with announce, rest queue server-side.
		id, _ := a["playlist_id"].(string)
		if id == "" {
			id, _ = a["id"].(string)
		}
		shuffle, _ := a["shuffle"].(bool)
		appendQ, _ := a["append"].(bool)
		nextQ, _ := a["next"].(bool)
		if sp := findSystemPlaylist(st.library, id); sp != nil {
			tracks := append([]player.Track{}, sp.Tracks...)
			if shuffle {
				rand.Shuffle(len(tracks), func(i, j int) {
					tracks[i], tracks[j] = tracks[j], tracks[i]
				})
			} else if sortSpec, _ := a["sort"].(string); sortSpec != "" {
				// playlist sort (oz dec 17) applies in stream
				// mode too; queue_tracks carries sorted order.
				tracks = player.SortTracks(tracks, sortSpec)
			}
			switch {
			case appendQ && nextQ:
				at := st.index + 1
				if at < 0 {
					at = 0
				}
				if at > len(st.queue) {
					at = len(st.queue)
				}
				st.queue = append(st.queue[:at],
					append(append([]player.Track{}, tracks...),
						st.queue[at:]...)...)
				rt.sendStationTracks("queue-next", tracks, sp.Name,
					st.index)
			case appendQ:
				st.queue = append(st.queue, tracks...)
				rt.sendStationTracks("queue-add", tracks, sp.Name,
					st.index)
			default:
				st.queue, st.queueName, st.index = tracks, sp.Name, 0
				rt.sendStationTracks("playlist", tracks, sp.Name, 0)
			}
			return ok()
		}
		rt.setMessage("stream mode -- playlist " + id +
			" is not a system playlist; flip to direct to load it")
		return map[string]any{"ok": false, "error": st.message}, true
	case "queue-build", "m3u-load":
		rt.setMessage("stream mode -- queue-build/m3u are direct-mode; " +
			"play artist/playlist or queue a track instead")
		return ok()
	case "play", "pause", "toggle", "stop":
		// local stream listening control; station keeps playing
		// for everyone else.
		switch c.Cmd {
		case "play":
			if !st.stationAudio {
				rt.startStationAudio()
			} else {
				st.playing, st.stopped = true, false
				rt.mixer.SetPlaying(true)
			}
			rt.setMessage("stream mode -- listening to the station")
		case "pause", "stop":
			st.playing = false
			rt.mixer.SetPlaying(false)
			rt.setMessage("stream mode -- paused locally (station keeps playing)")
		case "toggle":
			if st.playing {
				st.playing = false
				rt.mixer.SetPlaying(false)
			} else if !st.stationAudio {
				rt.startStationAudio()
			} else {
				st.playing, st.stopped = true, false
				rt.mixer.SetPlaying(true)
			}
		}
		return ok()
	case "seek":
		rt.setMessage("stream mode -- radio has no seek; skip sends a queue intent")
		return ok()
	}
	return nil, false
}

// playPlaylistCmd: the owed desktop half of tcpbot :music
// playlist start (player docs/radio-stream.md). remote
// play-playlist / playlist {playlist_id, title|name, shuffle}
// resolves like playlist-load: local sys: ids locally
// (sys:dl: downloaded-source ids go api-side), else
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
	if isLocalSystemPlaylist(id) {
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
	rt.requestPlaylistLoad(id, shuffle, true, false, false, "")
	return map[string]any{"ok": true, "message": st.message}
}
