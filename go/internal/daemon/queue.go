package daemon

// queue + playlists (oz dec 13 2026 ~21:02 cst): next stayed on
// the same track because play-track builds a 1-track queue and
// next at end-of-queue was a silent no-op. queue is now a real
// surface: list/add/remove/clear/move/play-index, shuffle-build
// from artist/search/all, api playlist load/save, local m3u
// load -- and next/prev at the ends say so in status.message
// instead of silently doing nothing (or replaying).

import (
	"fmt"
	"math/rand"
	"net/url"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"time"

	"laplaya/internal/player"
)

const maxQueue = 1000

func (rt *runtime) setMessage(msg string) {
	rt.st.message = msg
	rt.st.messageAt = time.Now().UTC().Format("2006-01-02T15:04:05.000Z")
	Log(rt.cfg, msg)
}

// nextFeedback: why next did nothing, human words for status.
func nextFeedback(count, index int, repeat string) string {
	switch {
	case count == 0:
		return "queue empty -- nothing next. find a track, or build a queue (ctrl+alt+win+q)"
	case repeat == "one":
		return "repeat-one on -- next replays this track"
	case index >= count-1:
		return fmt.Sprintf("end of queue (%d/%d) -- nothing next. queue more, or turn repeat-all on", index+1, count)
	default:
		return "nothing next"
	}
}

// queueEntry is one queue row on the wire (status queue[]
// and the queue verb share it). duration_ms (oz dec 21
// 2026 per-track runtime) rides only when known: catalog
// duration_ms, milliseconds, same field/units as the
// library. absent = unknown (m3u entries, station tracks
// the server did not time, tracks whose catalog row has
// no duration) and clients render --:--, never 0:00;
// a present 0 is a real zero and stays on the wire.
func queueEntry(tr player.Track) map[string]any {
	e := map[string]any{
		"id": tr.ID, "title": tr.Title, "artist": tr.Artist,
	}
	if tr.DurationMS != nil {
		e["duration_ms"] = *tr.DurationMS
	}
	return e
}

func (rt *runtime) queueSnapshot() map[string]any {
	st := rt.st
	q := []map[string]any{}
	for i, tr := range st.queue {
		e := queueEntry(tr)
		e["index"] = i
		e["current"] = i == st.index
		q = append(q, e)
	}
	return map[string]any{"ok": true, "queue": q, "index": st.index,
		"queue_total": len(st.queue), "queue_name": st.queueName,
		"queue_version": queueVersion(st),
		"message":       st.message}
}

// replaceQueue installs tracks as the queue and (usually) plays.
func (rt *runtime) replaceQueue(tracks []player.Track, name string, play bool, start int) {
	st := rt.st
	if len(tracks) > maxQueue {
		tracks = tracks[:maxQueue]
	}
	if len(tracks) == 0 {
		// never publish an empty queue over a live one during
		// a transition (oz dec 14 flicker): a playlist whose
		// ids all missed the library, an empty build, etc.
		// keep the current queue playing and say why.
		if len(st.queue) > 0 {
			rt.setMessage("queue load produced no tracks (" + name +
				") -- keeping current queue")
			return
		}
		st.queue = tracks
		st.queueName = name
		st.index = -1
		rt.setMessage("queue empty: " + name)
		return
	}
	st.queue = tracks
	st.queueName = name
	if start < 0 || start >= len(tracks) {
		start = 0
	}
	if play {
		rt.playIndex(start)
	} else {
		st.index = start
	}
	rt.setMessage(fmt.Sprintf("queue loaded: %s (%d tracks)", name, len(tracks)))
}

// appendQueue queues tracks without disturbing playback:
// next = insert right after current, else at the end.
func (rt *runtime) appendQueue(tracks []player.Track, name string, next bool) {
	st := rt.st
	if len(st.queue) == 0 {
		rt.replaceQueue(tracks, name, false, 0)
		return
	}
	at := len(st.queue)
	if next && st.index >= 0 && st.index < len(st.queue) {
		at = st.index + 1
	}
	room := maxQueue - len(st.queue)
	if room <= 0 {
		rt.setMessage("queue full (" + fmt.Sprint(maxQueue) + ")")
		return
	}
	if len(tracks) > room {
		tracks = tracks[:room]
	}
	merged := make([]player.Track, 0, len(st.queue)+len(tracks))
	merged = append(merged, st.queue[:at]...)
	merged = append(merged, tracks...)
	merged = append(merged, st.queue[at:]...)
	st.queue = merged
	where := "queued"
	if next {
		where = "queued next"
	}
	rt.setMessage(fmt.Sprintf("%s: %s (%d tracks)", where, name, len(tracks)))
}

// buildQueueTracks: source all|artist|search over the library,
// deterministic order, optional shuffle, capped.
func buildQueueTracks(library map[string]player.Track, source, query string,
	shuffle bool, limit int, rng *rand.Rand) []player.Track {
	all := make([]player.Track, 0, len(library))
	for _, t := range library {
		all = append(all, normalizeTrackArtist(t))
	}
	sort.Slice(all, func(i, j int) bool {
		if all[i].Artist != all[j].Artist {
			return strings.ToLower(all[i].Artist) < strings.ToLower(all[j].Artist)
		}
		if all[i].Title != all[j].Title {
			return strings.ToLower(all[i].Title) < strings.ToLower(all[j].Title)
		}
		return all[i].ID < all[j].ID
	})
	var out []player.Track
	switch source {
	case "artist":
		q := renameArtist(strings.ToLower(strings.TrimSpace(query)))
		for _, t := range all {
			// fold too: ozmos finds ożmøs, ożmøs finds
			// any unrenamed ozmos (dec 18 canonical).
			if q == "" || strings.Contains(
				strings.ToLower(t.Artist), q) ||
				strings.Contains(player.FoldSearch(t.Artist),
					player.FoldSearch(q)) {
				out = append(out, t)
			}
		}
	case "search":
		out = player.FilterLibrary(all, query, maxQueue)
	default: // all
		out = all
	}
	if shuffle && rng != nil {
		rng.Shuffle(len(out), func(i, j int) { out[i], out[j] = out[j], out[i] })
	}
	if limit <= 0 {
		limit = 200
	}
	if limit > maxQueue {
		limit = maxQueue
	}
	if len(out) > limit {
		out = out[:limit]
	}
	return out
}

// parseM3U: entries are urls or local paths; #EXTINF carries
// "artist - title" when present. relative paths resolve against
// the m3u's directory.
func parseM3U(content, dir string) []player.Track {
	var out []player.Track
	title, artist := "", ""
	for _, line := range strings.Split(content, "\n") {
		line = strings.TrimSpace(strings.TrimSuffix(line, "\r"))
		if line == "" {
			continue
		}
		if strings.HasPrefix(line, "#EXTINF:") {
			meta := line[strings.Index(line, ",")+1:]
			if i := strings.Index(meta, " - "); i >= 0 {
				artist, title = strings.TrimSpace(meta[:i]), strings.TrimSpace(meta[i+3:])
			} else {
				title = strings.TrimSpace(meta)
			}
			continue
		}
		if strings.HasPrefix(line, "#") {
			continue
		}
		loc := line
		if !strings.Contains(loc, "://") && !filepath.IsAbs(loc) {
			loc = filepath.Join(dir, loc)
		}
		t := title
		if t == "" {
			base := filepath.Base(strings.Split(loc, "?")[0])
			t = strings.TrimSuffix(base, filepath.Ext(base))
		}
		out = append(out, player.Track{
			ID: "m3u:" + loc, Title: t, Artist: artist, AudioURL: loc,
		})
		title, artist = "", ""
	}
	return out
}

// matchLibrary swaps m3u entries for library tracks when the
// audio url matches, so play counts/tags stay canonical.
func matchLibrary(tracks []player.Track, library map[string]player.Track) []player.Track {
	byURL := map[string]player.Track{}
	for _, t := range library {
		if t.AudioURL != "" {
			byURL[t.AudioURL] = t
		}
	}
	out := make([]player.Track, len(tracks))
	for i, t := range tracks {
		if lib, ok := byURL[t.AudioURL]; ok {
			out[i] = lib
		} else {
			out[i] = t
		}
	}
	return out
}

// requestPlaylistLoad: async api fetch, result lands as event;
// the loop never blocks on the network.
func (rt *runtime) requestPlaylistLoad(id string, shuffle, play, appendQ, next bool, sortSpec string) {
	snap := rt.snap.Load()
	rt.guard("playlist-load", func() {
		start := time.Now()
		status, data, err := apiCall(snap, apiTimeoutFor(snap), "GET",
			"/api/player/playlist?id="+url.QueryEscape(id), nil)
		ev := event{kind: "playlist", err: err, status: status,
			dur: time.Since(start), shuffle: shuffle, play: play, append: appendQ, next: next, sortSpec: sortSpec}
		if err == nil && status == 200 {
			if pl, ok := data["playlist"].(map[string]any); ok {
				ev.title, _ = pl["name"].(string)
				if arr, ok := pl["tracks"].([]any); ok {
					for _, v := range arr {
						if s, ok := v.(string); ok {
							ev.ids = append(ev.ids, s)
						}
					}
				}
			}
		} else if err == nil {
			ev.err = fmt.Errorf("GET %s/playlist?id=%s -> http %d", snap.API, id, status)
		}
		rt.events <- ev
	})
}

// requestPlaylistSave: create api playlist from current queue,
// then add tracks one by one (api has no bulk add). async.
func (rt *runtime) requestPlaylistSave(name string, ids []string) {
	snap := rt.snap.Load()
	rt.guard("playlist-save", func() {
		start := time.Now()
		ev := event{kind: "playlist-save", title: name}
		status, data, err := apiCall(snap, apiTimeoutFor(snap), "POST",
			"/api/player/playlists", map[string]any{"name": name})
		if err != nil || status >= 300 {
			ev.err = fmt.Errorf("create playlist %q: http %d %v", name, status, err)
			ev.dur = time.Since(start)
			rt.events <- ev
			return
		}
		pl, _ := data["playlist"].(map[string]any)
		id, _ := pl["id"].(string)
		added := 0
		for _, tid := range ids {
			s, _, e := apiCall(snap, apiTimeoutFor(snap), "POST", "/api/player/playlist",
				map[string]any{"id": id, "action": "add", "track_id": tid})
			if e == nil && s == 200 {
				added++
			}
		}
		ev.ids = []string{id}
		ev.index = added
		ev.dur = time.Since(start)
		rt.events <- ev
	})
}

func (rt *runtime) handlePlaylistEvent(ev event) {
	st := rt.st
	switch ev.kind {
	case "playlist":
		if ev.err != nil {
			rt.setMessage("playlist load failed: " + ev.err.Error())
			return
		}
		var tracks []player.Track
		unknown := 0
		for _, id := range ev.ids {
			if t, ok := st.library[id]; ok {
				tracks = append(tracks, t)
			} else {
				unknown++
			}
		}
		if ev.shuffle {
			rand.Shuffle(len(tracks), func(i, j int) { tracks[i], tracks[j] = tracks[j], tracks[i] })
		} else if ev.sortSpec != "" {
			tracks = player.SortTracks(tracks, ev.sortSpec)
		}
		name := ev.title
		if name == "" {
			name = "playlist"
		}
		if ev.append {
			rt.appendQueue(tracks, name, ev.next)
		} else {
			rt.replaceQueue(tracks, name, ev.play, 0)
		}
		if unknown > 0 {
			rt.setMessage(fmt.Sprintf("%s (%d unknown tracks skipped -- library stale?)",
				st.message, unknown))
		}
	case "playlist-save":
		if ev.err != nil {
			rt.setMessage("playlist save failed: " + ev.err.Error())
			return
		}
		rt.setMessage(fmt.Sprintf("playlist saved: %s (%d tracks)", ev.title, ev.index))
	}
}

// removeQueueIndices: bulk remove for multi-select delete
// (oz dec 17 2026 14:05 cst). the currently playing index
// is protected -- a selection sweeping over it keeps it
// (keptCurrent) so playback never dies from a bulk delete;
// a paused/stopped current is removable and the index
// lands on the track that slid in, without autoplaying.
// out-of-range/duplicate indices are ignored, never fatal.
func removeQueueIndices(queue []player.Track, index int,
	playing bool, indices []int) (out []player.Track,
	newIndex, removed int, keptCurrent bool) {
	drop := map[int]bool{}
	for _, i := range indices {
		if i < 0 || i >= len(queue) || drop[i] {
			continue
		}
		if playing && i == index {
			keptCurrent = true
			continue
		}
		drop[i] = true
	}
	out = make([]player.Track, 0, len(queue)-len(drop))
	newIndex = -1
	for i, tr := range queue {
		if drop[i] {
			removed++
			continue
		}
		if i == index {
			newIndex = len(out)
		}
		out = append(out, tr)
	}
	if newIndex < 0 && index >= 0 && len(out) > 0 {
		// current removed (paused): land where it was,
		// clamped to the new tail.
		newIndex = index - removedBefore(drop, index)
		if newIndex >= len(out) {
			newIndex = len(out) - 1
		}
		if newIndex < 0 {
			newIndex = 0
		}
	}
	return out, newIndex, removed, keptCurrent
}

func removedBefore(drop map[int]bool, index int) int {
	n := 0
	for i := range drop {
		if i < index {
			n++
		}
	}
	return n
}

// trackIDsArg: library multi-select block (oz dec 18
// 2026 14:51 cst). track_ids[] wins; bare track_id is
// the single-track shape every older caller sends.
func trackIDsArg(a map[string]any) []string {
	if raw, ok := a["track_ids"].([]any); ok {
		var ids []string
		for _, v := range raw {
			if id, ok := v.(string); ok && id != "" {
				ids = append(ids, id)
			}
		}
		if len(ids) > 0 {
			return ids
		}
	}
	if id, _ := a["track_id"].(string); id != "" {
		return []string{id}
	}
	return nil
}

// resolveTracks: ids -> library tracks in the given
// (display) order; unknown ids counted, never fatal.
func (rt *runtime) resolveTracks(ids []string) (
	[]player.Track, int) {
	var tracks []player.Track
	unknown := 0
	for _, id := range ids {
		if t, ok := rt.st.library[id]; ok {
			tracks = append(tracks, t)
		} else {
			unknown++
		}
	}
	return tracks, unknown
}

// removeQueueTrackIDs: library delete key -- removes
// every queue occurrence of the selected ids. never
// deletes library tracks; current playing occurrence
// protected like queue-remove-many.
func removeQueueTrackIDs(queue []player.Track,
	index int, playing bool, ids []string) (
	out []player.Track, newIndex, removed int,
	keptCurrent bool) {
	drop := map[string]bool{}
	for _, id := range ids {
		drop[id] = true
	}
	var indices []int
	for i, t := range queue {
		if drop[t.ID] {
			indices = append(indices, i)
		}
	}
	return removeQueueIndices(queue, index, playing,
		indices)
}

// applyQueue handles queue/playlist verbs; returns response
// payload (nil = plain ok) and whether the verb was handled.
func (rt *runtime) applyQueue(c Cmd, a map[string]any) (map[string]any, bool) {
	st := rt.st
	str := func(k string) string { s, _ := a[k].(string); return s }
	boolean := func(k string, def bool) bool {
		if v, ok := a[k].(bool); ok {
			return v
		}
		return def
	}
	integer := func(k string) (int, bool) {
		v, ok := a[k].(float64)
		return int(v), ok
	}
	switch c.Cmd {
	case "library-refresh":
		// pond interface "update track listing": resync data.json
		rt.st.libraryLoading = false
		rt.requestLibrary()
		rt.setMessage("library resync requested")
		return map[string]any{"ok": true, "message": rt.st.message}, true
	case "queue-list":
		return rt.queueSnapshot(), true
	case "system-playlists", "playlist-list":
		lists := []map[string]any{}
		for _, sp := range systemPlaylists(st.library) {
			lists = append(lists, map[string]any{
				"id": sp.ID, "name": sp.Name, "track_count": len(sp.Tracks),
				"system": true,
			})
		}
		return map[string]any{"ok": true, "playlists": lists}, true
	case "queue-add":
		rt.playTrack(str("track_id"), "queue", boolean("next", false))
		return rt.queueSnapshot(), true
	case "queue-remove":
		i, ok := integer("index")
		if !ok || i < 0 || i >= len(st.queue) {
			return map[string]any{"ok": false, "error": "queue-remove: index out of range"}, true
		}
		removed := st.queue[i]
		st.queue = append(st.queue[:i], st.queue[i+1:]...)
		switch {
		case len(st.queue) == 0:
			st.index = -1
			st.playing, st.stopped = false, true
			rt.mixer.SetPlaying(false)
		case i < st.index:
			st.index--
		case i == st.index:
			// removed current: land on the track that slid in
			if st.index >= len(st.queue) {
				st.index = len(st.queue) - 1
			}
			rt.playIndex(st.index)
		}
		rt.setMessage("removed from queue: " + removed.Title)
		return rt.queueSnapshot(), true
	case "queue-remove-many":
		raw, _ := a["indices"].([]any)
		indices := make([]int, 0, len(raw))
		for _, v := range raw {
			if f, ok := v.(float64); ok {
				indices = append(indices, int(f))
			}
		}
		var removed int
		var keptCurrent bool
		st.queue, st.index, removed, keptCurrent =
			removeQueueIndices(st.queue, st.index,
				st.playing && !st.stopped, indices)
		if len(st.queue) == 0 {
			st.index = -1
			st.playing, st.stopped = false, true
			rt.mixer.SetPlaying(false)
		}
		msg := fmt.Sprintf("removed %d track(s) from queue",
			removed)
		if keptCurrent {
			msg += " (kept current playing track)"
		}
		rt.setMessage(msg)
		snap := rt.queueSnapshot()
		snap["removed"] = removed
		snap["kept_current"] = keptCurrent
		return snap, true
	case "queue-remove-tracks":
		ids := trackIDsArg(a)
		var removed int
		var keptCurrent bool
		st.queue, st.index, removed, keptCurrent =
			removeQueueTrackIDs(st.queue, st.index,
				st.playing && !st.stopped, ids)
		if len(st.queue) == 0 {
			st.index = -1
			st.playing, st.stopped = false, true
			rt.mixer.SetPlaying(false)
		}
		msg := fmt.Sprintf(
			"removed %d track(s) from queue", removed)
		if keptCurrent {
			msg += " (kept current playing track)"
		}
		rt.setMessage(msg)
		snap := rt.queueSnapshot()
		snap["removed"] = removed
		snap["kept_current"] = keptCurrent
		return snap, true
	case "queue-clear":
		if boolean("keep_current", true) && st.current() != nil {
			cur := *st.current()
			st.queue = []player.Track{cur}
			st.index = 0
			rt.setMessage("queue cleared (kept current track)")
		} else {
			st.queue = nil
			st.index = -1
			st.playing, st.stopped = false, true
			rt.mixer.SetPlaying(false)
			rt.setMessage("queue cleared")
		}
		st.queueName = ""
		return rt.queueSnapshot(), true
	case "queue-move":
		from, ok1 := integer("from")
		to, ok2 := integer("to")
		if !ok1 || !ok2 || from < 0 || from >= len(st.queue) || to < 0 || to >= len(st.queue) {
			return map[string]any{"ok": false, "error": "queue-move: from/to out of range"}, true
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
		return rt.queueSnapshot(), true
	case "queue-sort":
		// sort queue in place, current track preserved:
		// index follows the playing entry (by position
		// identity, duplicates safe), playback untouched.
		spec := player.NormalizeSort(str("sort"))
		enriched := make([]player.Track, len(st.queue))
		for i, t := range st.queue {
			if lib, ok := st.library[t.ID]; ok {
				if t.CreatedAt == "" {
					t.CreatedAt = lib.CreatedAt
				}
				if t.PlayCount == 0 {
					t.PlayCount = lib.PlayCount
				}
				if t.Album == "" {
					t.Album = lib.Album
				}
				if t.DurationMS == nil {
					t.DurationMS = lib.DurationMS
				}
			}
			enriched[i] = t
		}
		type entry struct {
			t   player.Track
			was int
		}
		entries := make([]entry, len(enriched))
		for i, t := range enriched {
			entries[i] = entry{t, i}
		}
		sorted := player.SortTracks(enriched, spec)
		// map sorted back to entries: stable sort, so
		// consume identical ids in original order.
		used := make([]bool, len(entries))
		newQueue := make([]player.Track, 0, len(sorted))
		newIndex := st.index
		for _, t := range sorted {
			for i, e := range entries {
				if !used[i] && e.t.ID == t.ID &&
					e.t.Title == t.Title {
					used[i] = true
					if e.was == st.index {
						newIndex = len(newQueue)
					}
					newQueue = append(newQueue, e.t)
					break
				}
			}
		}
		if len(newQueue) == len(st.queue) {
			st.queue = newQueue
			st.index = newIndex
		}
		rt.setMessage("queue sorted: " + spec)
		return rt.queueSnapshot(), true
	case "queue-play", "play-index":
		i, ok := integer("index")
		if !ok || i < 0 || i >= len(st.queue) {
			return map[string]any{"ok": false, "error": "queue-play: index out of range"}, true
		}
		// current track (oz dec 17 13:56 cst): double-click
		// resumes, never queues/restarts it as a new one.
		// paused -> resume in place (position kept);
		// playing/loading -> no-op. stopped falls through
		// to a fresh play from the top.
		if i == st.index && !st.stopped {
			if st.playing {
				rt.setMessage("already playing " +
					st.queue[i].Title)
			} else {
				st.playing = true
				if !st.loading {
					rt.mixer.SetPlaying(true)
				}
				rt.setMessage("resumed " + st.queue[i].Title)
			}
			return rt.queueSnapshot(), true
		}
		rt.playIndex(i)
		return rt.queueSnapshot(), true
	case "queue-build":
		source := str("source")
		if source == "" {
			source = "all"
		}
		query := str("query")
		if query == "" {
			query = str("artist")
		}
		limit, _ := integer("limit")
		tracks := buildQueueTracks(st.library, source, query,
			boolean("shuffle", true), limit, rand.New(rand.NewSource(time.Now().UnixNano())))
		name := source
		if query != "" {
			name += ": " + query
		}
		if boolean("shuffle", true) {
			name += " (shuffled)"
		}
		if len(tracks) == 0 {
			rt.setMessage("queue build found nothing: " + name)
			return map[string]any{"ok": false, "error": st.message}, true
		}
		rt.replaceQueue(tracks, name, boolean("play", true), 0)
		return rt.queueSnapshot(), true
	case "playlist-load":
		id := str("playlist_id")
		if id == "" {
			id = str("id")
		}
		if id == "" {
			return map[string]any{"ok": false, "error": "playlist-load: playlist_id required"}, true
		}
		if isLocalSystemPlaylist(id) {
			sp := findSystemPlaylist(st.library, id)
			if sp == nil {
				return map[string]any{"ok": false, "error": "unknown system playlist: " + id}, true
			}
			tracks := append([]player.Track{}, sp.Tracks...)
			if boolean("shuffle", false) {
				rand.Shuffle(len(tracks), func(i, j int) { tracks[i], tracks[j] = tracks[j], tracks[i] })
			} else if str("sort") != "" {
				tracks = player.SortTracks(tracks, str("sort"))
			}
			if boolean("append", false) {
				rt.appendQueue(tracks, sp.Name, boolean("next", false))
			} else {
				rt.replaceQueue(tracks, sp.Name, boolean("play", true), 0)
			}
			return rt.queueSnapshot(), true
		}
		rt.setMessage("loading playlist " + id + "…")
		rt.requestPlaylistLoad(id, boolean("shuffle", false), boolean("play", true), boolean("append", false), boolean("next", false), str("sort"))
		return map[string]any{"ok": true, "message": st.message}, true
	case "playlist-save":
		name := strings.TrimSpace(str("name"))
		if name == "" {
			name = st.queueName
		}
		if name == "" {
			return map[string]any{"ok": false, "error": "playlist-save: name required"}, true
		}
		var ids []string
		for _, t := range st.queue {
			if !strings.HasPrefix(t.ID, "m3u:") {
				ids = append(ids, t.ID)
			}
		}
		if len(ids) == 0 {
			return map[string]any{"ok": false, "error": "playlist-save: queue has no library tracks"}, true
		}
		rt.setMessage("saving playlist " + name + "…")
		rt.requestPlaylistSave(name, ids)
		return map[string]any{"ok": true, "message": st.message}, true
	case "m3u-load":
		path := str("path")
		b, err := os.ReadFile(path)
		if err != nil {
			return map[string]any{"ok": false, "error": "m3u-load: " + err.Error()}, true
		}
		tracks := matchLibrary(parseM3U(string(b), filepath.Dir(path)), st.library)
		if boolean("shuffle", false) {
			rand.Shuffle(len(tracks), func(i, j int) { tracks[i], tracks[j] = tracks[j], tracks[i] })
		}
		if len(tracks) == 0 {
			return map[string]any{"ok": false, "error": "m3u-load: no entries in " + path}, true
		}
		rt.replaceQueue(tracks, filepath.Base(path), boolean("play", true), 0)
		return rt.queueSnapshot(), true
	}
	return nil, false
}

// ---- system playlists (oz dec 13 ~21:04 cst) ----
// pregenerated from library groupings, same as web ui sections:
// suno, suno legacy (v45-originals), suno published, each
// soundcloud account slug, yung innanet, yung innanet stems,
// each downloaded artist (youtube/soundcloud/suno artists),
// plus all. ids are sys:... and resolve locally, no api round
// trip; api mirrors them in _system-playlists.js.
//
// dedupe (oz dec 16, 2026): byArtist takes every source and a
// soundcloud artist was its account slug (display name since
// dec 18, 2026; slug in Track.Account -- playlist ids and
// mine/others key on the slug, names show the display name), so
// "eraser_pp4l" and
// "soundcloud · eraser_pp4l" listed the same tracks twice
// (34 pairs, plus sys:suno == sys:artist:ożmøs). listing keeps
// the first playlist per identical track set; suppressed ids
// still resolve in findSystemPlaylist.

// oz's own soundcloud accounts (oz dec 16, 2026): nov 27 sweep
// 27 + err0r500 + its-yung-toast (seed strays). pond-added
// soundcloud is other folks. mirrors _system-playlists.js.
var scMine = map[string]bool{}

func init() {
	for _, name := range strings.Fields(
		"an-kal-x-bad beware-the-microcosm di-sin-terr0r dj-ongakuma " +
			"doxcat dustemane err0r500 fleye-skeye frumdust its-yung-toast " +
			"killa-vanilla kybalious legion-pb lofi-blowfly m-avrelivs m0ct " +
			"magick-johnson noko-sageru oof-x-uwu our-lady-of-beats ozmos-dg " +
			"ozshaman oztex ozzmotik re-percent-sign syzygy-antithesis " +
			"trxsmxgistus user-419089251 wachteck") {
		scMine[name] = true
	}
}

type systemPlaylist struct {
	ID     string
	Name   string
	Tracks []player.Track
}

func allSystemPlaylists(library map[string]player.Track) []systemPlaylist {
	byArtist := map[string][]player.Track{}
	bySC := map[string][]player.Track{}
	displayName := map[string]string{}
	var all, suno, legacy, published, yin, stems []player.Track
	var scMineTracks, scOtherTracks []player.Track
	for _, t := range library {
		// artist renames (888hgc dec 17, ozmos -> ożmøs
		// dec 18): group under the canonical name even if
		// the library map still carries the old spelling,
		// so the 576+1 split merges into one playlist.
		t = normalizeTrackArtist(t)
		all = append(all, t)
		// soundcloud grouping key = account slug, renamed
		// slugs keep their canonical ids (888hgc -> hgc,
		// ozmos -> ożmøs); display name is the label.
		scKey := renameArtist(t.Account)
		if scKey == "" {
			scKey = t.Artist
		}
		if t.Artist != "" {
			key := t.Artist
			if t.Source == "soundcloud" {
				key = scKey
			}
			byArtist[key] = append(byArtist[key], t)
			if _, ok := displayName[key]; !ok {
				displayName[key] = t.Artist
			}
		}
		switch t.Source {
		case "suno":
			suno = append(suno, t)
			if t.SunoGroup == "v45-originals" {
				legacy = append(legacy, t)
			} else if t.SunoGroup == "published" {
				published = append(published, t)
			}
		case "soundcloud":
			bySC[scKey] = append(bySC[scKey], t)
			if scMine[t.Account] || (t.Account == "" && scMine[t.Artist]) {
				scMineTracks = append(scMineTracks, t)
			} else {
				scOtherTracks = append(scOtherTracks, t)
			}
		case "yung-innanet":
			yin = append(yin, t)
		case "stems":
			stems = append(stems, t)
		}
	}
	sortTracks := func(ts []player.Track) []player.Track {
		sort.Slice(ts, func(i, j int) bool {
			if ts[i].Artist != ts[j].Artist {
				return strings.ToLower(ts[i].Artist) < strings.ToLower(ts[j].Artist)
			}
			if ts[i].Album != ts[j].Album {
				return strings.ToLower(ts[i].Album) < strings.ToLower(ts[j].Album)
			}
			if ts[i].Title != ts[j].Title {
				return strings.ToLower(ts[i].Title) < strings.ToLower(ts[j].Title)
			}
			return ts[i].ID < ts[j].ID
		})
		return ts
	}
	out := []systemPlaylist{}
	add := func(id, name string, ts []player.Track) {
		if len(ts) > 0 {
			out = append(out, systemPlaylist{id, name, sortTracks(ts)})
		}
	}
	add("sys:all", "all tracks", all)
	add("sys:suno", "suno", suno)
	add("sys:suno-legacy", "suno legacy", legacy)
	add("sys:suno-published", "suno published", published)
	add("sys:yung-innanet", "yung innanet", yin)
	add("sys:stems", "yung innanet instrumental stems", stems)
	// individual accounts before aggregates, plain name (oz
	// dec 17: dedupe buried hgc/morbid under "soundcloud ·";
	// one listing per exact duplicate pair, prefix only when a
	// divergent artist playlist of same name also lists).
	scNames := make([]string, 0, len(bySC))
	for name := range bySC {
		scNames = append(scNames, name)
	}
	sort.Strings(scNames)
	for _, name := range scNames {
		label := displayName[name]
		if label == "" {
			label = name
		}
		if artist, ok := byArtist[name]; ok &&
			!sameTrackIDs(artist, bySC[name]) {
			label = "soundcloud · " + label
		}
		add("sys:sc:"+name, label, bySC[name])
	}
	artistNames := make([]string, 0, len(byArtist))
	for name := range byArtist {
		artistNames = append(artistNames, name)
	}
	sort.Strings(artistNames)
	for _, name := range artistNames {
		label := displayName[name]
		if label == "" {
			label = name
		}
		add("sys:artist:"+name, label, byArtist[name])
	}
	add("sys:sc-mine", "soundcloud · mine", scMineTracks)
	add("sys:sc-others", "soundcloud · other folks", scOtherTracks)
	return out
}

func sameTrackIDs(a, b []player.Track) bool {
	if len(a) != len(b) {
		return false
	}
	ids := map[string]bool{}
	for _, t := range a {
		ids[t.ID] = true
	}
	for _, t := range b {
		if !ids[t.ID] {
			return false
		}
	}
	return true
}

// listing view: one playlist per identical track set.
func systemPlaylists(library map[string]player.Track) []systemPlaylist {
	seen := map[string]bool{}
	out := []systemPlaylist{}
	for _, sp := range allSystemPlaylists(library) {
		ids := make([]string, len(sp.Tracks))
		for i, t := range sp.Tracks {
			ids[i] = t.ID
		}
		sort.Strings(ids)
		key := strings.Join(ids, "\x00")
		if seen[key] {
			continue
		}
		seen[key] = true
		out = append(out, sp)
	}
	return out
}

// isLocalSystemPlaylist: sys: ids the daemon derives from
// the library itself. sys:dl:<key> downloaded-source
// playlists (oz dec 22 2026: pond records download facts,
// la.playa derives sys:dl: playlists api-side) are NOT
// local -- they resolve through GET /player/playlist like
// manual playlists. treating every sys: id as local made
// sys:dl: loads fail "unknown system playlist" (oz dec 30
// 2026, mexican music starter).
func isLocalSystemPlaylist(id string) bool {
	return strings.HasPrefix(id, "sys:") &&
		!strings.HasPrefix(id, "sys:dl:")
}

func findSystemPlaylist(library map[string]player.Track, id string) *systemPlaylist {
	// legacy artist ids resolve to the renamed playlist
	// (888hgc -> hgc dec 17; ozmos -> ożmøs dec 18, so
	// sys:artist:ozmos still resolves).
	for prefix, renamed := range artistRenames {
		for _, kind := range []string{"sys:sc:", "sys:artist:"} {
			if id == kind+prefix {
				id = kind + renamed
			}
		}
	}
	// aliases included: a deduped-away id still resolves.
	for _, sp := range allSystemPlaylists(library) {
		if sp.ID == id {
			found := sp
			return &found
		}
	}
	return nil
}
