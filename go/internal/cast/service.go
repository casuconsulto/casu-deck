package cast

import (
	"fmt"
	"net/url"
	"strings"
	"sync"
	"time"
)

// Config is the [cast] ini section, resolved by the
// daemon config loader.
type Config struct {
	Enabled          bool
	Device           string // persisted usn/serial pick
	IP               string // manual override, skips discovery
	MediaAssistantID string // slice 2; carried now
}

// State is the honest readout the bar chip / status
// renders: what the tv was last actually seen doing,
// never deck hope. label text, never color alone.
type State struct {
	Enabled bool   `json:"enabled"`
	Known   bool   `json:"known"` // a command has reached a tv
	Device  string `json:"device,omitempty"`
	Base    string `json:"base,omitempty"`
	// Label: idle | youtube | <channel> | paused |
	// unreachable | error text. chip renders it verbatim.
	Label string `json:"label"`
	// Last is the last command outcome, human text.
	Last string `json:"last,omitempty"`
	// Error is the last failure, "" when last succeeded.
	Error string `json:"error,omitempty"`
	At    string `json:"at,omitempty"`
}

// Result is one command outcome for the daemon lane.
type Result struct {
	OK      bool
	Message string // toast/status text, lowercase
	State   State
	// Detail carries structured extras (apps list,
	// device-info, media-player) for agent callers.
	Detail map[string]any
	// PairedIP/PairedSerial: set when this command
	// associated with a tv (discovery, scan, manual, or
	// pair). the daemon persists them to [cast] ip /
	// device so association survives restarts and dhcp.
	PairedIP     string
	PairedSerial string
}

// Service owns the tv connection: discovery/manual ip,
// cached client + channel list, serialized operations.
// the daemon calls it from a goroutine (never the main
// loop: discovery alone can take the ssdp window).
type Service struct {
	mu     sync.Mutex
	cfg    Config
	client *Client
	device Device
	info   DeviceInfo
	apps   []App
	appsAt time.Time
	state  State
	// discover is injectable for tests; nil = real ssdp.
	discover func(time.Duration) ([]Device, error)
	// scan is injectable for tests; nil = real subnet scan.
	scan func() []Device
	// lastScanFail bounds scan spam: buttons pressed
	// against an absent tv re-scan at most every 30s.
	lastScanFail time.Time
	// now is injectable for cache-expiry tests.
	now func() time.Time
	// dlna is the lazy media-server fallback when
	// media assistant is absent (shared tv).
	dlna *dlnaServer
	// chainGen cancels a playlist chain on any new cast.
	chainGen int
}

func NewService(cfg Config) *Service {
	// MediaAssistantID stays "" unless explicitly
	// configured (dev sideload): defaulting it made
	// "not installed" undetectable (oz dec 18)
	return &Service{
		cfg: cfg,
		state: State{Enabled: cfg.Enabled,
			Label: "idle"},
		now: time.Now,
	}
}

// Configure swaps config (reload-config); a changed
// ip/device drops the cached connection so the next
// command re-resolves instead of talking to the old tv.
func (s *Service) Configure(cfg Config) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if cfg.IP != s.cfg.IP || cfg.Device != s.cfg.Device {
		s.client, s.apps = nil, nil
	}
	s.cfg = cfg
	s.state.Enabled = cfg.Enabled
}

// Snapshot is the current readout, no network.
func (s *Service) Snapshot() State {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.state
}

const appsCacheTTL = 5 * time.Minute

// connectLocked resolves the tv and verifies it answers
// as a roku with usable network access. manual ip
// bypasses discovery entirely. a cached client is
// re-verified cheaply (device-info) so a tv that went
// away fails by name on this command, not the next.
func (s *Service) connectLocked() (*Client, error) {
	if !s.cfg.Enabled {
		return nil, fmt.Errorf(
			"la.cast is disabled ([cast] enabled=false " +
				"in laplaya-remote.ini)")
	}
	if s.client != nil {
		info, err := s.client.DeviceInfo()
		if err == nil {
			if err := CheckSettingMode(
				info.ECPSettingMode); err != nil {
				return nil, err
			}
			s.info = info
			return s.client, nil
		}
		// stale address (dhcp moved, tv rebooted):
		// drop and re-resolve once below.
		s.client, s.apps = nil, nil
	}
	var dev Device
	if strings.TrimSpace(s.cfg.IP) != "" {
		d, err := ManualDevice(s.cfg.IP)
		if err != nil {
			return nil, err
		}
		dev = d
	} else {
		d, err := s.findDeviceLocked(false)
		if err != nil {
			return nil, err
		}
		dev = d
	}
	client := NewClient(dev.Base)
	info, err := client.DeviceInfo()
	if err != nil && strings.TrimSpace(s.cfg.IP) != "" {
		// persisted ip went stale (dhcp moved the tv,
		// oz dec 18: .116:8060 unreachable): the saved
		// address must not bypass rediscovery forever.
		// re-run the ladder; success persists the new
		// ip via Result.PairedIP.
		if found, ferr := s.findDeviceLocked(false); ferr == nil {
			dev = found
			client = NewClient(dev.Base)
			info, err = client.DeviceInfo()
		}
	}
	if err != nil {
		return nil, fmt.Errorf(
			"tv at %s did not answer ecp (%v) and "+
				"rediscovery found no roku. check: "+
				"tv on, same network; if it was asleep, "+
				"%s makes wake-by-ecp reliable",
			dev.Base, err, FastTVStartPath)
	}
	if err := CheckSettingMode(info.ECPSettingMode); err != nil {
		return nil, err
	}
	s.client, s.device, s.info = client, dev, info
	s.apps = nil
	return client, nil
}

// findDeviceLocked is the association ladder: ssdp
// discovery, then unicast subnet scan when discovery is
// silent (multicast-dropping aps). force (explicit
// find-tv) ignores the scan-failure cooldown.
func (s *Service) findDeviceLocked(force bool) (Device, error) {
	discover := s.discover
	if discover == nil {
		discover = Discover
	}
	devices, err := discover(0)
	if err == nil && len(devices) > 0 {
		return PickDevice(devices, s.cfg.Device)
	}
	if !force && !s.lastScanFail.IsZero() &&
		s.now().Sub(s.lastScanFail) < 30*time.Second {
		return Device{}, noTVError()
	}
	scan := s.scan
	if scan == nil {
		scan = ScanLAN
	}
	found := scan()
	if len(found) == 0 {
		s.lastScanFail = s.now()
		return Device{}, noTVError()
	}
	return PickDevice(found, s.cfg.Device)
}

// Pair associates with a tv explicitly: manual ip when
// given (tested against ecp before anything persists),
// else the discovery+scan ladder. success carries
// PairedIP/PairedSerial for the daemon to persist.
func (s *Service) Pair(ip string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	if !s.cfg.Enabled {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"la.cast is disabled ([cast] enabled=false "+
				"in laplaya-remote.ini)"))
	}
	s.client, s.apps = nil, nil
	s.lastScanFail = time.Time{}
	if strings.TrimSpace(ip) != "" {
		dev, err := ManualDevice(ip)
		if err != nil {
			return s.finishLocked("", "", nil, err)
		}
		s.cfg.IP = strings.TrimSpace(ip)
		_ = dev
	} else {
		s.cfg.IP = ""
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	_ = client
	msg := "cast: associated with " + s.tvNameLocked() +
		" at " + s.device.Base +
		" (saved; buttons work now)"
	res := s.finishLocked("idle", msg, map[string]any{
		"device": s.info.Name, "base": s.device.Base,
		"serial":           s.info.SerialNumber,
		"ecp_setting_mode": s.info.ECPSettingMode,
	}, nil)
	return res
}

// appsLocked: query/apps, cached. force re-reads (a
// channel oz just installed must not need a restart).
func (s *Service) appsLocked(force bool) ([]App, error) {
	if !force && s.apps != nil &&
		s.now().Sub(s.appsAt) < appsCacheTTL {
		return s.apps, nil
	}
	client, err := s.connectLocked()
	if err != nil {
		return nil, err
	}
	apps, err := client.Apps()
	if err != nil {
		return nil, err
	}
	s.apps, s.appsAt = apps, s.now()
	return apps, nil
}

// resolveChannelLocked: name -> app via query/apps
// (cached, one forced re-read on miss), known-id hint
// only when the tv cannot list apps or lacks the
// channel -- and the hint is labeled in the result.
func (s *Service) resolveChannelLocked(
	name string) (app App, hint bool, err error) {
	apps, aerr := s.appsLocked(false)
	if aerr == nil {
		if a, _, rerr := ResolveApp(apps, name); rerr == nil {
			return a, false, nil
		}
		// miss may be a just-installed channel: one
		// forced re-read before giving up / hinting.
		if fresh, ferr := s.appsLocked(true); ferr == nil {
			apps = fresh
			if a, _, rerr := ResolveApp(
				apps, name); rerr == nil {
				return a, false, nil
			}
		}
	}
	if id, ok := knownChannelIDs[normalizeName(name)]; ok {
		return App{ID: id, Name: name}, true, nil
	}
	if aerr != nil {
		return App{}, false, aerr
	}
	_, close, rerr := ResolveApp(apps, name)
	if len(close) > 0 {
		return App{}, false, fmt.Errorf(
			"%v; close matches: %s",
			rerr, AppNames(close))
	}
	return App{}, false, fmt.Errorf(
		"%v; installed: %s", rerr, AppNames(apps))
}

// NotInstalledError: channel absent from the tv --
// distinct from unreachable, label says so.
type NotInstalledError struct{ Name string }

func (e *NotInstalledError) Error() string {
	return e.Name + " is not installed on the tv: " +
		"install it from the roku channel store " +
		"(search \"" + e.Name + "\"), then cast again"
}

func (s *Service) finishLocked(label, msg string,
	detail map[string]any, err error) Result {
	s.state.Known = true
	s.state.At = s.now().UTC().Format(
		"2006-01-02T15:04:05.000Z")
	if s.info.Name != "" {
		s.state.Device = s.info.Name
	}
	if s.device.Base != "" {
		s.state.Base = s.device.Base
	}
	if err != nil {
		s.state.Label = "unreachable"
		if _, ok := err.(*ECPSettingError); ok {
			s.state.Label = "network access limited"
		}
		if _, ok := err.(*NotInstalledError); ok {
			s.state.Label = err.(*NotInstalledError).Name + " missing"
		}
		s.state.Error = err.Error()
		s.state.Last = err.Error()
		return Result{OK: false, Message: err.Error(),
			State: s.state, Detail: detail}
	}
	s.state.Label = label
	s.state.Error = ""
	s.state.Last = msg
	res := Result{OK: true, Message: msg,
		State: s.state, Detail: detail}
	if s.device.Base != "" {
		if host := hostOf(s.device.Base); host != "" {
			res.PairedIP = host
		}
		res.PairedSerial = s.info.SerialNumber
		if res.PairedSerial == "" {
			res.PairedSerial = s.device.USN
		}
	}
	return res
}

// YouTube plays a video by url/id: resolve the YouTube
// channel by name, launch contentId+mediaType=movie.
// playlist list= is ignored, saying so.
func (s *Service) YouTube(raw string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	ref, err := ParseYouTube(raw)
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	app, hint, err := s.resolveChannelLocked("YouTube")
	if err != nil {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"youtube channel not found on the tv: %w "+
				"(install YouTube from the roku "+
				"channel store)", err))
	}
	params := url.Values{
		"contentId": {ref.VideoID},
		"mediaType": {"movie"},
	}
	if err := client.Launch(app.ID, params); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	msg := "cast: youtube " + ref.VideoID +
		" on " + s.tvNameLocked()
	if ref.PlaylistIgnored {
		msg += " (playlist ignored: v1 plays the " +
			"video only)"
	}
	if hint {
		msg += " (channel id " + app.ID +
			" from known-id hint, not query/apps)"
	}
	return s.finishLocked("youtube", msg, map[string]any{
		"video_id": ref.VideoID, "channel_id": app.ID,
		"channel_hint":     hint,
		"playlist_ignored": ref.PlaylistIgnored,
	}, nil)
}

// Launch opens a channel by name.
func (s *Service) Launch(name string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	if strings.TrimSpace(name) == "" {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"cast.launch needs a channel name"))
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	app, hint, err := s.resolveChannelLocked(name)
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if err := client.Launch(app.ID, nil); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	msg := "cast: launched " + app.Name + " on " +
		s.tvNameLocked()
	if hint {
		msg += " (channel id " + app.ID +
			" from known-id hint, not query/apps)"
	}
	return s.finishLocked(strings.ToLower(app.Name), msg,
		map[string]any{"channel_id": app.ID,
			"channel": app.Name, "channel_hint": hint}, nil)
}

// Remote sends one remote key (deck-facing name).
func (s *Service) Remote(key string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	ecp, ok := NormalizeKey(key)
	if !ok {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"unknown cast key %q; keys: %s",
			key, strings.Join(RemoteKeyNames(), " ")))
	}
	return s.keypressLocked(ecp,
		"cast: "+strings.ToLower(
			strings.TrimSpace(key))+" -> "+
			s.tvNameOrDefaultLocked())
}

// Text types into a tv keyboard via Lit_ keypresses.
func (s *Service) Text(text string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	if text == "" {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"cast text is empty"))
	}
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if err := client.KeypressText(text); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	return s.finishLocked(s.state.Label,
		"cast: typed "+fmt.Sprintf("%q", text)+" on "+
			s.tvNameLocked(), nil, nil)
}

// Input switches tv input (hdmi1-4/tuner/av, or the
// input menu for "").
func (s *Service) Input(name string) Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	ecp, ok := InputKey(name)
	if !ok {
		return s.finishLocked("", "", nil, fmt.Errorf(
			"unknown cast input %q; inputs: hdmi1 "+
				"hdmi2 hdmi3 hdmi4 tuner av", name))
	}
	label := strings.ToLower(strings.TrimSpace(name))
	if label == "" {
		label = "input menu"
	}
	return s.keypressLocked(ecp,
		"cast: input "+label+" on "+
			s.tvNameOrDefaultLocked())
}

func (s *Service) keypressLocked(ecp, msg string) Result {
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	if err := client.Keypress(ecp); err != nil {
		return s.finishLocked("", "", nil, err)
	}
	// label only moves on launch/youtube/status; a
	// keypress does not claim a new tv state.
	label := s.state.Label
	if label == "" || label == "unreachable" {
		label = "idle"
	}
	return s.finishLocked(label, msg, nil, nil)
}

// Status reads the tv truth: device-info, active-app,
// media-player. this is the poll slice 2 builds on.
func (s *Service) Status() Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	client, err := s.connectLocked()
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	active, aerr := client.ActiveApp()
	player, perr := client.MediaPlayer()
	detail := map[string]any{
		"device": s.info.Name, "model": s.info.ModelName,
		"serial":           s.info.SerialNumber,
		"software_version": s.info.SoftwareVersion,
		"ecp_setting_mode": s.info.ECPSettingMode,
		"power_mode":       s.info.PowerMode,
		"is_tv":            s.info.IsTV,
		"base":             s.device.Base,
		"usn":              s.device.USN,
	}
	label := "idle"
	msg := "cast: " + s.tvNameLocked()
	if aerr == nil && active.Name != "" {
		detail["active_app"] = active.Name
		detail["active_app_id"] = active.ID
		detail["screensaver"] = active.Screensaver
		label = strings.ToLower(active.Name)
		msg += " -- " + active.Name
	}
	if perr == nil && player.State != "" {
		detail["player_state"] = player.State
		detail["position_ms"] = player.Position
		detail["duration_ms"] = player.Duration
		if player.Plugin != "" {
			detail["plugin"] = player.Plugin
		}
		msg += " (" + player.State + ")"
		if player.State == "pause" {
			label = "paused"
		}
	}
	if s.info.ECPSettingMode != "" {
		msg += " [network access: " +
			s.info.ECPSettingMode + "]"
	}
	return s.finishLocked(label, msg, detail, nil)
}

// Apps lists installed channels (agent/palette readout).
func (s *Service) Apps() Result {
	s.mu.Lock()
	defer s.mu.Unlock()
	apps, err := s.appsLocked(false)
	if err != nil {
		return s.finishLocked("", "", nil, err)
	}
	list := make([]map[string]any, len(apps))
	for i, a := range apps {
		list[i] = map[string]any{"id": a.ID,
			"name": a.Name, "type": a.Type,
			"version": a.Version}
	}
	return s.finishLocked(s.state.Label,
		fmt.Sprintf("cast: %d channels on %s",
			len(apps), s.tvNameLocked()),
		map[string]any{"apps": list}, nil)
}

func (s *Service) tvNameLocked() string {
	if s.info.Name != "" {
		return s.info.Name
	}
	return "tv"
}

func (s *Service) tvNameOrDefaultLocked() string {
	return s.tvNameLocked()
}
