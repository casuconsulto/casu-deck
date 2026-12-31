package daemon

import (
	"math/rand"
	"strings"
	"testing"

	"laplaya/internal/config"
	"laplaya/internal/player"
)

func testLibrary() map[string]player.Track {
	tracks := []player.Track{
		{ID: "1", Title: "Arms Dealer", Artist: "0xdade", Source: "soundcloud", AudioURL: "https://x/1.mp3"},
		{ID: "2", Title: "Beta", Artist: "0xdade", Source: "soundcloud", AudioURL: "https://x/2.mp3"},
		{ID: "3", Title: "Gamma", Artist: "morbid", Source: "soundcloud", AudioURL: "https://x/3.mp3"},
		{ID: "4", Title: "Delta", Artist: "ozmos", Source: "suno", SunoGroup: "v45-originals", AudioURL: "https://x/4.mp3"},
		{ID: "5", Title: "Epsilon", Artist: "ozmos", Source: "suno", SunoGroup: "published", AudioURL: "https://x/5.mp3"},
		{ID: "6", Title: "Zeta", Artist: "yung innanet", Source: "yung-innanet", Album: "unstable", AudioURL: "https://x/6.mp3"},
		{ID: "7", Title: "page fault [instrumental]", Artist: "yung innanet instrumental stems", Source: "stems", Album: "unstable", AudioURL: "https://x/7.mp3"},
		{ID: "8", Title: "Eta", Artist: "vap0r", Source: "youtube", AudioURL: "https://x/8.mp3"},
	}
	lib := map[string]player.Track{}
	for _, t := range tracks {
		lib[t.ID] = t
	}
	return lib
}

func TestNextFeedback(t *testing.T) {
	if got := nextFeedback(0, -1, "off"); !strings.Contains(got, "queue empty") {
		t.Fatalf("empty: %q", got)
	}
	if got := nextFeedback(1, 0, "off"); !strings.Contains(got, "end of queue (1/1)") {
		t.Fatalf("single: %q", got)
	}
	if got := nextFeedback(3, 2, "off"); !strings.Contains(got, "end of queue (3/3)") {
		t.Fatalf("end: %q", got)
	}
	if got := nextFeedback(3, 1, "one"); !strings.Contains(got, "repeat-one") {
		t.Fatalf("repeat one: %q", got)
	}
}

func TestBuildQueueTracks(t *testing.T) {
	lib := testLibrary()
	artist := buildQueueTracks(lib, "artist", "0xdade", false, 200, nil)
	if len(artist) != 2 || artist[0].Title != "Arms Dealer" {
		t.Fatalf("artist build: %+v", artist)
	}
	search := buildQueueTracks(lib, "search", "dealer", false, 200, nil)
	if len(search) != 1 || search[0].ID != "1" {
		t.Fatalf("search build: %+v", search)
	}
	all := buildQueueTracks(lib, "all", "", true, 3, rand.New(rand.NewSource(1)))
	if len(all) != 3 {
		t.Fatalf("all shuffled capped: %d", len(all))
	}
}

func TestSystemPlaylists(t *testing.T) {
	lib := testLibrary()
	lists := systemPlaylists(lib)
	byID := map[string]int{}
	for _, sp := range lists {
		byID[sp.ID] = len(sp.Tracks)
	}
	want := map[string]int{
		"sys:all": 8, "sys:suno": 2, "sys:suno-legacy": 1,
		"sys:suno-published": 1, "sys:yung-innanet": 1, "sys:stems": 1,
		"sys:sc:0xdade": 2, "sys:sc:morbid": 1,
		"sys:sc-others":    3,
		"sys:artist:vap0r": 1,
	}
	// dedupe (oz dec 16): identical track sets list once --
	// artist:0xdade/morbid == sc:*, artist:ozmos == sys:suno,
	// artist:yung innanet == sys:yung-innanet, stems artist ==
	// sys:stems. suppressed ids still resolve as aliases.
	for _, id := range []string{
		"sys:artist:0xdade", "sys:artist:morbid",
		"sys:artist:ozmos", "sys:artist:yung innanet",
		"sys:artist:yung innanet instrumental stems",
	} {
		if _, listed := byID[id]; listed {
			t.Fatalf("%s listed despite identical track set", id)
		}
		if findSystemPlaylist(lib, id) == nil {
			t.Fatalf("%s alias does not resolve", id)
		}
	}
	if got := findSystemPlaylist(lib, "sys:artist:0xdade"); len(got.Tracks) != 2 {
		t.Fatalf("alias tracks lost: %d", len(got.Tracks))
	}
	// plain account names (oz dec 17 hgc/morbid)
	for _, sp := range lists {
		if sp.ID == "sys:sc:morbid" && sp.Name != "morbid" {
			t.Fatalf("morbid playlist name buried: %q", sp.Name)
		}
	}
	for id, n := range want {
		if byID[id] != n {
			t.Fatalf("%s = %d, want %d (all: %v)", id, byID[id], n, byID)
		}
	}
	if findSystemPlaylist(lib, "sys:nope") != nil {
		t.Fatal("unknown system playlist resolved")
	}
}

// display names (oz dec 18, 2026): artist is the account's actual
// name, slug in Account. playlist ids + mine/others key on the
// slug; names show the display name.
func TestSystemPlaylistsDisplayNames(t *testing.T) {
	lib := map[string]player.Track{
		"1": {ID: "1", Title: "2", Artist: "Morbid", Account: "morbid", Source: "soundcloud"},
		"2": {ID: "2", Title: "aphid", Artist: "A N . K A L × B A D", Account: "an-kal-x-bad", Source: "soundcloud"},
		"3": {ID: "3", Title: "x", Artist: "hgc", Account: "888hgc", Source: "soundcloud"},
	}
	// allSystemPlaylists, not the listing: sc-mine here is the
	// same set as the individual an-kal-x-bad playlist, so the
	// listing dedupes it away (alias still resolves).
	lists := allSystemPlaylists(lib)
	byID := map[string]systemPlaylist{}
	for _, sp := range lists {
		byID[sp.ID] = sp
	}
	if sp, ok := byID["sys:sc:morbid"]; !ok || sp.Name != "Morbid" {
		t.Fatalf("morbid display playlist: %+v", lists)
	}
	if sp, ok := byID["sys:sc:an-kal-x-bad"]; !ok || sp.Name != "A N . K A L × B A D" {
		t.Fatalf("seed display playlist: %+v", lists)
	}
	if _, ok := byID["sys:sc:hgc"]; !ok {
		t.Fatalf("hgc ids kept: %+v", lists)
	}
	if sp := byID["sys:sc-mine"]; len(sp.Tracks) != 1 || sp.Tracks[0].ID != "2" {
		t.Fatalf("mine keys on slug: %+v", sp)
	}
	if sp := byID["sys:sc-others"]; len(sp.Tracks) != 2 {
		t.Fatalf("others keys on slug: %+v", sp)
	}
	if findSystemPlaylist(lib, "sys:artist:morbid") == nil {
		t.Fatal("artist alias by slug does not resolve")
	}
}

func TestParseM3U(t *testing.T) {
	content := "#EXTM3U\n#EXTINF:123,0xdade - Arms Dealer\nhttps://x/1.mp3\n" +
		"#EXTINF:-1,Local Song\nlocal.mp3\n# comment\n\nhttps://x/9.mp3\n"
	tracks := parseM3U(content, "/music")
	if len(tracks) != 3 {
		t.Fatalf("entries: %+v", tracks)
	}
	if tracks[0].Artist != "0xdade" || tracks[0].Title != "Arms Dealer" {
		t.Fatalf("extinf: %+v", tracks[0])
	}
	if tracks[1].AudioURL != "/music/local.mp3" {
		t.Fatalf("relative path: %+v", tracks[1])
	}
	matched := matchLibrary(tracks, testLibrary())
	if matched[0].ID != "1" {
		t.Fatalf("library match by url: %+v", matched[0])
	}
	if matched[2].ID != "m3u:https://x/9.mp3" {
		t.Fatalf("unmatched keeps m3u id: %+v", matched[2])
	}
}

func TestAppendQueueNextAndLast(t *testing.T) {
	lib := testLibrary()
	rt := testRuntime(&config.Config{CacheDir: t.TempDir()})
	rt.st.index = 0
	rt.st.queue = []player.Track{lib["1"], lib["2"]}
	rt.appendQueue([]player.Track{lib["3"]}, "morbid", true)
	if len(rt.st.queue) != 3 || rt.st.queue[1].ID != "3" || rt.st.index != 0 {
		t.Fatalf("queue next insert: %+v index %d", rt.st.queue, rt.st.index)
	}
	rt.appendQueue([]player.Track{lib["4"], lib["5"]}, "suno", false)
	if len(rt.st.queue) != 5 || rt.st.queue[4].ID != "5" {
		t.Fatalf("queue last append: %+v", rt.st.queue)
	}
	empty := testRuntime(&config.Config{CacheDir: t.TempDir()})
	empty.appendQueue([]player.Track{lib["6"]}, "yung innanet", false)
	if len(empty.st.queue) != 1 || empty.st.index != 0 {
		t.Fatalf("append into empty: %+v index %d", empty.st.queue, empty.st.index)
	}
}

func TestQueueVersionBumpsOnlyOnChange(t *testing.T) {
	lib := testLibrary()
	st := &state{index: 0, queueName: "x",
		queue: []player.Track{lib["1"], lib["2"]}}
	v1 := queueVersion(st)
	if queueVersion(st) != v1 {
		t.Fatal("stable queue must keep version across polls")
	}
	st.queue = append(st.queue, lib["3"])
	if queueVersion(st) != v1+1 {
		t.Fatal("append must bump version")
	}
	st.index = 1
	if queueVersion(st) != v1+1 {
		t.Fatal("index change must not bump contents version")
	}
	st.queue = nil
	st.index = -1
	if queueVersion(st) != v1+2 {
		t.Fatal("clear must bump version (real empty lands)")
	}
}

// oz dec 17 13:56 cst: queue-play on the current track
// resumes it, never restarts/queues it as a new one.
func TestQueuePlayCurrentResumesNotRestarts(t *testing.T) {
	lib := testLibrary()
	rt := testRuntime(&config.Config{CacheDir: t.TempDir()})
	rt.st.queue = []player.Track{lib["1"], lib["2"]}
	rt.st.index = 0
	rt.st.position = 42
	rt.st.playing = false // paused current

	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: []byte(`{"index":0}`)})
	if !rt.st.playing || rt.st.position != 42 ||
		rt.st.loading || len(rt.st.queue) != 2 {
		t.Fatalf("paused current must resume in place: "+
			"playing=%v pos=%v loading=%v queue=%d",
			rt.st.playing, rt.st.position, rt.st.loading,
			len(rt.st.queue))
	}
	if !strings.Contains(rt.st.message, "resumed") {
		t.Fatalf("resume message: %q", rt.st.message)
	}

	// already playing: no-op, position untouched
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: []byte(`{"index":0}`)})
	if rt.st.position != 42 || rt.st.loading ||
		!strings.Contains(rt.st.message, "already playing") {
		t.Fatalf("playing current must no-op: pos=%v "+
			"loading=%v msg=%q", rt.st.position,
			rt.st.loading, rt.st.message)
	}

	// stopped current: fresh play from the top
	rt.st.playing, rt.st.stopped = false, true
	rt.applyCmd(Cmd{Cmd: "queue-play",
		Args: []byte(`{"index":0}`)})
	if !rt.st.playing || rt.st.position != 0 {
		t.Fatalf("stopped current must restart: "+
			"playing=%v pos=%v", rt.st.playing,
			rt.st.position)
	}
}

func TestQueueSortPreservesCurrent(t *testing.T) {
	cfg := &config.Config{CacheDir: t.TempDir()}
	st := &state{index: 1, playing: true,
		library: testLibrary(),
		queue: []player.Track{
			{ID: "3", Title: "Gamma", Artist: "morbid"},
			{ID: "2", Title: "Beta", Artist: "0xdade"},
			{ID: "1", Title: "Arms Dealer", Artist: "0xdade"},
		}}
	rt := &runtime{cfg: cfg, st: st}
	resp, handled := rt.applyQueue(
		Cmd{Cmd: "queue-sort"},
		map[string]any{"sort": "title:asc"})
	if !handled || resp["ok"] != true {
		t.Fatalf("queue-sort: %v %v", handled, resp)
	}
	if st.queue[0].ID != "1" || st.queue[2].ID != "3" {
		t.Fatalf("order: %+v", st.queue)
	}
	if st.index != 1 || st.queue[st.index].ID != "2" ||
		!st.playing {
		t.Fatalf("current not preserved: index=%d playing=%v",
			st.index, st.playing)
	}
}

// oz dec 17 2026 14:05 cst: shift/ctrl multi-select,
// delete removes; current playing track protected.
func TestRemoveQueueIndices(t *testing.T) {
	q := []player.Track{{ID: "1"}, {ID: "2"}, {ID: "3"},
		{ID: "4"}, {ID: "5"}}
	// sweep over playing current (index 2): kept, index
	// follows it to its new slot.
	out, idx, removed, kept := removeQueueIndices(
		q, 2, true, []int{0, 1, 2, 4, 4, 99})
	if removed != 3 || !kept || idx != 0 ||
		len(out) != 2 || out[0].ID != "3" || out[1].ID != "4" {
		t.Fatalf("playing sweep: out=%v idx=%d removed=%d kept=%v",
			out, idx, removed, kept)
	}
	// paused current removable; index lands on slid-in.
	out, idx, removed, kept = removeQueueIndices(
		q, 2, false, []int{2, 3})
	if removed != 2 || kept || idx != 2 ||
		len(out) != 3 || out[2].ID != "5" {
		t.Fatalf("paused current: out=%v idx=%d removed=%d kept=%v",
			out, idx, removed, kept)
	}
	// remove all but current while playing.
	out, idx, removed, kept = removeQueueIndices(
		q, 4, true, []int{0, 1, 2, 3, 4})
	if removed != 4 || !kept || idx != 0 ||
		len(out) != 1 || out[0].ID != "5" {
		t.Fatalf("keep only current: out=%v idx=%d removed=%d",
			out, idx, removed)
	}
	// no current: index stays -1.
	out, idx, removed, _ = removeQueueIndices(
		q, -1, false, []int{0})
	if idx != -1 || removed != 1 || len(out) != 4 {
		t.Fatalf("no current: idx=%d removed=%d", idx, removed)
	}
}

// 888hgc -> hgc (oz dec 17): ingest rename, system playlist
// named hgc with sys:sc:hgc/sys:artist:hgc ids, legacy ids
// resolve as aliases, search matches hgc and the old term.
func TestArtistRenameHgc(t *testing.T) {
	tracks := parseLibrary([]byte(
		`[{"id":"sc:h1","title":"H1","artist":"888hgc","source":"soundcloud"},` +
			`{"id":"sc:h2","title":"H2","artist":"888hgc","source":"soundcloud"},` +
			`{"id":"suno:a","title":"A","artist":"oz","source":"suno"}]`))
	for _, tr := range tracks {
		if tr.Artist == "888hgc" {
			t.Fatalf("ingest kept 888hgc: %+v", tr)
		}
	}
	library := map[string]player.Track{}
	for _, tr := range tracks {
		library[tr.ID] = tr
	}
	// even a library map still carrying the old name groups hgc
	library["sc:h1"] = player.Track{ID: "sc:h1", Title: "H1",
		Artist: "888hgc", Source: "soundcloud"}
	var listing []string
	for _, sp := range systemPlaylists(library) {
		listing = append(listing, sp.ID+"="+sp.Name)
		if strings.Contains(sp.ID, "888hgc") ||
			strings.Contains(sp.Name, "888hgc") {
			t.Fatalf("listing still 888hgc: %v", listing)
		}
	}
	found := false
	for _, entry := range listing {
		if entry == "sys:sc:hgc=hgc" {
			found = true
		}
	}
	if !found {
		t.Fatalf("no sys:sc:hgc=hgc in listing: %v", listing)
	}
	for _, id := range []string{"sys:sc:hgc", "sys:artist:hgc",
		"sys:sc:888hgc", "sys:artist:888hgc"} {
		sp := findSystemPlaylist(library, id)
		if sp == nil || len(sp.Tracks) != 2 || sp.Name != "hgc" {
			t.Fatalf("find %s: %+v", id, sp)
		}
		for _, tr := range sp.Tracks {
			if tr.Artist != "hgc" {
				t.Fatalf("playlist track artist: %+v", tr)
			}
		}
	}
	// search: hgc matches, 888hgc alias term matches too
	for _, q := range []string{"hgc", "888hgc"} {
		got := buildQueueTracks(library, "search", q, false, 10, nil)
		if len(got) != 2 {
			t.Fatalf("search %q: %d tracks", q, len(got))
		}
		got = buildQueueTracks(library, "artist", q, false, 10, nil)
		if len(got) != 2 {
			t.Fatalf("artist build %q: %d tracks", q, len(got))
		}
	}
	// station advertisement artist renamed at parse
	s := parseStationState(map[string]any{"phase": "playing",
		"current": map[string]any{"track_id": "sc:h1",
			"title": "H1", "artist": "888hgc"}})
	if s.Current.Artist != "hgc" ||
		!strings.Contains(stationLabel(s), "H1 -- hgc") {
		t.Fatalf("station artist: %+v label %q",
			s.Current, stationLabel(s))
	}
}

// oz dec 18 2026 14:51 cst: library shift/ctrl
// multi-select like queue; play/queue/cast/delete act
// on the whole selection in display order.
func TestLibrarySelectionBlock(t *testing.T) {
	lib := testLibrary()
	rt := testRuntime(&config.Config{CacheDir: t.TempDir()})
	rt.st.library = lib
	rt.st.queue = []player.Track{lib["1"]}
	rt.st.index = 0
	// queue-next block preserves order (not reversed)
	rt.playTracks([]string{"3", "2", "gone"}, "queue", true)
	if len(rt.st.queue) != 3 || rt.st.queue[1].ID != "3" ||
		rt.st.queue[2].ID != "2" {
		t.Fatalf("queue-next block: %+v", rt.st.queue)
	}
	if !strings.Contains(rt.st.message, "1 unknown") {
		t.Fatalf("unknown named: %q", rt.st.message)
	}
	// play replaces queue with selection, first plays
	rt.playTracks([]string{"4", "5"}, "play-track", false)
	if len(rt.st.queue) != 2 || rt.st.index != 0 ||
		rt.st.queue[0].ID != "4" || !rt.st.playing {
		t.Fatalf("play selection: %+v index %d",
			rt.st.queue, rt.st.index)
	}
	// delete removes selected from queue, current kept
	rt.st.queue = []player.Track{lib["1"], lib["2"],
		lib["3"], lib["2"]}
	rt.st.index = 1
	rt.st.playing, rt.st.stopped = true, false
	resp, handled := rt.applyQueue(
		Cmd{Cmd: "queue-remove-tracks"},
		map[string]any{"track_ids": []any{"2", "3"}})
	if !handled || resp["removed"] != 2 ||
		resp["kept_current"] != true ||
		len(rt.st.queue) != 2 ||
		rt.st.queue[rt.st.index].ID != "2" {
		t.Fatalf("remove-tracks: %v queue %+v index %d",
			resp, rt.st.queue, rt.st.index)
	}
	// track_ids arg beats bare track_id; empty falls back
	ids := trackIDsArg(map[string]any{
		"track_id":  "1",
		"track_ids": []any{"2", "", "3"}})
	if len(ids) != 2 || ids[0] != "2" {
		t.Fatalf("trackIDsArg: %v", ids)
	}
}

// ozmos -> ożmøs canonical (oz dec 18): ingest rename
// merges the split spelling into one artist playlist,
// legacy sys:artist:ozmos resolves, both spellings search.
func TestArtistRenameOzmosCanonical(t *testing.T) {
	tracks := parseLibrary([]byte(
		`[{"id":"suno:1","title":"the m00n","artist":"ozmos","source":"suno"},` +
			`{"id":"suno:2","title":"two","artist":"ożmøs","source":"suno"},` +
			`{"id":"suno:3","title":"three","artist":"Ozmos","source":"suno"},` +
			`{"id":"sc:h1","title":"H1","artist":"888hgc","source":"soundcloud"}]`))
	for _, tr := range tracks[:3] {
		if tr.Artist != "ożmøs" {
			t.Fatalf("ingest kept %q: %+v", tr.Artist, tr)
		}
	}
	if tracks[3].Artist != "hgc" {
		t.Fatalf("888hgc rename regressed: %+v", tracks[3])
	}
	library := map[string]player.Track{}
	for _, tr := range tracks {
		library[tr.ID] = tr
	}
	// even a library map still carrying ozmos groups canonical
	library["suno:1"] = player.Track{ID: "suno:1",
		Title: "the m00n", Artist: "ozmos", Source: "suno"}
	for _, sp := range systemPlaylists(library) {
		if strings.Contains(sp.ID, "ozmos") ||
			sp.Name == "ozmos" {
			t.Fatalf("listing still ozmos: %s=%s", sp.ID, sp.Name)
		}
	}
	for _, id := range []string{"sys:artist:ożmøs",
		"sys:artist:ozmos"} {
		sp := findSystemPlaylist(library, id)
		if sp == nil || len(sp.Tracks) != 3 || sp.Name != "ożmøs" {
			t.Fatalf("find %s: %+v", id, sp)
		}
		for _, tr := range sp.Tracks {
			if tr.Artist != "ożmøs" {
				t.Fatalf("playlist track artist: %+v", tr)
			}
		}
	}
	for _, q := range []string{"ozmos", "ożmøs"} {
		if got := buildQueueTracks(library, "search", q,
			false, 10, nil); len(got) != 3 {
			t.Fatalf("search %q: %d tracks", q, len(got))
		}
		if got := buildQueueTracks(library, "artist", q,
			false, 10, nil); len(got) != 3 {
			t.Fatalf("artist build %q: %d tracks", q, len(got))
		}
	}
}

// oz dec 21 2026: per-track runtime in queue rows.
// duration_ms rides queue entries only when known;
// absent = unknown (--:-- client-side), present 0 real.
func TestQueueEntryDurationMs(t *testing.T) {
	dur := 185000.0
	zero := 0.0
	known := queueEntry(player.Track{
		ID: "a", Title: "t", Artist: "x", DurationMS: &dur})
	if known["duration_ms"] != 185000.0 {
		t.Fatalf("known duration_ms: %+v", known)
	}
	unknown := queueEntry(player.Track{
		ID: "b", Title: "u", Artist: "y"})
	if _, ok := unknown["duration_ms"]; ok {
		t.Fatalf("unknown must omit duration_ms: %+v", unknown)
	}
	realZero := queueEntry(player.Track{
		ID: "c", Title: "v", Artist: "z", DurationMS: &zero})
	if v, ok := realZero["duration_ms"]; !ok || v != 0.0 {
		t.Fatalf("real zero must stay on wire: %+v", realZero)
	}
}

func TestQueueVersionBumpsOnDurationLearned(t *testing.T) {
	st := &state{index: 0, queueName: "x",
		queue: []player.Track{{ID: "1", Title: "t"}}}
	v1 := queueVersion(st)
	if queueVersion(st) != v1 {
		t.Fatal("stable queue must keep version across polls")
	}
	dur := 185000.0
	st.queue[0].DurationMS = &dur
	if queueVersion(st) != v1+1 {
		t.Fatal("duration learned late must bump version")
	}
	if queueVersion(st) != v1+1 {
		t.Fatal("learned duration must then stay stable")
	}
	zero := 0.0
	st.queue[0].DurationMS = &zero
	if queueVersion(st) != v1+2 {
		t.Fatal("duration change to real 0 must bump version")
	}
	st.queue[0].DurationMS = nil
	if queueVersion(st) != v1+3 {
		t.Fatal("unknown vs real 0 must bump version")
	}
}

func TestStatusSnapshotQueueCarriesDurationMs(t *testing.T) {
	dur := 185000.0
	rt := testRuntime(&config.Config{CacheDir: t.TempDir()})
	rt.st.queue = []player.Track{
		{ID: "a", Title: "t", Artist: "x", DurationMS: &dur},
		{ID: "b", Title: "u", Artist: "y"},
	}
	rt.st.index = 0
	snap := statusSnapshot(rt.cfg, rt.st)
	q, ok := snap["queue"].([]map[string]any)
	if !ok || len(q) != 2 {
		t.Fatalf("status queue: %+v", snap["queue"])
	}
	if q[0]["duration_ms"] != 185000.0 {
		t.Fatalf("status queue[0] duration_ms: %+v", q[0])
	}
	if _, ok := q[1]["duration_ms"]; ok {
		t.Fatalf("status queue[1] must omit unknown: %+v", q[1])
	}
	qs := rt.queueSnapshot()
	qq, ok := qs["queue"].([]map[string]any)
	if !ok || len(qq) != 2 || qq[0]["duration_ms"] != 185000.0 {
		t.Fatalf("queue verb snapshot: %+v", qs["queue"])
	}
	if _, ok := qq[1]["duration_ms"]; ok {
		t.Fatalf("queue verb must omit unknown: %+v", qq[1])
	}
}

// oz dec 30 2026: sys:dl: downloaded-source playlists are
// derived api-side, not daemon-local; playlist-load must
// route them to the api fetch, not "unknown system
// playlist". unknown local sys: ids still error.
func TestPlaylistLoadSysDLRoutesToAPI(t *testing.T) {
	rt := testRuntime(&config.Config{CacheDir: t.TempDir()})
	rt.st.library = testLibrary()
	resp, handled := rt.applyQueue(
		Cmd{Cmd: "playlist-load"},
		map[string]any{"playlist_id": "sys:dl:youtube:PLGJe0fOpLLlQ"})
	if !handled || resp["ok"] != true {
		t.Fatalf("sys:dl load: %v %v", handled, resp)
	}
	resp, _ = rt.applyQueue(
		Cmd{Cmd: "playlist-load"},
		map[string]any{"playlist_id": "sys:nope"})
	if resp["ok"] != false {
		t.Fatalf("unknown sys load should error: %v", resp)
	}
	if isLocalSystemPlaylist("sys:dl:youtube:x") ||
		!isLocalSystemPlaylist("sys:artist:x") ||
		isLocalSystemPlaylist("pl_123") {
		t.Fatal("isLocalSystemPlaylist classification wrong")
	}
}
