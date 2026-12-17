package daemon

// state restore (oz dec 16 2026): remember the last playback
// state before an update/restart and restore it after,
// especially playing music. the daemon snapshots continuously
// (debounced in tick) to cache_dir/casu-deck-playback.json and
// force-flushes on shutdown, so a clean shutdown, a hub update
// kill, and a crash all leave a recent snapshot behind.
// [hub] restore_state=false (env LAPLAYA_RESTORE_STATE) turns
// both the writes and the restore off.
//
// approvals need no parallel mechanism: pending cards live
// daemon-side and every request/decision is already in the
// durable audit jsonl (dialogue.go loadAuditTail), verified
// dec 16 -- nothing here touches them.

import (
	"encoding/json"
	"fmt"
	"math"
	"os"
	"path/filepath"
	"strings"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

const playbackSnapshotSchema = 1

// a snapshot older than this is a previous life, not a
// restart: clean start instead of resurrecting week-old music.
const playbackSnapshotMaxAge = 7 * 24 * time.Hour

type playbackSnapshot struct {
	Schema    int            `json:"schema"`
	SavedAt   string         `json:"saved_at"` // rfc3339
	Queue     []player.Track `json:"queue"`
	Index     int            `json:"index"`
	QueueName string         `json:"queue_name"`
	Playing   bool           `json:"playing"`
	Stopped   bool           `json:"stopped"`
	Position  float64        `json:"position"`
	Duration  float64        `json:"duration"`
	Volume    float64        `json:"volume"`
	Muted     bool           `json:"muted"`
	Shuffle   bool           `json:"shuffle"`
	Repeat    string         `json:"repeat"`
	XfadeOn   bool           `json:"xfade_on"`
	XfadeSecs float64        `json:"xfade_secs"`
	Listened  float64        `json:"listened"`
	Counted   bool           `json:"counted"`
	Mode      string         `json:"mode,omitempty"` // stream|direct
	StationID string         `json:"station_id,omitempty"`
}

func playbackSnapshotPath(cfg *config.Config) string {
	return filepath.Join(cfg.CacheDir, "casu-deck-playback.json")
}

func snapshotFromState(st *state, now time.Time) playbackSnapshot {
	queue := st.queue
	if queue == nil {
		queue = []player.Track{}
	}
	mode := st.mode
	if mode != "stream" {
		mode = "direct"
	}
	stationID := ""
	if st.station != nil && st.station.Current != nil {
		stationID = st.station.Current.ID
	} else if c := st.current(); c != nil {
		stationID = c.ID
	}
	return playbackSnapshot{
		Schema:    playbackSnapshotSchema,
		SavedAt:   now.UTC().Format(time.RFC3339),
		Queue:     queue,
		Index:     st.index,
		QueueName: st.queueName,
		Playing:   st.playing,
		Stopped:   st.stopped,
		Position:  st.position,
		Duration:  st.duration,
		Volume:    st.volume,
		Muted:     st.muted,
		Shuffle:   st.shuffle,
		Repeat:    st.repeat,
		XfadeOn:   st.xfadeOn,
		XfadeSecs: st.xfadeSecs,
		Listened:  st.listened,
		Counted:   st.counted,
		Mode:      mode,
		StationID: stationID,
	}
}

// writeFileAtomicUnique: writeFileAtomic with a unique tmp
// name, so a snapshot write can never collide with another
// writer's tmp (or a leftover from a killed process). rename
// retried like writeFileAtomic (windows sharing violations);
// never truncate-in-place.
func writeFileAtomicUnique(path string, b []byte) error {
	f, err := os.CreateTemp(filepath.Dir(path),
		filepath.Base(path)+".tmp-*")
	if err != nil {
		return err
	}
	tmp := f.Name()
	defer os.Remove(tmp) // no-op once renamed
	if _, err := f.Write(b); err != nil {
		f.Close()
		return err
	}
	if err := f.Close(); err != nil {
		return err
	}
	for i := 0; i < 10; i++ {
		if err = os.Rename(tmp, path); err == nil {
			return nil
		}
		time.Sleep(15 * time.Millisecond)
	}
	return err
}

func writePlaybackSnapshot(cfg *config.Config, snap playbackSnapshot) error {
	b, err := json.Marshal(snap)
	if err != nil {
		return err
	}
	return writeFileAtomicUnique(playbackSnapshotPath(cfg), b)
}

// loadPlaybackSnapshot: (nil, "") = no snapshot, clean start,
// no log spam. (nil, reason) = snapshot present but unusable
// (corrupt / future schema / stale); caller logs the reason
// once and starts clean. schema absent/0 with queue fields is
// a v0 snapshot: migrate and accept.
func loadPlaybackSnapshot(cfg *config.Config, now time.Time) (*playbackSnapshot, string) {
	b, err := os.ReadFile(playbackSnapshotPath(cfg))
	if err != nil {
		if os.IsNotExist(err) {
			return nil, ""
		}
		return nil, "unreadable: " + err.Error()
	}
	var snap playbackSnapshot
	if err := json.Unmarshal(b, &snap); err != nil {
		return nil, "corrupt: " + err.Error()
	}
	migrated := false
	switch {
	case snap.Schema > playbackSnapshotSchema:
		return nil, fmt.Sprintf("future schema %d (this build reads <= %d)",
			snap.Schema, playbackSnapshotSchema)
	case snap.Schema < 0:
		return nil, fmt.Sprintf("corrupt: negative schema %d", snap.Schema)
	case snap.Schema == 0:
		// v0 migrate: only when it actually carries queue
		// fields; a schema-less blob without them is corrupt.
		var raw map[string]json.RawMessage
		if json.Unmarshal(b, &raw) != nil {
			return nil, "corrupt: not a snapshot object"
		}
		if _, ok := raw["queue"]; !ok {
			return nil, "corrupt: schema absent and no queue field"
		}
		snap.Schema = playbackSnapshotSchema
		migrated = true
	}
	if snap.SavedAt != "" {
		saved, err := time.Parse(time.RFC3339, snap.SavedAt)
		if err != nil {
			return nil, "corrupt: unparseable saved_at " +
				fmt.Sprintf("%q", snap.SavedAt)
		}
		if age := now.Sub(saved); age > playbackSnapshotMaxAge {
			return nil, fmt.Sprintf("stale: saved %s ago (limit %s)",
				age.Round(time.Hour), playbackSnapshotMaxAge)
		}
	} else if !migrated {
		// v1 always stamps saved_at (v0 may not have).
		return nil, "corrupt: schema 1 without saved_at"
	}
	if snap.Queue == nil {
		snap.Queue = []player.Track{}
	}
	return &snap, ""
}

// clampedIndex: -1 for an empty queue, else inside the queue.
func (s *playbackSnapshot) clampedIndex() int {
	if len(s.Queue) == 0 {
		return -1
	}
	if s.Index < 0 {
		return 0
	}
	if s.Index >= len(s.Queue) {
		return len(s.Queue) - 1
	}
	return s.Index
}

// clampedPosition: never negative; strictly inside the track
// when a duration is known (position == duration would end
// the track the instant it restores), kept as-is otherwise.
func clampedPosition(position, duration float64) float64 {
	if position < 0 || math.IsNaN(position) {
		return 0
	}
	if duration > 0 && position >= duration {
		return math.Max(0, duration-1)
	}
	return position
}

// playbackSignature: everything whose change is worth an
// immediate snapshot. position is deliberately absent -- it
// moves every tick; the >=5s rule in maybeSnapshotPlayback
// covers it while playing.
func playbackSignature(st *state) string {
	var sb strings.Builder
	for _, tr := range st.queue {
		sb.WriteString(tr.ID)
		sb.WriteByte(0)
	}
	fmt.Fprintf(&sb, "|%d|%v|%v|%v|%v|%v|%s|%s|%s",
		st.index, st.playing, st.stopped, st.volume,
		st.muted, st.shuffle, st.repeat, st.queueName, st.mode)
	return sb.String()
}

// maybeSnapshotPlayback: debounced continuous snapshot,
// called from the ~1s tick status branch. writes when the
// signature changed, or while playing when position moved
// >=5s since the last write. force = shutdown flush.
func (rt *runtime) maybeSnapshotPlayback(now time.Time, force bool) {
	cfg, st := rt.cfg, rt.st
	if !cfg.RestoreStateEffective() {
		return
	}
	sig := playbackSignature(st)
	if !force && sig == rt.restoreSig &&
		!(st.playing && math.Abs(st.position-rt.restorePos) >= 5) {
		return
	}
	if err := writePlaybackSnapshot(cfg, snapshotFromState(st, now)); err != nil {
		// keep sig/pos stale so the next tick retries; log
		// at most once a minute (status-write pattern).
		if now.Sub(rt.restoreErrLog) > time.Minute {
			rt.restoreErrLog = now
			Log(cfg, "playback snapshot write failed: "+err.Error())
		}
		return
	}
	rt.restoreSig = sig
	rt.restorePos = st.position
	rt.restoreAt = now
}

// flushPlaybackSnapshot: force-write on shutdown, BEFORE the
// shutdown path clears playing, so a playing track restores
// as playing.
func (rt *runtime) flushPlaybackSnapshot() {
	rt.maybeSnapshotPlayback(time.Now(), true)
}

// restorePlayback: boot-time restore. called from Run after
// the library cache load and mixer creation (playIndexAt
// needs rt.mixer/rt.snap). one log line says what came back.
func (rt *runtime) restorePlayback() {
	cfg, st := rt.cfg, rt.st
	if !cfg.RestoreStateEffective() {
		return
	}
	snap, reason := loadPlaybackSnapshot(cfg, time.Now())
	if snap == nil {
		if reason != "" {
			Log(cfg, "restore: playback snapshot unusable ("+
				reason+"), clean start")
		}
		return
	}
	if snap.Mode == "stream" || snap.Mode == "direct" {
		st.mode = snap.Mode // exact mode, snapshot newer than ini
	}
	st.queue = snap.Queue
	for i := range st.queue {
		st.queue[i] = normalizeTrackArtist(st.queue[i])
	}
	st.index = snap.clampedIndex()
	st.queueName = renameArtist(snap.QueueName)
	st.volume = math.Min(1, math.Max(0, snap.Volume))
	st.muted = snap.Muted
	st.shuffle = snap.Shuffle
	st.repeat = snap.Repeat
	switch st.repeat {
	case "off", "all", "one":
	default:
		st.repeat = "off"
	}
	st.xfadeOn = snap.XfadeOn
	st.xfadeSecs = math.Min(12, math.Max(0, snap.XfadeSecs))
	st.listened = math.Max(0, snap.Listened)
	st.counted = snap.Counted
	if rt.mixer != nil {
		rt.mixer.SetVolume(st.volume, st.muted)
	}
	// duration for clamping: snapshot's, else the track's own.
	duration := snap.Duration
	if t := st.current(); t != nil && duration <= 0 &&
		t.DurationMS != nil {
		duration = *t.DurationMS / 1000
	}
	position := clampedPosition(snap.Position, duration)
	mode := "stopped"
	switch {
	case st.index < 0:
		st.playing, st.stopped = false, snap.Stopped
		st.position, st.duration = 0, 0
		mode = "settings only, queue empty"
	case rt.streamMode():
		// stream continuity (oz dec 17 14:04): exact queue/
		// index/position restored, NO local playIndexAt (that
		// reopened the track direct-style and raced radio.mp3)
		// and no station intent -- client restart never
		// advances the station. boot code starts radio.mp3;
		// first advertisement is display/drift only
		// (restoreBootSync in syncStationQueue), never a
		// queue rebuild from station/playlist.
		st.playing, st.stopped = snap.Playing, snap.Stopped
		st.position, st.duration = position, duration
		st.restoreBootSync = true
		mode = "stream"
		if snap.Playing {
			mode = "stream playing"
		}
	case snap.Stopped:
		// queue/index/position restored, no stream opened;
		// play resumes from here.
		st.playing, st.stopped = false, true
		st.position, st.duration = position, duration
	default:
		st.playing = snap.Playing
		if snap.Playing {
			mode = "playing"
		} else {
			mode = "paused"
		}
		// preserve: playing flag + listened/counted survive;
		// finishMedia SetPlaying(st.playing) + seek startSecs.
		rt.playIndexAt(st.index, position, true)
	}
	title := ""
	if t := st.current(); t != nil {
		title = t.Title
	}
	Log(cfg, fmt.Sprintf(
		"restore: %s %q at %.1fs, queue %d tracks (index %d, name %q)",
		mode, title, position, len(st.queue), st.index,
		st.queueName))
	// seed the debounce so the first tick does not rewrite
	// (and re-stamp saved_at on) the snapshot we just read;
	// a crash loop must not keep stale state alive forever.
	rt.restoreSig = playbackSignature(st)
	rt.restorePos = st.position
	rt.restoreAt = time.Now()
}
