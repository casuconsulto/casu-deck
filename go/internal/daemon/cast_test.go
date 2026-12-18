package daemon

import (
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
	"time"

	"laplaya/internal/config"
)

// fake tv for the daemon lane: device-info + apps +
// keypress/launch recorder.
type fakeTV struct {
	mu       sync.Mutex
	requests []string
}

func newFakeTV(t *testing.T) (*fakeTV, *httptest.Server) {
	t.Helper()
	f := &fakeTV{}
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			f.mu.Lock()
			f.requests = append(f.requests,
				r.Method+" "+r.URL.RequestURI())
			f.mu.Unlock()
			switch {
			case r.URL.Path == "/query/device-info":
				fmt.Fprint(w, `<device-info>`+
					`<user-device-name>living room tv</user-device-name>`+
					`<model-name>onn Roku TV</model-name>`+
					`<serial-number>TESTSERIAL</serial-number>`+
					`<ecp-setting-mode>permissive</ecp-setting-mode>`+
					`<is-tv>true</is-tv></device-info>`)
			case r.URL.Path == "/query/apps":
				fmt.Fprint(w, `<apps><app id="837" type="appl" version="1">YouTube</app></apps>`)
			case r.URL.Path == "/query/active-app":
				fmt.Fprint(w, `<active-app><app id="837">YouTube</app></active-app>`)
			case r.URL.Path == "/query/media-player":
				fmt.Fprint(w, `<player state="play"><position>1000 ms</position><duration>60000 ms</duration></player>`)
			default:
				w.WriteHeader(http.StatusOK)
			}
		}))
	t.Cleanup(srv.Close)
	return f, srv
}

func (f *fakeTV) saw(want string) bool {
	f.mu.Lock()
	defer f.mu.Unlock()
	for _, r := range f.requests {
		if r == want {
			return true
		}
	}
	return false
}

func castTestRuntime(t *testing.T, srv *httptest.Server) *runtime {
	t.Helper()
	cfg := &config.Config{
		CacheDir: t.TempDir(),
		CastIP:   srv.URL,
	}
	rt := testRuntime(cfg)
	rt.resultPoster = func(map[string]any) {}
	return rt
}

func waitCastEvent(t *testing.T, rt *runtime) event {
	t.Helper()
	select {
	case ev := <-rt.events:
		if ev.kind != "cast" {
			t.Fatalf("event kind %q, want cast", ev.kind)
		}
		return ev
	case <-time.After(5 * time.Second):
		t.Fatal("no cast event within 5s")
		return event{}
	}
}

func TestCastLocalExecutesDirect(t *testing.T) {
	f, srv := newFakeTV(t)
	rt := castTestRuntime(t, srv)
	_, resp := rt.apply(Cmd{Cmd: "cast-volume-up"})
	if resp["ok"] != true || resp["accepted"] != true {
		t.Fatalf("local cast resp: %+v", resp)
	}
	ev := waitCastEvent(t, rt)
	rt.handleCastEvent(ev)
	if !f.saw("POST /keypress/VolumeUp") {
		t.Fatalf("keypress not sent: %v", f.requests)
	}
	if rt.st.castState.Device != "living room tv" ||
		rt.st.message == "" {
		t.Fatalf("state/message: %+v %q",
			rt.st.castState, rt.st.message)
	}
	// status snapshot carries the cast readout
	snap := statusSnapshot(rt.cfg, rt.st)
	castMap, _ := json.Marshal(snap["cast"])
	if !strings.Contains(string(castMap),
		"living room tv") {
		t.Fatalf("status.cast: %s", castMap)
	}
}

func TestCastYouTubeLocal(t *testing.T) {
	f, srv := newFakeTV(t)
	rt := castTestRuntime(t, srv)
	_, resp := rt.apply(Cmd{Cmd: "cast-youtube",
		Args: []byte(`{"url":"https://youtu.be/dQw4w9WgXcQ"}`)})
	if resp["ok"] != true {
		t.Fatalf("resp: %+v", resp)
	}
	ev := waitCastEvent(t, rt)
	if ev.castRes == nil || !ev.castRes.OK {
		t.Fatalf("result: %+v", ev.castRes)
	}
	if !f.saw("POST /launch/837?contentId=dQw4w9WgXcQ&mediaType=movie") {
		t.Fatalf("launch: %v", f.requests)
	}
	// invalid url fails instantly, no tv contact
	_, resp = rt.apply(Cmd{Cmd: "cast-youtube",
		Args: []byte(`{"url":"https://example.com/x"}`)})
	if resp["ok"] != false {
		t.Fatalf("bad url must fail sync: %+v", resp)
	}
}

func TestCastAgentCardedByDefault(t *testing.T) {
	f, srv := newFakeTV(t)
	rt := castTestRuntime(t, srv)
	_, resp := rt.apply(Cmd{Cmd: "cast-youtube",
		Origin: "mcp", ID: "cast-1",
		Args: []byte(`{"url":"dQw4w9WgXcQ"}`)})
	if resp["pending"] != true {
		t.Fatalf("agent cast must park a card: %+v", resp)
	}
	if len(rt.st.pendingDialogues) != 1 {
		t.Fatalf("pending: %d", len(rt.st.pendingDialogues))
	}
	p := rt.st.pendingDialogues[0]
	if p.Class != "cast.launch" ||
		!strings.Contains(p.Body, "on the tv") {
		t.Fatalf("card: class=%q body=%q", p.Class, p.Body)
	}
	if f.saw("POST /launch/837?contentId=dQw4w9WgXcQ&mediaType=movie") {
		t.Fatal("agent cast executed before approval")
	}
	// mode=auto does not ungate cast
	rt2 := castTestRuntime(t, srv)
	rt2.cfg.ApprovalMode = "auto"
	_, resp = rt2.apply(Cmd{Cmd: "cast-power",
		Origin: "mcp", ID: "cast-2"})
	if resp["pending"] != true {
		t.Fatalf("mode=auto must still card cast: %+v",
			resp)
	}
	// policy.cast=always is oz's explicit ungate
	rt3 := castTestRuntime(t, srv)
	rt3.cfg.ApprovalPolicies = map[string]string{
		"cast": "always"}
	_, resp = rt3.apply(Cmd{Cmd: "cast-mute",
		Origin: "mcp", ID: "cast-3"})
	if resp["pending"] == true {
		t.Fatalf("policy.cast=always must execute: %+v",
			resp)
	}
	ev := waitCastEvent(t, rt3)
	if ev.castRes == nil || !ev.castRes.OK {
		t.Fatalf("ungated result: %+v", ev.castRes)
	}
}

func TestCastStatusAgentReadOnly(t *testing.T) {
	_, srv := newFakeTV(t)
	rt := castTestRuntime(t, srv)
	_, resp := rt.apply(Cmd{Cmd: "cast-status",
		Origin: "mcp", ID: "cast-4"})
	if resp["pending"] == true ||
		len(rt.st.pendingDialogues) != 0 {
		t.Fatalf("cast-status must not card: %+v", resp)
	}
	ev := waitCastEvent(t, rt)
	if ev.castRes == nil || !ev.castRes.OK ||
		ev.castRes.Detail["active_app"] != "YouTube" {
		t.Fatalf("status result: %+v", ev.castRes)
	}
}
