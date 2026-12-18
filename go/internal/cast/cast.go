// Package cast is la.cast (docs/la-cast.md): the daemon
// hands the tv addresses and commands over the lan via
// Roku ecp (port 8060, ssdp-discoverable) and the tv does
// the playing itself. slice 1: discovery, ecp client,
// remote keys, channel launch by name, YouTube deep link.
// track casting / local-file server / deep-link registry
// are slices 2-4 and deliberately absent here.
//
// identity rules from the spec: no hardcoded ip, no
// hardcoded device name. channel ids resolve by name from
// query/apps at runtime and are cached; known ids below
// are fallback hints only, never the source of truth.
package cast

import (
	"fmt"
	"net/url"
	"regexp"
	"sort"
	"strings"
)

// SettingsPath is the exact tv-side fix for limited /
// disabled network access, named in every error that
// needs it (only the physical remote can change it).
const SettingsPath = "settings > system > advanced system " +
	"settings > control by mobile apps > network access"

// FastTVStartPath makes wake-by-ecp reliable when the tv
// is asleep/off and ecp does not answer.
const FastTVStartPath = "settings > system > power > " +
	"fast tv start"

// known channel ids, fallback hints only: used when
// query/apps cannot be read or lacks the channel, and
// always labeled as a hint in the result. resolution by
// name from query/apps is the source of truth.
var knownChannelIDs = map[string]string{
	"youtube":           "837",
	"media assistant":   "782875",
	"roku media player": "2213",
}

// DefaultMediaAssistantID is the channel-store id slice 2
// launches; [cast] media_assistant_id overrides it ("dev"
// for a sideloaded copy).
const DefaultMediaAssistantID = "782875"

// Device is one discovered (or manually addressed) Roku.
type Device struct {
	// Base is the ecp root, e.g. http://192.168.1.50:8060
	Base string
	// USN is the ssdp unique service name (carries the
	// serial); "" for a manual ip. [cast] device persists
	// this so dhcp changes do not break casting.
	USN string
	// Location is the raw ssdp LOCATION header.
	Location string
}

// App is one installed channel from query/apps.
type App struct {
	ID      string
	Name    string
	Type    string
	Version string
}

// DeviceInfo is the subset of query/device-info la.cast
// acts on. Raw keeps every field for diagnostics.
type DeviceInfo struct {
	Name            string // user-device-name, else friendly-device-name
	ModelName       string
	SerialNumber    string
	SoftwareVersion string
	// ECPSettingMode: permissive | enabled | default |
	// limited | disabled ("" on old firmware).
	ECPSettingMode string
	PowerMode      string
	IsTV           bool
	Raw            map[string]string
}

// ActiveApp is query/active-app.
type ActiveApp struct {
	ID   string
	Name string
	// Screensaver is set when a screensaver is the active
	// app (the app element is then the screensaver).
	Screensaver bool
}

// MediaPlayer is query/media-player.
type MediaPlayer struct {
	State    string // play | pause | stop | buffer | ...
	Position int    // ms, -1 unknown
	Duration int    // ms, -1 unknown
	PluginID string
	Plugin   string
}

// RemoteKeys maps the deck-facing key names (cast.remote
// arg, palette/window buttons) to ecp keypress names.
// input keys are tv-only; a non-tv Roku refuses them and
// that refusal is surfaced, not hidden.
var RemoteKeys = map[string]string{
	"up": "Up", "down": "Down", "left": "Left",
	"right": "Right", "ok": "Select", "select": "Select",
	"back": "Back", "home": "Home",
	"backspace": "Backspace",
	"play": "Play", "pause": "Play", "play-pause": "Play",
	"fwd": "Fwd", "forward": "Fwd", "rev": "Rev",
	"reverse": "Rev", "replay": "InstantReplay",
	"info": "Info", "options": "Info",
	"volume-up": "VolumeUp", "volume-down": "VolumeDown",
	"mute": "VolumeMute", "power": "Power",
	"input": "Input", "hdmi1": "InputHDMI1",
	"hdmi2": "InputHDMI2", "hdmi3": "InputHDMI3",
	"hdmi4": "InputHDMI4", "tuner": "InputTuner",
	"av": "InputAV1", "av1": "InputAV1",
}

// RemoteKeyNames is the sorted deck-facing vocabulary,
// for error messages and the cheat sheet.
func RemoteKeyNames() []string {
	names := make([]string, 0, len(RemoteKeys))
	for k := range RemoteKeys {
		names = append(names, k)
	}
	sort.Strings(names)
	return names
}

// NormalizeKey resolves a deck-facing key name (any case,
// underscores/spaces tolerated) to its ecp name.
func NormalizeKey(name string) (string, bool) {
	k := strings.ToLower(strings.TrimSpace(name))
	k = strings.ReplaceAll(k, "_", "-")
	k = strings.ReplaceAll(k, " ", "-")
	ecp, ok := RemoteKeys[k]
	return ecp, ok
}

// InputKey resolves an input name (hdmi1-4, tuner, av,
// or bare "input" for the input menu) to its ecp key.
func InputKey(name string) (string, bool) {
	k := strings.ToLower(strings.TrimSpace(name))
	k = strings.ReplaceAll(k, " ", "")
	k = strings.ReplaceAll(k, "-", "")
	switch k {
	case "", "input", "menu":
		return "Input", true
	case "hdmi1", "hdmi2", "hdmi3", "hdmi4",
		"tuner", "av", "av1":
		return RemoteKeys[k], true
	}
	return "", false
}

var videoIDRe = regexp.MustCompile(`^[A-Za-z0-9_-]{11}$`)

// YouTubeRef is a parsed cast.youtube argument.
type YouTubeRef struct {
	VideoID string
	// PlaylistIgnored: the url carried list=; v1 plays
	// the video and ignores the playlist, saying so.
	PlaylistIgnored bool
}

// ParseYouTube extracts the 11-char video id from a
// watch / youtu.be / shorts / live / embed / v url, or
// accepts a bare id. anything else is a named error --
// la.cast never guesses at a url it does not understand.
func ParseYouTube(raw string) (YouTubeRef, error) {
	s := strings.TrimSpace(raw)
	if s == "" {
		return YouTubeRef{}, fmt.Errorf(
			"cast.youtube needs a youtube url or video id")
	}
	if videoIDRe.MatchString(s) {
		return YouTubeRef{VideoID: s}, nil
	}
	u, err := url.Parse(s)
	if err != nil || u.Host == "" {
		// scheme-less paste (youtube.com/watch?v=...)
		u, err = url.Parse("https://" + s)
		if err != nil || u.Host == "" {
			return YouTubeRef{}, fmt.Errorf(
				"not a youtube url or 11-char video id: %q", raw)
		}
	}
	host := strings.ToLower(u.Hostname())
	host = strings.TrimPrefix(host, "www.")
	host = strings.TrimPrefix(host, "m.")
	q := u.Query()
	ref := YouTubeRef{PlaylistIgnored: q.Get("list") != ""}
	id := ""
	switch {
	case host == "youtu.be":
		id = strings.Trim(u.Path, "/")
		if i := strings.Index(id, "/"); i >= 0 {
			id = id[:i]
		}
	case host == "youtube.com" ||
		host == "youtube-nocookie.com" ||
		host == "music.youtube.com":
		switch {
		case u.Path == "/watch":
			id = q.Get("v")
		default:
			for _, prefix := range []string{
				"/shorts/", "/live/", "/embed/", "/v/",
			} {
				if strings.HasPrefix(u.Path, prefix) {
					rest := strings.TrimPrefix(
						u.Path, prefix)
					id = strings.Split(rest, "/")[0]
					break
				}
			}
		}
	default:
		return YouTubeRef{}, fmt.Errorf(
			"not a youtube url (host %q): cast.youtube "+
				"takes youtube urls/ids only; other "+
				"channels are cast.launch / a later "+
				"deep-link registry slice", host)
	}
	if !videoIDRe.MatchString(id) {
		return YouTubeRef{}, fmt.Errorf(
			"no 11-char video id in %q", raw)
	}
	ref.VideoID = id
	return ref, nil
}

// normalizeName folds a channel name for matching:
// lowercase, punctuation to spaces, collapsed.
func normalizeName(s string) string {
	var b strings.Builder
	lastSpace := true
	for _, r := range strings.ToLower(s) {
		if (r >= 'a' && r <= 'z') || (r >= '0' && r <= '9') {
			b.WriteRune(r)
			lastSpace = false
		} else if !lastSpace {
			b.WriteByte(' ')
			lastSpace = true
		}
	}
	return strings.TrimSpace(b.String())
}

// ResolveApp finds a channel by name in the query/apps
// list: exact (normalized) match first, then a unique
// prefix/substring match. ambiguous or unknown returns
// close matches so the error can list them -- never a
// silent guess at which channel oz meant.
func ResolveApp(apps []App, name string) (App, []App, error) {
	want := normalizeName(name)
	if want == "" {
		return App{}, nil, fmt.Errorf("empty channel name")
	}
	for _, a := range apps {
		if normalizeName(a.Name) == want {
			return a, nil, nil
		}
	}
	var partial []App
	for _, a := range apps {
		n := normalizeName(a.Name)
		if strings.HasPrefix(n, want) ||
			strings.Contains(n, want) ||
			strings.Contains(want, n) {
			partial = append(partial, a)
		}
	}
	if len(partial) == 1 {
		return partial[0], nil, nil
	}
	if len(partial) > 1 {
		return App{}, partial, fmt.Errorf(
			"channel %q is ambiguous", name)
	}
	return App{}, closeMatches(apps, want), fmt.Errorf(
		"no channel named %q on the tv", name)
}

// closeMatches ranks installed channels by shared words /
// prefix overlap with the wanted name, best first, capped.
func closeMatches(apps []App, want string) []App {
	type scored struct {
		app   App
		score int
	}
	wantWords := strings.Fields(want)
	var ranked []scored
	for _, a := range apps {
		n := normalizeName(a.Name)
		score := 0
		for _, w := range wantWords {
			if strings.Contains(n, w) {
				score += len(w)
			}
		}
		// shared prefix length, the typo case
		p := 0
		for p < len(n) && p < len(want) && n[p] == want[p] {
			p++
		}
		score += p
		if score > 0 {
			ranked = append(ranked, scored{a, score})
		}
	}
	sort.SliceStable(ranked, func(i, j int) bool {
		return ranked[i].score > ranked[j].score
	})
	out := make([]App, 0, 5)
	for i, r := range ranked {
		if i >= 5 {
			break
		}
		out = append(out, r.app)
	}
	return out
}

// AppNames renders apps for an error message.
func AppNames(apps []App) string {
	names := make([]string, len(apps))
	for i, a := range apps {
		names[i] = a.Name
	}
	return strings.Join(names, ", ")
}
