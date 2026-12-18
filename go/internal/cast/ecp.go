package cast

import (
	"encoding/xml"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"
)

// ecpTimeout bounds every ecp call. lan http to a tv is
// fast or it is not answering; a long bound only delays
// the named error.
const ecpTimeout = 4 * time.Second

// Client talks ecp to one device. Base is the ecp root
// (http://<ip>:8060, or a test server url).
type Client struct {
	Base string
	HTTP *http.Client
}

func NewClient(base string) *Client {
	return &Client{
		Base: strings.TrimRight(base, "/"),
		HTTP: &http.Client{Timeout: ecpTimeout},
	}
}

// ECPSettingError: network access limited/disabled on the
// tv. named, with the exact settings path -- never a
// generic failure (docs/la-cast.md failure modes).
type ECPSettingError struct {
	Mode string // limited | disabled
}

func (e *ECPSettingError) Error() string {
	return fmt.Sprintf(
		"tv network access is %q: ecp commands are "+
			"refused. on the tv (physical remote only): "+
			"%s -> enabled (permissive also works)",
		e.Mode, SettingsPath)
}

// CheckSettingMode: permissive/enabled/default (older
// firmware's name for enabled) proceed; limited/disabled
// is the named error. unknown/empty proceeds -- old
// firmware may not report it, and a keypress refusal will
// name itself if it comes.
func CheckSettingMode(mode string) error {
	switch strings.ToLower(strings.TrimSpace(mode)) {
	case "limited", "disabled":
		return &ECPSettingError{
			Mode: strings.ToLower(strings.TrimSpace(mode))}
	}
	return nil
}

func (c *Client) get(path string) ([]byte, error) {
	resp, err := c.HTTP.Get(c.Base + path)
	if err != nil {
		return nil, fmt.Errorf("ecp GET %s%s: %w",
			c.Base, path, err)
	}
	defer resp.Body.Close()
	b, _ := io.ReadAll(io.LimitReader(resp.Body, 1<<20))
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("ecp GET %s%s -> http %d",
			c.Base, path, resp.StatusCode)
	}
	return b, nil
}

func (c *Client) post(path string) error {
	resp, err := c.HTTP.Post(c.Base+path,
		"application/x-www-form-urlencoded", nil)
	if err != nil {
		return fmt.Errorf("ecp POST %s%s: %w",
			c.Base, path, err)
	}
	defer resp.Body.Close()
	_, _ = io.Copy(io.Discard, io.LimitReader(resp.Body, 64<<10))
	if resp.StatusCode != http.StatusOK {
		return fmt.Errorf("ecp POST %s%s -> http %d "+
			"(if keypresses keep refusing, check %s "+
			"is enabled or permissive)",
			c.Base, path, resp.StatusCode, SettingsPath)
	}
	return nil
}

// DeviceInfo: query/device-info, flat xml elements.
func (c *Client) DeviceInfo() (DeviceInfo, error) {
	b, err := c.get("/query/device-info")
	if err != nil {
		return DeviceInfo{}, err
	}
	return ParseDeviceInfo(b)
}

func ParseDeviceInfo(b []byte) (DeviceInfo, error) {
	var doc struct {
		XMLName xml.Name
		Fields  []struct {
			XMLName xml.Name
			Value   string `xml:",chardata"`
		} `xml:",any"`
	}
	if err := xml.Unmarshal(b, &doc); err != nil {
		return DeviceInfo{}, fmt.Errorf(
			"query/device-info: unparseable reply: %w", err)
	}
	raw := map[string]string{}
	for _, f := range doc.Fields {
		raw[f.XMLName.Local] = strings.TrimSpace(f.Value)
	}
	name := raw["user-device-name"]
	if name == "" {
		name = raw["friendly-device-name"]
	}
	if name == "" {
		name = raw["model-name"]
	}
	return DeviceInfo{
		Name:            name,
		ModelName:       raw["model-name"],
		SerialNumber:    raw["serial-number"],
		SoftwareVersion: raw["software-version"],
		ECPSettingMode:  raw["ecp-setting-mode"],
		PowerMode:       raw["power-mode"],
		IsTV:            raw["is-tv"] == "true",
		Raw:             raw,
	}, nil
}

// Apps: query/apps, every installed channel.
func (c *Client) Apps() ([]App, error) {
	b, err := c.get("/query/apps")
	if err != nil {
		return nil, err
	}
	return ParseApps(b)
}

func ParseApps(b []byte) ([]App, error) {
	var doc struct {
		Apps []struct {
			ID      string `xml:"id,attr"`
			Type    string `xml:"type,attr"`
			Version string `xml:"version,attr"`
			Name    string `xml:",chardata"`
		} `xml:"app"`
	}
	if err := xml.Unmarshal(b, &doc); err != nil {
		return nil, fmt.Errorf(
			"query/apps: unparseable reply: %w", err)
	}
	apps := make([]App, 0, len(doc.Apps))
	for _, a := range doc.Apps {
		apps = append(apps, App{
			ID: a.ID, Name: strings.TrimSpace(a.Name),
			Type: a.Type, Version: a.Version,
		})
	}
	return apps, nil
}

// ActiveApp: query/active-app.
func (c *Client) ActiveApp() (ActiveApp, error) {
	b, err := c.get("/query/active-app")
	if err != nil {
		return ActiveApp{}, err
	}
	return ParseActiveApp(b)
}

func ParseActiveApp(b []byte) (ActiveApp, error) {
	var doc struct {
		App *struct {
			ID   string `xml:"id,attr"`
			Name string `xml:",chardata"`
		} `xml:"app"`
		Screensaver *struct {
			ID   string `xml:"id,attr"`
			Name string `xml:",chardata"`
		} `xml:"screensaver"`
	}
	if err := xml.Unmarshal(b, &doc); err != nil {
		return ActiveApp{}, fmt.Errorf(
			"query/active-app: unparseable reply: %w", err)
	}
	if doc.Screensaver != nil {
		return ActiveApp{
			ID: doc.Screensaver.ID,
			Name: strings.TrimSpace(
				doc.Screensaver.Name),
			Screensaver: true,
		}, nil
	}
	if doc.App != nil {
		return ActiveApp{
			ID:   doc.App.ID,
			Name: strings.TrimSpace(doc.App.Name),
		}, nil
	}
	return ActiveApp{}, nil
}

// MediaPlayer: query/media-player. position/duration are
// "12345 ms" strings; -1 when absent/unparseable.
func (c *Client) MediaPlayer() (MediaPlayer, error) {
	b, err := c.get("/query/media-player")
	if err != nil {
		return MediaPlayer{}, err
	}
	return ParseMediaPlayer(b)
}

func ParseMediaPlayer(b []byte) (MediaPlayer, error) {
	var doc struct {
		State    string `xml:"state,attr"`
		Position string `xml:"position"`
		Duration string `xml:"duration"`
		Plugin   *struct {
			ID   string `xml:"id,attr"`
			Name string `xml:",chardata"`
		} `xml:"plugin"`
	}
	if err := xml.Unmarshal(b, &doc); err != nil {
		return MediaPlayer{}, fmt.Errorf(
			"query/media-player: unparseable reply: %w", err)
	}
	mp := MediaPlayer{
		State:    doc.State,
		Position: parseMS(doc.Position),
		Duration: parseMS(doc.Duration),
	}
	if doc.Plugin != nil {
		mp.PluginID = doc.Plugin.ID
		mp.Plugin = strings.TrimSpace(doc.Plugin.Name)
	}
	return mp, nil
}

func parseMS(s string) int {
	s = strings.TrimSpace(strings.TrimSuffix(
		strings.TrimSpace(s), "ms"))
	if s == "" {
		return -1
	}
	n, err := strconv.Atoi(s)
	if err != nil {
		return -1
	}
	return n
}

// LaunchPath builds /launch/<id>?<params> with proper
// encoding. param order is sorted by url.Values.Encode,
// which the tests pin.
func LaunchPath(id string, params url.Values) string {
	p := "/launch/" + url.PathEscape(id)
	if len(params) > 0 {
		p += "?" + params.Encode()
	}
	return p
}

// Launch: POST /launch/<id> with deep-link params.
func (c *Client) Launch(id string, params url.Values) error {
	return c.post(LaunchPath(id, params))
}

// Input: POST /input?<params> -- deeplink to the
// running channel (media assistant enqueue/metadata).
func (c *Client) Input(params url.Values) error {
	p := "/input"
	if len(params) > 0 {
		p += "?" + params.Encode()
	}
	return c.post(p)
}

// Keypress: POST /keypress/<key>. key is an ecp name
// (Up, Select, VolumeUp, Lit_x, ...).
func (c *Client) Keypress(key string) error {
	return c.post("/keypress/" + url.PathEscape(key))
}

// KeypressText types text into a tv keyboard, one
// Lit_<char> keypress per rune. space is Lit_%20 on the
// wire (url escaping handles it); the tv decodes it.
func (c *Client) KeypressText(text string) error {
	for _, r := range text {
		if err := c.Keypress("Lit_" + string(r)); err != nil {
			return err
		}
	}
	return nil
}
