// Package tui: bubbletea reactive full-screen client over the
// local protocol. alternate screen, raw keys, live status,
// search pane, eq pane. line verbs stay driver cli.
package tui

import (
	"encoding/json"
	"fmt"
	"strings"
	"time"

	tea "github.com/charmbracelet/bubbletea"
	"github.com/charmbracelet/lipgloss"
	"laplaya/internal/config"
	"laplaya/internal/daemon"
	"laplaya/internal/driver"
	"laplaya/internal/eq"
	"laplaya/internal/passkey"
	"laplaya/internal/player"
)

var (
	accent = lipgloss.NewStyle().Foreground(lipgloss.Color("#7cfc9a"))
	dim    = lipgloss.NewStyle().Foreground(lipgloss.Color("#888888"))
	title  = lipgloss.NewStyle().Bold(true)
)

type tickMsg time.Time

type model struct {
	cfg      *config.Config
	status   map[string]any
	mode     string // main|search|eq|auth
	query    string
	results  []player.Track
	sel      int
	eqState  eq.State
	eqBand   int
	passcode string
	msg      string
	width    int
}

func Run(cfg *config.Config) int {
	m := model{cfg: cfg, mode: "main", eqState: eq.Default()}
	if j := cfg.IniValue("audio", "eq_json"); j != "" {
		_ = json.Unmarshal([]byte(j), &m.eqState)
	}
	if cfg.Token == "" {
		m.mode = "auth"
	}
	p := tea.NewProgram(m, tea.WithAltScreen())
	if _, err := p.Run(); err != nil {
		fmt.Println("tui:", err)
		return 1
	}
	return 0
}

func (m model) Init() tea.Cmd {
	return tea.Tick(500*time.Millisecond, func(t time.Time) tea.Msg { return tickMsg(t) })
}

func (m model) send(cmd string, args any) {
	if !driver.SendLocal(m.cfg, cmd, args) {
		m.msg = "daemon not reachable on local protocol"
	}
}

func (m model) Update(msg tea.Msg) (tea.Model, tea.Cmd) {
	switch msg := msg.(type) {
	case tea.WindowSizeMsg:
		m.width = msg.Width
	case tickMsg:
		m.status = driver.Status(m.cfg)
		return m, tea.Tick(500*time.Millisecond, func(t time.Time) tea.Msg { return tickMsg(t) })
	case tea.KeyMsg:
		key := msg.String()
		if key == "ctrl+c" {
			return m, tea.Quit
		}
		switch m.mode {
		case "auth":
			switch key {
			case "enter":
				status, data, err := daemon.API(m.cfg, "POST", "/api/player/auth",
					map[string]any{"passcode": m.passcode})
				if err != nil {
					m.msg = err.Error()
				} else if status == 200 {
					if tok, ok := data["token"].(string); ok {
						m.cfg.WriteINI("auth", "token", tok)
						m.cfg.Token = tok
						m.mode = "main"
						m.msg = "authed"
					}
				} else {
					m.msg = fmt.Sprintf("auth failed http %d POST %s/auth", status, m.cfg.API)
				}
				m.passcode = ""
			case "backspace":
				if len(m.passcode) > 0 {
					m.passcode = m.passcode[:len(m.passcode)-1]
				}
			case "esc":
				m.mode = "main"
			case "tab":
				// passkey alternative (oz dec 17 2026);
				// passcode entry above stays.
				m.msg = "passkey auth…"
				token, err := passkey.Login(
					func(path string, body any) (int, map[string]any, error) {
						return daemon.API(m.cfg, "POST", path, body)
					})
				if err != nil {
					m.msg = err.Error()
				} else {
					m.cfg.WriteINI("auth", "token", token)
					m.cfg.Token = token
					m.mode = "main"
					m.msg = "authed (passkey)"
				}
			default:
				if len(key) == 1 {
					m.passcode += key
				}
			}
		case "search":
			switch key {
			case "esc":
				m.mode = "main"
			case "enter", "shift+enter":
				if m.sel < len(m.results) {
					if key == "enter" {
						m.send("play-track", map[string]any{"track_id": m.results[m.sel].ID})
					} else {
						m.send("queue", map[string]any{"track_id": m.results[m.sel].ID, "next": true})
					}
					m.mode = "main"
				}
			case "up", "ctrl+p":
				if m.sel > 0 {
					m.sel--
				}
			case "down", "ctrl+n":
				if m.sel < len(m.results)-1 {
					m.sel++
				}
			case "backspace":
				if len(m.query) > 0 {
					m.query = m.query[:len(m.query)-1]
				}
				m.refreshSearch()
			default:
				if len(key) == 1 {
					m.query += key
					m.refreshSearch()
				}
			}
		case "eq":
			switch key {
			case "esc", "e":
				m.mode = "main"
			case "h", "left":
				if m.eqBand > 0 {
					m.eqBand--
				}
			case "l", "right":
				if m.eqBand < m.eqState.Graphic.Count-1 {
					m.eqBand++
				}
			case "j", "down", "k", "up":
				d := 1.0
				if key == "j" || key == "down" {
					d = -1
				}
				for len(m.eqState.Graphic.Gains) < m.eqState.Graphic.Count {
					m.eqState.Graphic.Gains = append(m.eqState.Graphic.Gains, 0)
				}
				g := m.eqState.Graphic.Gains[m.eqBand] + d
				if g > 12 {
					g = 12
				}
				if g < -12 {
					g = -12
				}
				m.eqState.Graphic.Gains[m.eqBand] = g
				m.eqState.On = true
				m.pushEQ()
			case "f":
				for i := range m.eqState.Graphic.Gains {
					m.eqState.Graphic.Gains[i] = 0
				}
				m.pushEQ()
			case "o":
				m.eqState.On = !m.eqState.On
				m.pushEQ()
			}
		default: // main
			switch key {
			case "q", "esc":
				return m, tea.Quit
			case "space":
				m.send("toggle", map[string]any{})
			case "n", "right":
				m.send("next", map[string]any{})
			case "p", "left":
				m.send("prev", map[string]any{})
			case "s":
				m.send("stop", map[string]any{})
			case "m":
				m.send("mute", map[string]any{})
			case "x":
				m.send("shuffle", map[string]any{})
			case "r":
				m.send("repeat", map[string]any{})
			case "/":
				m.mode = "search"
				m.refreshSearch()
			case "e":
				m.mode = "eq"
			case "+", "=":
				m.send("volume", map[string]any{"level": vol(m.status) + 0.05})
			case "-":
				m.send("volume", map[string]any{"level": vol(m.status) - 0.05})
			}
		}
	}
	return m, nil
}

func vol(st map[string]any) float64 {
	if v, ok := st["volume"].(float64); ok {
		return v
	}
	return 0.8
}

func (m *model) refreshSearch() {
	m.results = player.FilterLibrary(daemon.LoadLibrary(m.cfg, false), m.query, 50)
	m.sel = 0
}

func (m model) pushEQ() {
	b, _ := json.Marshal(m.eqState.Sanitized())
	var payload any
	_ = json.Unmarshal(b, &payload)
	m.send("eq", payload)
}

func fmtTime(s float64) string {
	return fmt.Sprintf("%d:%02d", int(s)/60, int(s)%60)
}

func (m model) View() string {
	var b strings.Builder
	b.WriteString(accent.Render("la.playa") + dim.Render("  go daemon client") + "\n")
	b.WriteString(dim.Render(strings.Repeat(".", 48)) + "\n")
	st := m.status
	if st == nil || st["daemon"] != true {
		b.WriteString("daemon not running -- start: casu-daemon daemon\n")
		if e, ok := st["api_error"].(string); ok && e != "" {
			b.WriteString(e + "\n")
		}
	} else {
		playing := "paused"
		if st["is_playing"] == true {
			playing = "playing"
		}
		b.WriteString(title.Render(fmt.Sprint(st["title"])) + " -- " + fmt.Sprint(st["artist"]) + "\n")
		pos, _ := st["position"].(float64)
		dur, _ := st["duration"].(float64)
		bar := ""
		if dur > 0 {
			n := int(pos / dur * 40)
			if n > 40 {
				n = 40
			}
			bar = strings.Repeat("#", n) + strings.Repeat("-", 40-n)
		}
		b.WriteString(fmt.Sprintf("%s [%s] %s/%s vol %.0f%% shuffle=%v repeat=%v\n",
			playing, bar, fmtTime(pos), fmtTime(dur), vol(st)*100, st["shuffle"], st["repeat"]))
		if q, ok := st["queue"].([]any); ok && len(q) > 0 {
			b.WriteString(dim.Render("queue:") + "\n")
			for i, item := range q {
				if i >= 10 {
					break
				}
				if mm, ok := item.(map[string]any); ok {
					marker := "  "
					if float64(i) == st["index"] {
						marker = accent.Render("> ")
					}
					b.WriteString(fmt.Sprintf("%s%s -- %s\n", marker, mm["title"], mm["artist"]))
				}
			}
		}
	}
	switch m.mode {
	case "auth":
		b.WriteString("\npasscode for " + m.cfg.API + ": " + strings.Repeat("*", len(m.passcode)) + "  (enter = passcode, tab = passkey)\n")
	case "search":
		b.WriteString("\nfind: " + m.query + "\n")
		for i, t := range m.results {
			if i >= 15 {
				break
			}
			marker := "  "
			if i == m.sel {
				marker = accent.Render("> ")
			}
			b.WriteString(fmt.Sprintf("%s%s -- %s\n", marker, t.Title, t.Artist))
		}
	case "eq":
		b.WriteString(fmt.Sprintf("\neq %v graphic %d bands (h/l band, j/k gain, f flat, o toggle)\n",
			m.eqState.On, m.eqState.Graphic.Count))
		freqs := eq.BandFreqs(m.eqState.Graphic.Count)
		for i := 0; i < m.eqState.Graphic.Count; i++ {
			g := 0.0
			if i < len(m.eqState.Graphic.Gains) {
				g = m.eqState.Graphic.Gains[i]
			}
			n := int((g + 12) / 24 * 20)
			marker := "  "
			if i == m.eqBand {
				marker = accent.Render("> ")
			}
			b.WriteString(fmt.Sprintf("%s%7.0fhz %+5.1fdb %s\n", marker, freqs[i], g, strings.Repeat("#", n)))
		}
	}
	if m.msg != "" {
		b.WriteString("\n" + m.msg + "\n")
	}
	b.WriteString(dim.Render("\nspace play/pause  n/p next/prev  / find  e eq  m mute  x shuffle  r repeat  +/- vol  q quit"))
	return b.String()
}
