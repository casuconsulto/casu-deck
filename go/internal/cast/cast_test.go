package cast

import (
	"fmt"
	"net"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strings"
	"sync"
	"testing"
	"time"
)

// fakeRoku is an httptest ecp server recording every
// request path, with canned xml per endpoint.
type fakeRoku struct {
	mu       sync.Mutex
	requests []string
	mode     string // ecp-setting-mode
	apps     string
}

func newFakeRoku(t *testing.T) (*fakeRoku, *httptest.Server) {
	t.Helper()
	f := &fakeRoku{mode: "permissive", apps: `<?xml version="1.0" encoding="UTF-8" ?>
<apps>
<app id="837" type="appl" version="2.22.110005058">YouTube</app>
<app id="12" type="appl" version="6.0.0">Netflix</app>
<app id="782875" type="appl" version="1.0.0">Media Assistant</app>
<app id="tvinput.hdmi1" type="tvin" version="1.0.0">HDMI 1</app>
</apps>`}
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			f.mu.Lock()
			f.requests = append(f.requests,
				r.Method+" "+r.URL.RequestURI())
			f.mu.Unlock()
			switch {
			case r.URL.Path == "/query/device-info":
				fmt.Fprintf(w, `<?xml version="1.0" encoding="UTF-8" ?>
<device-info>
<udn>uuid:roku:ecp:TESTSERIAL</udn>
<serial-number>TESTSERIAL</serial-number>
<model-name>onn Roku TV</model-name>
<user-device-name>living room tv</user-device-name>
<software-version>14.1.4</software-version>
<ecp-setting-mode>%s</ecp-setting-mode>
<power-mode>PowerOn</power-mode>
<is-tv>true</is-tv>
</device-info>`, f.mode)
			case r.URL.Path == "/query/apps":
				fmt.Fprint(w, f.apps)
			case r.URL.Path == "/query/active-app":
				fmt.Fprint(w, `<active-app><app id="837">YouTube</app></active-app>`)
			case r.URL.Path == "/query/media-player":
				fmt.Fprint(w, `<player state="play"><position>12345 ms</position><duration>600000 ms</duration><plugin id="837">YouTube</plugin></player>`)
			case strings.HasPrefix(r.URL.Path, "/launch/"),
				strings.HasPrefix(r.URL.Path, "/keypress/"):
				w.WriteHeader(http.StatusOK)
			default:
				w.WriteHeader(http.StatusNotFound)
			}
		}))
	t.Cleanup(srv.Close)
	return f, srv
}

func (f *fakeRoku) saw(want string) bool {
	f.mu.Lock()
	defer f.mu.Unlock()
	for _, r := range f.requests {
		if r == want {
			return true
		}
	}
	return false
}

func (f *fakeRoku) count(prefix string) int {
	f.mu.Lock()
	defer f.mu.Unlock()
	n := 0
	for _, r := range f.requests {
		if strings.HasPrefix(r, prefix) {
			n++
		}
	}
	return n
}

func manualService(srv *httptest.Server) *Service {
	return NewService(Config{Enabled: true, IP: srv.URL})
}

func TestParseYouTube(t *testing.T) {
	id := "dQw4w9WgXcQ"
	cases := []struct {
		in       string
		playlist bool
	}{
		{id, false},
		{"https://www.youtube.com/watch?v=" + id, false},
		{"https://www.youtube.com/watch?v=" + id + "&t=42s", false},
		{"https://youtu.be/" + id + "?si=abc", false},
		{"https://www.youtube.com/shorts/" + id, false},
		{"https://www.youtube.com/live/" + id + "?feature=share", false},
		{"https://www.youtube.com/embed/" + id, false},
		{"youtube.com/watch?v=" + id, false},
		{"https://m.youtube.com/watch?v=" + id, false},
		{"https://music.youtube.com/watch?v=" + id, false},
		{"https://www.youtube.com/watch?v=" + id + "&list=PLabc123", true},
		{"https://youtu.be/" + id + "?list=PLabc123", true},
	}
	for _, c := range cases {
		ref, err := ParseYouTube(c.in)
		if err != nil {
			t.Errorf("%q: %v", c.in, err)
			continue
		}
		if ref.VideoID != id || ref.PlaylistIgnored != c.playlist {
			t.Errorf("%q: got %+v", c.in, ref)
		}
	}
	for _, bad := range []string{
		"", "hello", "https://example.com/watch?v=" + id,
		"https://www.youtube.com/watch?v=short",
		"https://www.youtube.com/feed/subscriptions",
		"dQw4w9WgXc", // 10 chars
	} {
		if _, err := ParseYouTube(bad); err == nil {
			t.Errorf("%q: expected error", bad)
		}
	}
}

func TestParseSSDPResponse(t *testing.T) {
	raw := "HTTP/1.1 200 OK\r\n" +
		"Cache-Control: max-age=3600\r\n" +
		"LOCATION: http://192.168.1.50:8060/\r\n" +
		"ST: roku:ecp\r\n" +
		"USN: uuid:roku:ecp:TESTSERIAL\r\n\r\n"
	dev, ok := ParseSSDPResponse(raw)
	if !ok || dev.Base != "http://192.168.1.50:8060" ||
		dev.USN != "uuid:roku:ecp:TESTSERIAL" {
		t.Fatalf("got %+v ok=%v", dev, ok)
	}
	// lowercase headers, bare host location
	dev, ok = ParseSSDPResponse(
		"location: http://10.0.0.9/\r\nusn: uuid:x\r\n")
	if !ok || dev.Base != "http://10.0.0.9:8060" {
		t.Fatalf("bare: %+v ok=%v", dev, ok)
	}
	if _, ok := ParseSSDPResponse("HTTP/1.1 200 OK\r\n\r\n"); ok {
		t.Fatal("no location must not parse as device")
	}
}

func TestPickDevice(t *testing.T) {
	a := Device{Base: "http://10.0.0.1:8060",
		USN: "uuid:roku:ecp:AAA"}
	b := Device{Base: "http://10.0.0.2:8060",
		USN: "uuid:roku:ecp:BBB"}
	if _, err := PickDevice(nil, ""); err == nil ||
		!strings.Contains(err.Error(), "[cast] ip") {
		t.Fatalf("empty: %v", err)
	}
	if got, err := PickDevice([]Device{a}, ""); err != nil ||
		got != a {
		t.Fatalf("single: %+v %v", got, err)
	}
	if got, err := PickDevice([]Device{a, b}, "BBB"); err != nil ||
		got != b {
		t.Fatalf("serial pick: %+v %v", got, err)
	}
	if _, err := PickDevice([]Device{a, b}, ""); err == nil ||
		!strings.Contains(err.Error(), "device") {
		t.Fatalf("ambiguous must name the fix: %v", err)
	}
	if _, err := PickDevice([]Device{a}, "ZZZ"); err == nil {
		t.Fatal("unmatched pick must error")
	}
}

func TestManualDeviceBypassesDiscovery(t *testing.T) {
	for in, want := range map[string]string{
		"192.168.1.50":           "http://192.168.1.50:8060",
		"192.168.1.50:8060":      "http://192.168.1.50:8060",
		"http://192.168.1.50/":   "http://192.168.1.50:8060",
		"http://tv.local:8060/x": "http://tv.local:8060",
	} {
		dev, err := ManualDevice(in)
		if err != nil || dev.Base != want {
			t.Errorf("%q: %+v %v, want %s", in, dev, err, want)
		}
	}
	if _, err := ManualDevice(""); err == nil {
		t.Fatal("empty ip must error")
	}
}

func TestLaunchParamEncoding(t *testing.T) {
	got := LaunchPath("837", url.Values{
		"contentId": {"dQw4w9WgXcQ"},
		"mediaType": {"movie"},
	})
	want := "/launch/837?contentId=dQw4w9WgXcQ&mediaType=movie"
	if got != want {
		t.Fatalf("got %s want %s", got, want)
	}
	// values with reserved chars encode, ids escape
	got = LaunchPath("dev", url.Values{
		"u": {"http://x.test/a b.mp3?x=1&y=2"}})
	if !strings.Contains(got,
		"u=http%3A%2F%2Fx.test%2Fa+b.mp3%3Fx%3D1%26y%3D2") {
		t.Fatalf("encoding: %s", got)
	}
}

func TestECPSettingModeErrors(t *testing.T) {
	for _, mode := range []string{"permissive", "enabled",
		"default", "", "ENABLED"} {
		if err := CheckSettingMode(mode); err != nil {
			t.Errorf("%q must proceed: %v", mode, err)
		}
	}
	for _, mode := range []string{"limited", "disabled"} {
		err := CheckSettingMode(mode)
		if err == nil {
			t.Fatalf("%q must error", mode)
		}
		if !strings.Contains(err.Error(), SettingsPath) ||
			!strings.Contains(err.Error(), mode) {
			t.Fatalf("%q error must name mode+path: %v",
				mode, err)
		}
	}
	// end to end through the service: limited tv refuses
	// by name before any keypress is sent.
	f, srv := newFakeRoku(t)
	f.mode = "limited"
	res := manualService(srv).Remote("ok")
	if res.OK || !strings.Contains(res.Message,
		"network access") {
		t.Fatalf("limited: %+v", res)
	}
	if f.count("POST /keypress/") != 0 {
		t.Fatal("keypress sent to limited tv")
	}
	if res.State.Label != "network access limited" {
		t.Fatalf("label: %+v", res.State)
	}
}

func TestYouTubeLaunchAgainstFakeRoku(t *testing.T) {
	f, srv := newFakeRoku(t)
	svc := manualService(srv)
	res := svc.YouTube(
		"https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLx")
	if !res.OK {
		t.Fatalf("youtube: %+v", res)
	}
	if !f.saw("POST /launch/837?contentId=dQw4w9WgXcQ&mediaType=movie") {
		t.Fatalf("launch not sent as expected: %v", f.requests)
	}
	if !strings.Contains(res.Message, "playlist ignored") {
		t.Fatalf("playlist must be named: %q", res.Message)
	}
	if res.State.Label != "youtube" ||
		res.State.Device != "living room tv" {
		t.Fatalf("state: %+v", res.State)
	}
	// channel resolved by name: a tv where youtube has a
	// different id launches that id, not the hint.
	f.apps = `<apps><app id="999" type="appl" version="1">YouTube</app></apps>`
	svc2 := manualService(srv)
	res = svc2.YouTube("dQw4w9WgXcQ")
	if !res.OK || !f.saw(
		"POST /launch/999?contentId=dQw4w9WgXcQ&mediaType=movie") {
		t.Fatalf("name resolution must beat hint: %+v %v",
			res, f.requests)
	}
}

func TestLaunchByNameAndCloseMatches(t *testing.T) {
	f, srv := newFakeRoku(t)
	svc := manualService(srv)
	res := svc.Launch("netflix") // case-insensitive exact
	if !res.OK || !f.saw("POST /launch/12") {
		t.Fatalf("launch netflix: %+v %v", res, f.requests)
	}
	res = svc.Launch("netflx") // typo: close match listed
	if res.OK || !strings.Contains(res.Message, "Netflix") {
		t.Fatalf("typo must list close matches: %+v", res)
	}
	res = svc.Launch("hulu") // absent, no hint: named error
	if res.OK || !strings.Contains(res.Message, "hulu") {
		t.Fatalf("unknown channel: %+v", res)
	}
	// apps cached: second launch does not re-query
	before := f.count("GET /query/apps")
	_ = svc.Launch("YouTube")
	if got := f.count("GET /query/apps"); got > before+1 {
		t.Fatalf("apps cache not used: %d -> %d",
			before, got)
	}
}

func TestResolveAppAmbiguity(t *testing.T) {
	apps := []App{
		{ID: "1", Name: "YouTube"},
		{ID: "2", Name: "YouTube TV"},
		{ID: "3", Name: "Netflix"},
	}
	if a, _, err := ResolveApp(apps, "youtube"); err != nil ||
		a.ID != "1" {
		t.Fatalf("exact beats prefix: %+v %v", a, err)
	}
	if _, close, err := ResolveApp(apps, "you"); err == nil ||
		len(close) != 2 {
		t.Fatalf("ambiguous: close=%v err=%v", close, err)
	}
	if a, _, err := ResolveApp(apps, "net"); err != nil ||
		a.ID != "3" {
		t.Fatalf("unique partial: %+v %v", a, err)
	}
}

func TestRemoteKeysAndText(t *testing.T) {
	f, srv := newFakeRoku(t)
	svc := manualService(srv)
	for key, ecp := range map[string]string{
		"up": "Up", "ok": "Select", "back": "Back",
		"home": "Home", "play": "Play", "fwd": "Fwd",
		"rev": "Rev", "replay": "InstantReplay",
		"info": "Info", "volume-up": "VolumeUp",
		"volume_down": "VolumeDown", "mute": "VolumeMute",
		"power": "Power",
	} {
		res := svc.Remote(key)
		if !res.OK || !f.saw("POST /keypress/"+ecp) {
			t.Errorf("%s -> %s: %+v", key, ecp, res)
		}
	}
	for in, ecp := range map[string]string{
		"hdmi1": "InputHDMI1", "hdmi 2": "InputHDMI2",
		"tuner": "InputTuner", "av": "InputAV1",
		"": "Input",
	} {
		res := svc.Input(in)
		if !res.OK || !f.saw("POST /keypress/"+ecp) {
			t.Errorf("input %q -> %s: %+v", in, ecp, res)
		}
	}
	if res := svc.Remote("explode"); res.OK ||
		!strings.Contains(res.Message, "unknown cast key") {
		t.Fatalf("unknown key: %+v", res)
	}
	if res := svc.Input("hdmi9"); res.OK {
		t.Fatalf("unknown input must error: %+v", res)
	}
	// Lit_ text entry, space included
	res := svc.Text("hi there")
	if !res.OK {
		t.Fatalf("text: %+v", res)
	}
	for _, want := range []string{
		"POST /keypress/Lit_h", "POST /keypress/Lit_i",
		"POST /keypress/Lit_%20", "POST /keypress/Lit_e",
	} {
		if !f.saw(want) {
			t.Errorf("missing %s in %v", want, f.requests)
		}
	}
}

func TestStatusReadsTVTruth(t *testing.T) {
	_, srv := newFakeRoku(t)
	res := manualService(srv).Status()
	if !res.OK {
		t.Fatalf("status: %+v", res)
	}
	if res.Detail["active_app"] != "YouTube" ||
		res.Detail["player_state"] != "play" ||
		res.Detail["position_ms"] != 12345 ||
		res.Detail["ecp_setting_mode"] != "permissive" {
		t.Fatalf("detail: %+v", res.Detail)
	}
	if res.State.Label != "youtube" {
		t.Fatalf("label: %+v", res.State)
	}
}

func TestDiscoveryPick(t *testing.T) {
	_, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: true,
		Device: "TESTSERIAL"})
	svc.discover = func(time.Duration) ([]Device, error) {
		return []Device{
			{Base: "http://10.0.0.99:8060",
				USN: "uuid:roku:ecp:OTHER"},
			{Base: srv.URL,
				USN: "uuid:roku:ecp:TESTSERIAL"},
		}, nil
	}
	res := svc.Remote("home")
	if !res.OK || res.State.Device != "living room tv" {
		t.Fatalf("discovery pick: %+v", res)
	}
	// no answers anywhere: named error, manual path
	svc2 := NewService(Config{Enabled: true})
	svc2.discover = func(time.Duration) ([]Device, error) {
		return nil, nil
	}
	svc2.scan = func() []Device { return nil }
	res = svc2.Remote("home")
	if res.OK || !strings.Contains(res.Message,
		"no roku tv found") {
		t.Fatalf("no discovery: %+v", res)
	}
}

func TestScanFallbackAssociates(t *testing.T) {
	// oz dec 18: ssdp silent, buttons dead. scan rung
	// must find the tv and carry pairing fields.
	_, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: true})
	svc.discover = func(time.Duration) ([]Device, error) {
		return nil, nil
	}
	svc.scan = func() []Device {
		return []Device{{Base: srv.URL}}
	}
	res := svc.Pair("")
	if !res.OK || res.State.Device != "living room tv" {
		t.Fatalf("pair via scan: %+v", res)
	}
	if res.PairedIP == "" || res.PairedSerial == "" {
		t.Fatalf("pairing fields: %+v", res)
	}
}

func TestPairManualIP(t *testing.T) {
	_, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: true})
	res := svc.Pair(srv.URL)
	if !res.OK {
		t.Fatalf("pair manual: %+v", res)
	}
	res = svc.Pair("not an ip!!")
	if res.OK {
		t.Fatalf("pair garbage: %+v", res)
	}
}

func TestScanHostsExcludesOwnAndEdges(t *testing.T) {
	hosts := scanHosts(
		[]net.IP{net.IPv4(192, 168, 1, 0)},
		map[string]bool{"192.168.1.5": true})
	if len(hosts) != 253 {
		t.Fatalf("hosts %d", len(hosts))
	}
	for _, h := range hosts {
		if h == "192.168.1.5" || h == "192.168.1.0" ||
			h == "192.168.1.255" {
			t.Fatalf("host %s should be excluded", h)
		}
	}
	if isPrivateLAN(net.IPv4(100, 100, 1, 1)) {
		t.Fatal("cgnat/tailscale must not scan")
	}
}

func TestDisabledRefusesByName(t *testing.T) {
	_, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: false, IP: srv.URL})
	res := svc.Remote("ok")
	if res.OK || !strings.Contains(res.Message, "disabled") {
		t.Fatalf("disabled: %+v", res)
	}
}

func TestSendTrackMediaAssistant(t *testing.T) {
	fake, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: true, IP: srv.URL})
	res := svc.SendTrack(Track{
		ID: "t1", Title: "song one", Artist: "oz",
		AudioURL: "https://example.com/a/song.mp3?x=1",
	})
	if !res.OK {
		t.Fatalf("send track: %+v", res)
	}
	joined := strings.Join(fake.requests, "\n")
	if !strings.Contains(joined, "/launch/782875?") ||
		!strings.Contains(joined, "t=a") ||
		!strings.Contains(joined, "songFormat=mp3") {
		t.Fatalf("launch path: %s", joined)
	}
	res = svc.SendTrack(Track{Title: "local",
		AudioURL: `C:\music\song.mp3`})
	if res.OK || !strings.Contains(res.Message,
		"local file") {
		t.Fatalf("local track: %+v", res)
	}
}

func TestSendTrackMediaAssistantMissing(t *testing.T) {
	fake, srv := newFakeRoku(t)
	fake.apps = `<?xml version="1.0" encoding="UTF-8" ?>
<apps><app id="837" type="appl">YouTube</app></apps>`
	svc := NewService(Config{Enabled: true, IP: srv.URL})
	res := svc.SendTrack(Track{
		Title:    "song",
		AudioURL: "https://tunes.casuconsulto.click/a.mp3",
	})
	if res.OK || !strings.Contains(res.Message,
		"not installed") {
		t.Fatalf("missing: %+v", res)
	}
	if res.State.Label != "media assistant missing" {
		t.Fatalf("label: %+v", res.State)
	}
	if fake.count("POST /launch/") != 0 {
		t.Fatalf("doomed launch fired: %v", fake.requests)
	}
}

func TestStalePersistedIPRediscovers(t *testing.T) {
	_, srv := newFakeRoku(t)
	svc := NewService(Config{
		Enabled: true, IP: "127.0.0.1:1",
	})
	svc.discover = func(time.Duration) ([]Device, error) {
		return nil, nil
	}
	svc.scan = func() []Device {
		return []Device{{Base: srv.URL,
			USN: "TESTSERIAL"}}
	}
	res := svc.Remote("ok")
	if !res.OK {
		t.Fatalf("rediscovery: %+v", res)
	}
	if res.PairedIP != "127.0.0.1" {
		t.Fatalf("paired ip not updated: %+v", res)
	}
}
