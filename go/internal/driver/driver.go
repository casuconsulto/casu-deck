// Package driver: cli over api + local control; json stdout,
// exit 2 = unauthorized. same verbs as rust/ps1 driver.
package driver

import (
	"bufio"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"os"
	"path/filepath"
	"strings"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/daemon"
	"laplaya/internal/passkey"
	"laplaya/internal/player"
)

// SendLocalResp returns the daemon response payload (queue-list
// etc); ok=false when unreachable or daemon answered ok:false.
func SendLocalResp(cfg *config.Config, cmd string, args any) (map[string]any, bool) {
	conn, err := net.DialTimeout("tcp", fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort), 800*time.Millisecond)
	if err != nil {
		return map[string]any{"ok": false, "error": err.Error()}, false
	}
	defer conn.Close()
	line, _ := json.Marshal(map[string]any{"cmd": cmd, "args": args})
	conn.Write(append(line, '\n'))
	conn.SetReadDeadline(time.Now().Add(2 * time.Second))
	resp, _ := io.ReadAll(conn)
	var m map[string]any
	if json.Unmarshal(resp, &m) != nil {
		return map[string]any{"ok": false, "error": "bad daemon response"}, false
	}
	ok, _ := m["ok"].(bool)
	return m, ok
}

func SendLocal(cfg *config.Config, cmd string, args any) bool {
	conn, err := net.DialTimeout("tcp", fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort), 800*time.Millisecond)
	if err != nil {
		return false
	}
	defer conn.Close()
	line, _ := json.Marshal(map[string]any{"cmd": cmd, "args": args})
	conn.Write(append(line, '\n'))
	conn.SetReadDeadline(time.Now().Add(800 * time.Millisecond))
	resp, _ := io.ReadAll(conn)
	return strings.Contains(string(resp), "\"ok\":true")
}

func Status(cfg *config.Config) map[string]any {
	b, err := os.ReadFile(filepath.Join(cfg.CacheDir, "laplaya-status.json"))
	if err == nil {
		var m map[string]any
		if json.Unmarshal(b, &m) == nil {
			return m
		}
	}
	return map[string]any{"ok": false, "daemon": false}
}

func out(v any) { b, _ := json.Marshal(v); fmt.Println(string(b)) }

func Run(cfg *config.Config, args []string) int {
	verb := "help"
	if len(args) > 0 {
		verb = args[0]
	}
	switch verb {
	case "auth":
		fmt.Fprint(os.Stderr, "la.playa passcode: ")
		passcode, _ := bufio.NewReader(os.Stdin).ReadString('\n')
		status, data, err := daemon.API(cfg, "POST", "/api/player/auth",
			map[string]any{"passcode": strings.TrimSpace(passcode)})
		if err != nil {
			out(map[string]any{"ok": false, "error": err.Error()})
			return 2
		}
		if status == 200 {
			if token, ok := data["token"].(string); ok {
				cfg.WriteINI("auth", "token", token)
				cfg.Token = token
				live := SendLocal(cfg, "set-token", map[string]any{"token": token})
				out(map[string]any{"ok": true, "daemon_notified": live})
				return 0
			}
		}
		out(map[string]any{"ok": false, "status": status, "url": cfg.API + "/auth"})
		return 2
	case "auth-passkey":
		// passkey alternative to `auth` (oz dec 17 2026);
		// passcode verb above stays. same token minted.
		token, err := passkey.Login(
			func(path string, body any) (int, map[string]any, error) {
				return daemon.API(cfg, "POST", path, body)
			})
		if err != nil {
			out(map[string]any{"ok": false,
				"error": err.Error()})
			return 2
		}
		cfg.WriteINI("auth", "token", token)
		cfg.Token = token
		live := SendLocal(cfg, "set-token",
			map[string]any{"token": token})
		out(map[string]any{"ok": true, "method": "passkey",
			"daemon_notified": live})
		return 0
	case "reset-auth":
		// clear saved token; live daemon drops it too, no restart.
		cfg.WriteINI("auth", "token", "")
		was := cfg.Token != ""
		cfg.Token = ""
		live := SendLocal(cfg, "set-token", map[string]any{"token": ""})
		out(map[string]any{"ok": true, "had_token": was, "daemon_notified": live,
			"config": cfg.IniPath()})
		return 0
	case "config-path":
		out(map[string]any{"ok": true, "config": cfg.IniPath(),
			"dir": cfg.Dir, "cache_dir": cfg.CacheDir,
			"status": cfg.StatusPath(), "log": cfg.LogPath(),
			"api_base": cfg.API, "player_base": cfg.Base,
			"control_port": cfg.ControlPort, "has_token": cfg.Token != ""})
		return 0
	case "status":
		st := Status(cfg)
		fresh := false
		if fi, err := os.Stat(cfg.StatusPath()); err == nil {
			fresh = time.Since(fi.ModTime()) < 10*time.Second
		}
		st["daemon_fresh"] = fresh
		st["config"] = cfg.IniPath()
		st["log"] = cfg.LogPath()
		out(st)
		if fresh {
			return 0
		}
		return 1
	case "stop-daemon":
		ok := SendLocal(cfg, "shutdown", map[string]any{"reason": "driver-stop-daemon"})
		out(map[string]any{"ok": ok})
		if ok {
			return 0
		}
		return 1
	case "ui":
		fmt.Fprintln(os.Stderr, "go gui retired dec 13 2026 (froze); interface is the c# wpf client (casu-deck.exe), go binary is daemon only")
		return 2
	case "auth-status":
		out(map[string]any{"ok": cfg.Token != "", "api_base": cfg.API})
		if cfg.Token == "" {
			return 2
		}
		return 0
	case "health":
		if err := daemon.HealthCheck(cfg); err != nil {
			out(map[string]any{"ok": false, "error": err.Error()})
			return 1
		}
		out(map[string]any{"ok": true, "url": cfg.API + "/health"})
		return 0
	case "now":
		out(Status(cfg))
		return 0
	case "daemon-check":
		fresh := false
		if fi, err := os.Stat(filepath.Join(cfg.CacheDir, "laplaya-status.json")); err == nil {
			fresh = time.Since(fi.ModTime()) < 10*time.Second
		}
		out(map[string]any{"ok": fresh, "daemon": fresh})
		if fresh {
			return 0
		}
		return 1
	case "command":
		cmd := ""
		if len(args) > 1 {
			cmd = args[1]
		}
		var extra any = map[string]any{}
		if len(args) > 2 {
			_ = json.Unmarshal([]byte(args[2]), &extra)
		}
		resp, ok := SendLocalResp(cfg, cmd, extra)
		resp["via"] = "local"
		out(resp)
		if ok {
			return 0
		}
		return 1
	case "play", "queue":
		id := ""
		if len(args) > 1 {
			id = args[1]
		}
		cmd := "queue"
		if verb == "play" {
			cmd = "play-track"
		}
		ok := SendLocal(cfg, cmd, map[string]any{"track_id": id})
		out(map[string]any{"ok": ok})
		if ok {
			return 0
		}
		return 1
	case "eq", "crossfade":
		var payload any = map[string]any{}
		if len(args) > 1 {
			_ = json.Unmarshal([]byte(args[1]), &payload)
		}
		ok := SendLocal(cfg, verb, payload)
		out(map[string]any{"ok": ok})
		if ok {
			return 0
		}
		return 1
	case "queue-list", "system-playlists", "playlist-list":
		resp, ok := SendLocalResp(cfg, verb, map[string]any{})
		out(resp)
		if ok {
			return 0
		}
		return 1
	case "playlist-load", "m3u-load":
		// casu-daemon playlist-load <id> [--shuffle] | m3u-load <path>
		arg := ""
		if len(args) > 1 {
			arg = args[1]
		}
		shuffle := len(args) > 2 && args[2] == "--shuffle"
		key := "playlist_id"
		if verb == "m3u-load" {
			key = "path"
		}
		resp, ok := SendLocalResp(cfg, verb,
			map[string]any{key: arg, "shuffle": shuffle, "play": true})
		out(resp)
		if ok {
			return 0
		}
		return 1
	case "search":
		query := strings.Join(args[1:], " ")
		results := []map[string]any{}
		for _, t := range player.FilterLibrary(daemon.LoadLibrary(cfg, false), query, 50) {
			results = append(results, map[string]any{"id": t.ID, "title": t.Title, "artist": t.Artist})
		}
		out(map[string]any{"ok": true, "results": results})
		return 0
	default:
		fmt.Fprintln(os.Stderr, "casu-daemon daemon|tui|auth|reset-auth|auth-status|config-path|status|stop-daemon|health|now|command <cmd> [json]|play <id>|queue <id>|queue-list|system-playlists|playlist-load <id> [--shuffle]|m3u-load <path>|search <q>|daemon-check|eq '<json>'|crossfade '<json>'  (gui: casu-deck.exe)")
		return 2
	}
}
