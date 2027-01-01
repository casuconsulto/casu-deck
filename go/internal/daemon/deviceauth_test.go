package daemon

import (
	"errors"
	"net/http"
	"net/http/httptest"
	"testing"

	"laplaya/internal/config"
)

func TestDeviceAuthCachesAndInvalidates(t *testing.T) {
	mints := 0
	d := &deviceAuth{mint: func() (string, int64, error) {
		mints++
		return "tok", 900, nil
	}}
	for i := 0; i < 3; i++ {
		tok, err := d.accessToken()
		if err != nil || tok != "tok" {
			t.Fatalf("accessToken = %q, %v", tok, err)
		}
	}
	if mints != 1 {
		t.Fatalf("mints = %d, want 1 (cached)", mints)
	}
	d.invalidate("other")
	if _, err := d.accessToken(); err != nil || mints != 1 {
		t.Fatalf("invalidate(other) reminted: mints=%d err=%v", mints, err)
	}
	d.invalidate("tok")
	if _, err := d.accessToken(); err != nil || mints != 2 {
		t.Fatalf("invalidate(tok): mints=%d err=%v", mints, err)
	}
}

func TestDeviceAuthErrorCached(t *testing.T) {
	mints := 0
	d := &deviceAuth{mint: func() (string, int64, error) {
		mints++
		return "", 0, errDeviceNotPaired
	}}
	for i := 0; i < 3; i++ {
		if _, err := d.accessToken(); !errors.Is(err, errDeviceNotPaired) {
			t.Fatalf("err = %v, want not-paired", err)
		}
	}
	if mints != 1 {
		t.Fatalf("mints = %d, want 1 (error cached)", mints)
	}
}

func TestMissingScopes(t *testing.T) {
	got := missingScopes(
		[]string{"hardchats:irc:read", "hardchats:irc:write"},
		PlayerScopes)
	if len(got) != len(PlayerScopes) {
		t.Fatalf("missing = %v, want all player scopes", got)
	}
	if got := missingScopes(PlayerScopes, PlayerScopes); len(got) != 0 {
		t.Fatalf("missing = %v, want none", got)
	}
}

func TestAPICallSendsBearerAndInvalidatesOn401(t *testing.T) {
	var gotAuth string
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			gotAuth = r.Header.Get("Authorization")
			w.WriteHeader(401)
			_, _ = w.Write([]byte(`{"ok":false}`))
		}))
	defer srv.Close()
	invalidated := ""
	cfg := &config.Config{API: srv.URL,
		Bearer: func() (string, error) { return "devtok", nil },
		BearerInvalidate: func(tok string) {
			invalidated = tok
		}}
	status, _, err := API(cfg, "GET", "/api/player/command", nil)
	if err != nil || status != 401 {
		t.Fatalf("status=%d err=%v", status, err)
	}
	if gotAuth != "Bearer devtok" {
		t.Fatalf("Authorization = %q", gotAuth)
	}
	if invalidated != "devtok" {
		t.Fatalf("invalidated = %q, want devtok", invalidated)
	}
}

// identity gate (oz jan 1 2027): playlist reads are
// identity content -- unpaired fails named before the
// request leaves the machine, never a silent public
// load of content the ui should not have shown.
// public station reads (now/radio) still survive.
func TestAPICallIdentityGate(t *testing.T) {
	hits := 0
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			hits++
			_, _ = w.Write([]byte("{}"))
		}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL,
		Bearer: func() (string, error) {
			return "", errDeviceNotPaired
		}}
	for _, path := range []string{
		"/api/player/playlist?id=sys%3Adl%3Ayoutube%3APLx",
		"/api/player/playlists",
	} {
		if _, _, err := API(cfg, "GET", path, nil); !errors.Is(err, errDeviceNotPaired) {
			t.Fatalf("%s err = %v, want not-paired", path, err)
		}
	}
	if hits != 0 {
		t.Fatalf("identity reads reached server %d times unpaired", hits)
	}
	status, _, err := API(cfg, "GET", "/api/player/now", nil)
	if err != nil || status != 200 {
		t.Fatalf("public now: status=%d err=%v", status, err)
	}
	if _, _, err := API(cfg, "POST", "/api/player/playlist",
		map[string]any{}); !errors.Is(err, errDeviceNotPaired) {
		t.Fatalf("post err = %v, want not-paired", err)
	}
}

func TestAPICallBearerErrorNamed(t *testing.T) {
	cfg := &config.Config{API: "https://example.invalid",
		Bearer: func() (string, error) {
			return "", errDeviceNotPaired
		}}
	_, _, err := API(cfg, "GET", "/api/player/command", nil)
	if !errors.Is(err, errDeviceNotPaired) {
		t.Fatalf("err = %v, want not-paired wrapped", err)
	}
}
