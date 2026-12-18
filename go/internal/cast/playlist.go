package cast

// station stream + playlists (oz dec 18 14:28 cst:
// "with the media assistant can i have it play the pls
// stream? and can i have it play playlists as well?").
//
// media assistant facts (MedievalApple/Media-Assistant
// readme, read dec 18): u= is a media/stream url, t=a
// audio, songFormat, isLive=true shows the live bar,
// enqueue=true queues exactly ONE item after current
// (a second enqueue overrides), t=m updates metadata
// without restarting (radio now-playing). nothing in
// the api parses a .pls -- roku's audio node plays the
// stream url inside it, not the playlist file. so pls
// is resolved here (File1=) and the underlying mp3
// stream is what gets cast, isLive set.
//
// playlists: media assistant holds current + one
// queued, so a playlist is a daemon chain: launch
// track 1, enqueue track 2, then as each track's
// duration elapses enqueue the next. durations come
// from the library; unknown duration stops the chain
// by name rather than guessing. any new cast bumps
// the generation and cancels the chain. screensaver
// caveat from the readme: "enable screen saver during
// playback" on stops enqueued media after current --
// named in the result message.
//
// no media assistant (shared tv): dlna container --
// the whole queue/playlist published as one named
// container; Roku Media Player plays a container
// sequentially. the station stream publishes as a
// single live item the same way.

import (
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"
)

// ParsePLS extracts File1= (first stream url) from pls
// text. pure, test-pinned.
func ParsePLS(text string) (string, error) {
	for _, line := range strings.Split(text, "\n") {
		line = strings.TrimSpace(line)
		k, v, ok := strings.Cut(line, "=")
		if ok && strings.EqualFold(
			strings.TrimSpace(k), "file1") &&
			strings.TrimSpace(v) != "" {
			return strings.TrimSpace(v), nil
		}
	}
	return "", fmt.Errorf("pls has no File1= stream url")
}

func isPLS(raw string) bool {
	u, err := url.Parse(raw)
	return err == nil && strings.HasSuffix(
		strings.ToLower(u.Path), ".pls")
}

// resolveStreamURL: .pls -> fetch + File1; anything
// else passes through (radio.mp3 direct).
func resolveStreamURL(raw string) (string, error) {
	if !isPLS(raw) {
		return raw, nil
	}
	resp, err := http.Get(raw) //nolint:bodyclose
	if err != nil {
		return "", fmt.Errorf("fetch pls: %w", err)
	}
	defer resp.Body.Close()
	b, err := io.ReadAll(io.LimitReader(resp.Body, 64<<10))
	if err != nil {
		return "", fmt.Errorf("read pls: %w", err)
	}
	return ParsePLS(string(b))
}

func trackParams(t Track) (url.Values, error) {
	format, err := songFormat(t.AudioURL)
	if err != nil {
		return nil, err
	}
	p := url.Values{
		"u": {t.AudioURL}, "t": {"a"},
		"songFormat": {format}, "songName": {t.Title},
	}
	if t.Artist != "" {
		p.Set("artistName", t.Artist)
	}
	if t.Album != "" {
		p.Set("albumName", t.Album)
	}
	if t.DurationMS > 0 {
		p.Set("duration",
			fmt.Sprintf("%d", int(t.DurationMS/1000)))
	}
	return p, nil
}

// mediaAssistantLocked resolves MA; ok=false means fall
// back to dlna (absent + no explicit id).
func (s *Service) mediaAssistantLocked() (
	App, bool) {
	app, hint, err := s.resolveChannelLocked(
		"Media Assistant")
	if err != nil || (hint &&
		s.cfg.MediaAssistantID == "") {
		return App{}, false
	}
	if hint {
		app.ID = s.cfg.MediaAssistantID
	}
	return app, true
}

// SendStream casts a live stream (station pls/mp3).
func (s *Service) SendStream(rawURL, name string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.chainGen++
	streamURL, err := resolveStreamURL(rawURL)
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if name == "" {
		name = "la.playa station"
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if app, ok := s.mediaAssistantLocked(); ok {
		format, ferr := songFormat(streamURL)
		if ferr != nil {
			// extensionless stream: mp3 is the
			// station's format; name the assumption
			format = "mp3"
		}
		params := url.Values{
			"u": {streamURL}, "t": {"a"},
			"songFormat": {format},
			"songName":   {name}, "isLive": {"true"},
		}
		if err := client.Launch(app.ID, params); err != nil {
			return s.finishLocked("", "", nil, err)
		}
		return s.finishLocked("station (live)",
			"cast: "+name+" live on "+
				s.tvNameLocked(),
			map[string]any{"stream_url": streamURL,
				"via": "media-assistant"}, nil)
	}
	t := Track{Title: name, AudioURL: streamURL}
	return s.sendDLNALocked(client, []Track{t}, name,
		"station (live, dlna)")
}

// SendPlaylist casts a queue/playlist: MA chain or
// dlna container. tracks must be url tracks; local
// files are skipped and counted in the message.
func (s *Service) SendPlaylist(
	tracks []Track, name string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.chainGen++
	gen := s.chainGen
	var playable []Track
	skipped := 0
	for _, t := range tracks {
		if !strings.Contains(t.AudioURL, "://") {
			skipped++
			continue
		}
		if _, err := songFormat(t.AudioURL); err != nil {
			skipped++
			continue
		}
		playable = append(playable, t)
	}
	if len(playable) == 0 {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"playlist %q has no url tracks to cast "+
				"(%d skipped: local/unknown format)",
			name, skipped))
	}
	if name == "" {
		name = "queue"
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	app, ok := s.mediaAssistantLocked()
	if !ok {
		return s.sendDLNALocked(client, playable,
			name, "playlist (dlna)")
	}
	first, _ := trackParams(playable[0])
	if err := client.Launch(app.ID, first); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if len(playable) > 1 {
		p, _ := trackParams(playable[1])
		p.Set("enqueue", "true")
		_ = client.Input(p)
	}
	if len(playable) > 2 {
		go s.chainPlaylist(gen, client, playable)
	}
	msg := fmt.Sprintf(
		"cast: playlist %q (%d tracks) on %s; "+
			"daemon chains the queue (media "+
			"assistant holds one enqueued); if "+
			"playback stops after a track, turn "+
			"off media assistant's screen-saver-"+
			"during-playback setting",
		name, len(playable), s.tvNameLocked())
	if skipped > 0 {
		msg += fmt.Sprintf("; %d skipped", skipped)
	}
	return s.finishLocked("playlist", msg,
		map[string]any{"tracks": len(playable),
			"skipped": skipped,
			"via":     "media-assistant"}, nil)
}

// chainPlaylist enqueues track i+1 shortly before
// track i ends. generation bump (any new cast)
// cancels. unknown duration ends the chain quietly --
// the already-enqueued track still plays.
func (s *Service) chainPlaylist(
	gen int, client *Client, tracks []Track) {
	for i := 1; i+1 < len(tracks); i++ {
		dur := time.Duration(tracks[i].DurationMS) *
			time.Millisecond
		if dur <= 0 {
			return
		}
		wait := dur - 10*time.Second
		if wait < 5*time.Second {
			wait = 5 * time.Second
		}
		time.Sleep(wait)
		s.mu.Lock()
		stale := gen != s.chainGen
		s.mu.Unlock()
		if stale {
			return
		}
		p, err := trackParams(tracks[i+1])
		if err != nil {
			return
		}
		p.Set("enqueue", "true")
		if err := client.Input(p); err != nil {
			return
		}
	}
}

// sendDLNALocked publishes tracks as one named
// container and launches Roku Media Player.
func (s *Service) sendDLNALocked(client *Client,
	tracks []Track, name, label string) Result {
	app, hint, err := s.resolveChannelLocked(
		"Roku Media Player")
	if err != nil || hint {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"no media receiver on the tv: media "+
				"assistant and roku media player "+
				"are both absent; options: "+
				"install either channel, mirror "+
				"the laptop (win+k), or cast "+
				"youtube instead"))
	}
	if s.dlna == nil {
		s.dlna = newDLNAServer()
	}
	if err := s.dlna.start(); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	s.dlna.publishNamed(tracks, name)
	if err := client.Launch(app.ID, nil); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	msg := fmt.Sprintf(
		"cast: %q (%d tracks) published to %s; "+
			"pick it in roku media player on %s "+
			"(audio > la.cast > %s; plays "+
			"sequentially; allow the windows "+
			"firewall prompt if asked)",
		name, len(tracks), dlnaFriendlyName,
		s.tvNameLocked(), name)
	return s.finishLocked(label, msg, map[string]any{
		"tracks": len(tracks), "via": "dlna",
		"dlna_base": s.dlna.base,
	}, nil)
}
