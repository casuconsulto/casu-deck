package daemon

// la.cast daemon lane (docs/la-cast.md slice 1): cast
// commands ride the same command lane as player commands.
// oz-initiated (local/palette) executes directly;
// agent-initiated (origin mcp) is approval-carded by
// default -- putting sound/picture on a tv in shared
// space is an outward act, and oz has not ruled
// otherwise (spec proposal, default carded). the gate is
// the existing policy machinery: cast cmds are gated
// like playback, classes cast.launch / cast.control /
// cast, default ask; [approval] policy.cast=always is
// oz's explicit ungate. mode=auto deliberately does NOT
// ungate cast (policy.go only auto-approves
// playbackCmds).
//
// execution is async: discovery alone can take the ssdp
// window, and no network runs on the main loop. the
// verb returns accepted immediately; the outcome lands
// as a cast event -> status.cast + message toast + log.
// cast-status returns the last known readout at once and
// kicks a refresh, so an agent caller gets state now and
// fresh state on the next read.

import (
	"fmt"
	"runtime/debug"
	"strings"

	"laplaya/internal/cast"
	"laplaya/internal/config"
	"laplaya/internal/player"
)

func castTrackOf(t player.Track) cast.Track {
	ct := cast.Track{
		ID: t.ID, Title: t.Title, Artist: t.Artist,
		Album: t.Album, AudioURL: t.AudioURL,
	}
	if t.DurationMS != nil {
		ct.DurationMS = *t.DurationMS
	}
	return ct
}

// castCmds gate when origin=mcp, like playbackCmds.
var castCmds = map[string]bool{
	"cast-youtube": true, "cast-launch": true,
	"cast-send": true, "cast-stream": true,
	"cast-playlist": true,
	"cast-remote":   true, "cast-text": true,
	"cast-volume-up": true, "cast-volume-down": true,
	"cast-mute": true, "cast-power": true,
	"cast-input": true,
}

// castReadOnlyCmds execute at once for mcp (still
// audited): reading tv state puts nothing on the tv.
var castReadOnlyCmds = map[string]bool{
	"cast-status": true, "cast-apps": true,
	// cast-pair associates (discovery/scan/manual ip)
	// and persists [cast] ip/device. it puts nothing
	// on the tv; agent-initiated pairing is allowed
	// like status, the association itself is audited
	// via the cast event log line.
	"cast-pair": true,
}

func isCastCmd(cmd string) bool {
	return castCmds[cmd] || castReadOnlyCmds[cmd]
}

func castConfigOf(cfg *config.Config) cast.Config {
	return cast.Config{
		Enabled: cfg.CastEnabledEffective(),
		Device:  cfg.CastDevice,
		IP:      cfg.CastIP,
		// raw, not effective: "" = no explicit override,
		// so cast-send can name media-assistant-missing
		MediaAssistantID: cfg.CastMediaAssistantID,
	}
}

// castService lazily builds the service from config;
// main-loop only (applyExec / reload-config), the
// service's own mutex covers its goroutines.
func (rt *runtime) castService() *cast.Service {
	if rt.castSvc == nil {
		rt.castSvc = cast.NewService(castConfigOf(rt.cfg))
	}
	return rt.castSvc
}

func castArg(a map[string]any, keys ...string) string {
	for _, k := range keys {
		if v, ok := a[k].(string); ok &&
			strings.TrimSpace(v) != "" {
			return strings.TrimSpace(v)
		}
	}
	return ""
}

// validateCastCmd: cheap arg checks that fail instantly
// instead of after discovery. "" = valid.
func validateCastCmd(cmd string, a map[string]any) string {
	switch cmd {
	case "cast-youtube":
		raw := castArg(a, "url", "video_id", "text", "id")
		if _, err := cast.ParseYouTube(raw); err != nil {
			return err.Error()
		}
	case "cast-launch":
		if castArg(a, "name", "channel") == "" {
			return "cast-launch needs a channel name " +
				"(args.name)"
		}
	case "cast-remote":
		key := castArg(a, "key")
		if _, ok := cast.NormalizeKey(key); !ok {
			return fmt.Sprintf(
				"unknown cast key %q; keys: %s",
				key, strings.Join(
					cast.RemoteKeyNames(), " "))
		}
	case "cast-text":
		if castArg(a, "text") == "" {
			return "cast-text needs args.text"
		}
	case "cast-input":
		if _, ok := cast.InputKey(
			castArg(a, "input", "name")); !ok {
			return "unknown cast input; inputs: " +
				"hdmi1 hdmi2 hdmi3 hdmi4 tuner av"
		}
	}
	return ""
}

// applyCast dispatches one cast verb async and returns
// the accepted payload. outcome: cast event.
func (rt *runtime) applyCast(c Cmd, a map[string]any) map[string]any {
	if problem := validateCastCmd(c.Cmd, a); problem != "" {
		return map[string]any{"ok": false, "error": problem}
	}
	svc := rt.castService()
	snapshot := svc.Snapshot()
	// cast-send resolves its track on the main loop
	// (queue/library live there): explicit track_id
	// from library or queue, else the current track.
	var sendTrack cast.Track
	var sendList []cast.Track
	listName := castArg(a, "name")
	if c.Cmd == "cast-playlist" {
		if ids := trackIDsArg(a); len(ids) > 0 &&
			castArg(a, "playlist_id", "id") == "" {
			// library multi-select cast (oz dec 18):
			// selection in display order as playlist.
			tracks, _ := rt.resolveTracks(ids)
			for _, t := range tracks {
				sendList = append(sendList,
					castTrackOf(t))
			}
			if listName == "" {
				listName = "selection"
			}
		} else if id := castArg(a, "playlist_id",
			"id"); id != "" {
			sp := findSystemPlaylist(rt.st.library, id)
			if sp == nil {
				return map[string]any{"ok": false,
					"error": "cast-playlist: unknown " +
						"playlist " + id +
						" (sys: ids + queue; api " +
						"playlists: load then cast queue)"}
			}
			for _, t := range sp.Tracks {
				sendList = append(sendList, castTrackOf(t))
			}
			if listName == "" {
				listName = sp.Name
			}
		} else {
			// queue from current index (queue control)
			from := rt.st.index
			if from < 0 || from >= len(rt.st.queue) {
				from = 0
			}
			for _, t := range rt.st.queue[from:] {
				sendList = append(sendList, castTrackOf(t))
			}
			if listName == "" {
				listName = rt.st.queueName
			}
		}
		if len(sendList) == 0 {
			return map[string]any{"ok": false,
				"error": "cast-playlist: queue empty"}
		}
	}
	if c.Cmd == "cast-send" {
		id := castArg(a, "track_id", "id")
		var found bool
		if id == "" {
			if cur := rt.st.current(); cur != nil {
				sendTrack, found = castTrackOf(*cur), true
			}
		} else if t, ok := rt.st.library[id]; ok {
			sendTrack, found = castTrackOf(t), true
		} else {
			for _, t := range rt.st.queue {
				if t.ID == id {
					sendTrack, found = castTrackOf(t), true
					break
				}
			}
		}
		if !found {
			return map[string]any{"ok": false,
				"error": "cast-send: no track " +
					"(nothing playing, or unknown " +
					"track_id)"}
		}
	}
	run := func() cast.Result {
		switch c.Cmd {
		case "cast-youtube":
			return svc.YouTube(castArg(a,
				"url", "video_id", "text", "id"))
		case "cast-launch":
			return svc.Launch(castArg(a, "name", "channel"))
		case "cast-remote":
			return svc.Remote(castArg(a, "key"))
		case "cast-text":
			return svc.Text(castArg(a, "text"))
		case "cast-volume-up":
			return svc.Remote("volume-up")
		case "cast-volume-down":
			return svc.Remote("volume-down")
		case "cast-mute":
			return svc.Remote("mute")
		case "cast-power":
			return svc.Remote("power")
		case "cast-input":
			return svc.Input(castArg(a, "input", "name"))
		case "cast-send":
			return svc.SendTrack(sendTrack)
		case "cast-stream":
			u := castArg(a, "url", "text")
			if u == "" {
				u = rt.cfg.API + "/radio.mp3"
			}
			return svc.SendStream(u,
				castArg(a, "name"))
		case "cast-playlist":
			return svc.SendPlaylist(sendList, listName)
		case "cast-apps":
			return svc.Apps()
		case "cast-pair":
			return svc.Pair(castArg(a, "ip", "host"))
		default: // cast-status
			return svc.Status()
		}
	}
	go func() {
		defer func() {
			if r := recover(); r != nil {
				// recovered boundary: daemon
				// lives, entry is error
				LogPanic(rt.cfg, "cast "+c.Cmd,
					"error", r, debug.Stack())
			}
		}()
		res := run()
		select {
		case rt.events <- event{kind: "cast",
			castCmd: c.Cmd, castRes: &res}:
		case <-rt.done:
		}
	}()
	return map[string]any{
		"ok": true, "accepted": true, "cmd": c.Cmd,
		"cast": snapshot,
		"note": "outcome lands in status.cast + " +
			"message; cast-status re-reads the tv",
	}
}

// handleCastEvent: outcome -> state + toast + log.
// message is the user-facing line (success or named
// error); the bar chip renders state.label.
func (rt *runtime) handleCastEvent(ev event) {
	if ev.castRes == nil {
		return
	}
	res := *ev.castRes
	// association persists: a tv found by discovery,
	// scan, or manual pair is written to [cast] so the
	// next command (and next boot) goes straight to it
	// instead of re-discovering into a silent lan.
	if res.OK && res.PairedIP != "" &&
		rt.cfg.CastIP != res.PairedIP {
		rt.cfg.WriteINI("cast", "ip", res.PairedIP)
		rt.cfg.CastIP = res.PairedIP
	}
	if res.OK && res.PairedSerial != "" &&
		rt.cfg.CastDevice != res.PairedSerial {
		rt.cfg.WriteINI("cast", "device",
			res.PairedSerial)
		rt.cfg.CastDevice = res.PairedSerial
	}
	rt.st.castState = res.State
	rt.setMessage(res.Message)
	Log(rt.cfg, ev.castCmd+": "+res.Message)
	writeStatus(rt.cfg, rt.st)
}

// castSnapshot is the status.cast readout. before any
// cast command it still answers honestly: enabled +
// idle, known=false.
func castSnapshot(cfg *config.Config, st *state) cast.State {
	if st.castState.Label != "" {
		return st.castState
	}
	return cast.State{
		Enabled: cfg.CastEnabledEffective(),
		Label:   "idle",
	}
}

// describeCastCmd: approval-card text for cast verbs.
func describeCastCmd(c Cmd, a map[string]any) (string, bool) {
	switch c.Cmd {
	case "cast-youtube":
		return "play youtube " +
			castArg(a, "url", "video_id", "text", "id") +
			" on the tv", true
	case "cast-launch":
		return "launch " +
			castArg(a, "name", "channel") +
			" on the tv", true
	case "cast-send":
		return "cast a library song to the tv", true
	case "cast-stream":
		return "cast the station stream to the tv", true
	case "cast-playlist":
		return "cast a playlist/queue to the tv", true
	case "cast-remote":
		return "send remote key " + castArg(a, "key") +
			" to the tv", true
	case "cast-text":
		return fmt.Sprintf("type %q on the tv",
			castArg(a, "text")), true
	case "cast-volume-up":
		return "raise the tv volume", true
	case "cast-volume-down":
		return "lower the tv volume", true
	case "cast-mute":
		return "toggle tv mute", true
	case "cast-power":
		return "toggle tv power", true
	case "cast-input":
		name := castArg(a, "input", "name")
		if name == "" {
			name = "input menu"
		}
		return "switch tv input to " + name, true
	}
	return "", false
}

// ---- cast mode (oz dec 18 14:29 cst) ----
// mode=cast like stream mode, but playback lives on
// the tv: entering casts the queue from current index
// (from stream mode: casts the station stream url --
// stream+cast). transport: play/pause/toggle -> tv
// play/pause key; next/prev/queue-play/play-track ->
// move index + re-cast playlist from there (queue
// control). local decks stay stopped.
func (rt *runtime) castMode() bool {
	return rt.st.mode == "cast"
}

func (rt *runtime) castQueueFrom(index int) {
	st := rt.st
	if index < 0 {
		index = 0
	}
	if index >= len(st.queue) {
		rt.setMessage("cast mode: queue empty/end")
		return
	}
	st.index = index
	st.playing, st.stopped = true, false
	rt.applyCast(Cmd{Cmd: "cast-playlist"},
		map[string]any{"name": st.queueName})
}

func (rt *runtime) castIntercept(c Cmd,
	a map[string]any) (map[string]any, bool) {
	if !rt.castMode() {
		return nil, false
	}
	st := rt.st
	ok := func() (map[string]any, bool) {
		return map[string]any{"ok": true,
			"message": st.message}, true
	}
	switch c.Cmd {
	case "play", "pause", "toggle":
		key := "play"
		if c.Cmd == "pause" ||
			(c.Cmd == "toggle" && st.playing) {
			key = "pause"
		}
		st.playing = key == "play"
		rt.applyCast(Cmd{Cmd: "cast-remote"},
			map[string]any{"key": key})
		return ok()
	case "next":
		rt.castQueueFrom(st.index + 1)
		return ok()
	case "prev":
		rt.castQueueFrom(st.index - 1)
		return ok()
	case "queue-play", "play-index":
		f, isNum := a["index"].(float64)
		if !isNum {
			return map[string]any{"ok": false,
				"error": "queue-play: index required"}, true
		}
		rt.castQueueFrom(int(f))
		return ok()
	case "play-track":
		if ids := trackIDsArg(a); len(ids) > 1 {
			tracks, _ := rt.resolveTracks(ids)
			if len(tracks) == 0 {
				return map[string]any{"ok": false,
					"error": "play-track: no known " +
						"track_ids"}, true
			}
			st.queue = tracks
			st.queueName = "selection"
			rt.castQueueFrom(0)
			return ok()
		}
		// single selection = track_ids[1] (library window
		// multi-select shape); bare track_id older shape.
		// reading only track_id made every single play in
		// cast mode "unknown track" (oz dec 18).
		ids := trackIDsArg(a)
		id := ""
		if len(ids) == 1 {
			id = ids[0]
		}
		for i, t := range st.queue {
			if t.ID == id {
				rt.castQueueFrom(i)
				return ok()
			}
		}
		if t, found := st.library[id]; found {
			st.queue = append(st.queue[:st.index+1],
				append([]player.Track{t},
					st.queue[st.index+1:]...)...)
			rt.castQueueFrom(st.index + 1)
			return ok()
		}
		// genuinely unknown: shell library may be ahead of
		// the daemon's (new ingests). resync + name the id
		// so the retry lands and logs say which track.
		rt.requestLibrary()
		Log(rt.cfg, "cast play-track unknown track_id: "+id+
			" (library resync requested)")
		return map[string]any{"ok": false,
			"error": "play-track: unknown track " + id +
				" (library resyncing -- try again)"}, true
	case "stop":
		st.playing, st.stopped = false, true
		rt.applyCast(Cmd{Cmd: "cast-remote"},
			map[string]any{"key": "stop"})
		return ok()
	}
	return nil, false
}
