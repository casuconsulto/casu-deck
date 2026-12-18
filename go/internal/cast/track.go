package cast

import (
	"fmt"
	"net/url"
	"path"
	"strings"
)

// Track is one library song for direct casting (slice
// 2): the daemon resolves it from queue/library, this
// package only needs the tv-fetchable url + labels.
type Track struct {
	ID         string
	Title      string
	Artist     string
	Album      string
	AudioURL   string
	DurationMS float64
}

// songFormat derives Media Assistant's songFormat from
// the url extension; unknown formats fail by name
// rather than launching something the tv chokes on.
func songFormat(raw string) (string, error) {
	u, err := url.Parse(raw)
	if err != nil {
		return "", fmt.Errorf("track url unparseable: %w", err)
	}
	ext := strings.TrimPrefix(
		strings.ToLower(path.Ext(u.Path)), ".")
	switch ext {
	case "mp3", "m4a", "aac", "flac", "wav", "ogg", "opus":
		return ext, nil
	}
	return "", fmt.Errorf(
		"track format %q is not one media assistant "+
			"plays (mp3 m4a aac flac wav ogg opus)", ext)
}

// SendTrack plays one library song on the tv via Media
// Assistant (docs/la-cast.md slice 2). direct urls only
// in this slice: a local-file path fails by name (the
// local-file server is its own slice), never silently.
func (s *Service) SendTrack(t Track) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	if !strings.Contains(t.AudioURL, "://") {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"%q is a local file; direct casting needs "+
				"a url track until the local-file "+
				"server slice lands", t.Title))
	}
	format, err := songFormat(t.AudioURL)
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	app, hint, err := s.resolveChannelLocked(
		"Media Assistant")
	// hint = absent from query/apps, known id only:
	// launching it 404s (oz dec 18 13:54 cst log:
	// launch/782875 -> 404, mislabeled unreachable).
	// media assistant simply is not installed; name
	// it + install steps, never fire the launch.
	// a configured id (dev sideload) still launches.
	if err != nil || (hint &&
		s.cfg.MediaAssistantID == "") {
		return s.finishLocked("", "", nil,
			&NotInstalledError{Name: "media assistant"})
	}
	if hint && s.cfg.MediaAssistantID != "" {
		app.ID = s.cfg.MediaAssistantID
	}
	params := url.Values{
		"u":          {t.AudioURL},
		"t":          {"a"},
		"songFormat": {format},
		"songName":   {t.Title},
	}
	if t.Artist != "" {
		params.Set("artistName", t.Artist)
	}
	if t.Album != "" {
		params.Set("albumName", t.Album)
	}
	if t.DurationMS > 0 {
		params.Set("duration",
			fmt.Sprintf("%d", int(t.DurationMS/1000)))
	}
	if err := client.Launch(app.ID, params); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	msg := "cast: " + t.Title
	if t.Artist != "" {
		msg += " -- " + t.Artist
	}
	msg += " on " + s.tvNameLocked()
	return s.finishLocked("music", msg, map[string]any{
		"track_id": t.ID, "channel_id": app.ID,
		"format": format,
	}, nil)
}
