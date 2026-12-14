package daemon

import (
	"bufio"
	"fmt"
	"net"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"laplaya/internal/config"
)

// protocol proof: example client shape against go daemon socket
func TestLocalProtocolExampleClient(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	cmds := make(chan Cmd, 4)
	go ServeLocal(ln, cmds)
	for _, line := range []string{
		`{"cmd": "next", "args": {}}`,
		`{"cmd": "volume", "args": {"level": 0.5}}`,
		`{"cmd": "eq", "args": {"v":2,"on":true,"mode":"graphic","gain":0,"graphic":{"count":3,"gains":[1,0,-1]},"parametric":{"filters":[]}}}`,
	} {
		conn, err := net.Dial("tcp", ln.Addr().String())
		if err != nil {
			t.Fatal(err)
		}
		fmt.Fprintln(conn, line)
		resp, _ := bufio.NewReader(conn).ReadString('\n')
		conn.Close()
		if strings.TrimSpace(resp) != `{"ok":true}` {
			t.Fatalf("resp %q", resp)
		}
	}
	if (<-cmds).Cmd != "next" || (<-cmds).Cmd != "volume" || (<-cmds).Cmd != "eq" {
		t.Fatal("cmd order")
	}
}

func TestHealthCheckExactURL(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/player/health" {
			t.Errorf("path %s", r.URL.Path)
			w.WriteHeader(404)
			return
		}
		w.Write([]byte(`{"ok":true}`))
	}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL + "/player", CacheDir: t.TempDir()}
	if err := HealthCheck(cfg); err != nil {
		t.Fatal(err)
	}
	bad := &config.Config{API: "http://127.0.0.1:1/player", CacheDir: t.TempDir()}
	err := HealthCheck(bad)
	if err == nil || !strings.Contains(err.Error(), "http://127.0.0.1:1/player/health") {
		t.Fatalf("error must carry exact url: %v", err)
	}
}
