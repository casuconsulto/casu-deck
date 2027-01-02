package daemon

import (
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"testing"

	"laplaya/internal/authclient"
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

// transient introspect blip (oz jan 2 2027): one 401 then
// 200 with the same bearer must not invalidate the token
// or surface as auth failure -- that flap rotated the
// refresh grant every 5m and toasted re-pair.
func TestAPICallTransient401RetriesSameBearer(t *testing.T) {
	hits := 0
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			hits++
			if hits <= 3 {
				w.WriteHeader(401)
				_, _ = w.Write([]byte(`{"ok":false}`))
				return
			}
			_, _ = w.Write([]byte(`{"ok":true}`))
		}))
	defer srv.Close()
	invalidated := ""
	cfg := &config.Config{API: srv.URL,
		Bearer: func() (string, error) { return "devtok", nil },
		BearerInvalidate: func(tok string) {
			invalidated = tok
		}}
	status, _, err := API(cfg, "GET", "/api/player/command", nil)
	if err != nil || status != 200 {
		t.Fatalf("status=%d err=%v", status, err)
	}
	if hits != 4 {
		t.Fatalf("hits=%d, want retry window", hits)
	}
	if invalidated != "" {
		t.Fatalf("invalidated = %q, want none", invalidated)
	}
}

// POSTs never retry on 401: not idempotent by contract.
func TestAPICallPost401NoRetry(t *testing.T) {
	hits := 0
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			hits++
			w.WriteHeader(401)
			_, _ = w.Write([]byte(`{"ok":false}`))
		}))
	defer srv.Close()
	cfg := &config.Config{API: srv.URL,
		Bearer: func() (string, error) { return "devtok", nil },
		BearerInvalidate: func(string) {}}
	status, _, err := API(cfg, "POST", "/api/player/now",
		map[string]any{"x": 1})
	if err != nil || status != 401 || hits != 1 {
		t.Fatalf("status=%d hits=%d err=%v", status, hits, err)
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

// oz jan 1 2027: local scope snapshot irc-only, server
// grant full scopes. mint must converge via checkin and
// succeed, not name tunes scopes missing forever.
func TestDeviceAuthMintConvergesScopes(t *testing.T) {
	full := []string{"hardchats:irc:read", "hardchats:irc:write",
		"tunes:command:send", "tunes:player:read",
		"tunes:player:write"}
	srv := httptest.NewServer(http.HandlerFunc(
		func(w http.ResponseWriter, r *http.Request) {
			switch r.URL.Path {
			case "/api/device/checkin":
				_ = json.NewEncoder(w).Encode(map[string]any{
					"state": "paired", "scopes": full})
			case "/api/device/refresh":
				_ = json.NewEncoder(w).Encode(map[string]any{
					"access_token": "at-tunes", "expires_in": 900,
					"refresh_token": "rt2"})
			default:
				w.WriteHeader(404)
			}
		}))
	defer srv.Close()
	client := &authclient.Client{Base: srv.URL, Dir: t.TempDir()}
	s := &authclient.State{DeviceID: "dev_test", Name: "lenovo",
		Scopes:  []string{"hardchats:irc:read", "hardchats:irc:write"},
		SignKey: make([]byte, 32), EncKey: make([]byte, 32),
		RefreshToken: "rt1", Paired: true}
	if err := client.Save(s); err != nil {
		t.Fatal(err)
	}
	d := &deviceAuth{client: client}
	tok, err := d.accessToken()
	if err != nil || tok != "at-tunes" {
		t.Fatalf("accessToken = %q, %v", tok, err)
	}
	loaded, _ := client.Load()
	if len(missingScopes(loaded.Scopes, PlayerScopes)) != 0 {
		t.Fatalf("scopes not converged on disk: %v", loaded.Scopes)
	}
}

// a re-pair rewrites the state file; the cached auth error
// must not be served past that change.
func TestDeviceAuthErrorCacheInvalidatedByStateChange(t *testing.T) {
	dir := t.TempDir()
	client := &authclient.Client{Dir: dir}
	seed := &authclient.State{DeviceID: "dev_old",
		SignKey: make([]byte, 32), EncKey: make([]byte, 32)}
	if err := client.Save(seed); err != nil {
		t.Fatal(err)
	}
	mints := 0
	d := &deviceAuth{client: client,
		mint: func() (string, int64, error) {
			mints++
			if mints == 1 {
				return "", 0, errDeviceNotPaired
			}
			return "tok", 900, nil
		}}
	if _, err := d.accessToken(); err == nil {
		t.Fatal("expected first mint to fail")
	}
	if _, err := d.accessToken(); err == nil || mints != 1 {
		t.Fatalf("error not cached: mints=%d err=%v", mints, err)
	}
	seed.DeviceID = "dev_new_longer_id"
	if err := client.Save(seed); err != nil {
		t.Fatal(err)
	}
	tok, err := d.accessToken()
	if err != nil || tok != "tok" || mints != 2 {
		t.Fatalf("state change did not invalidate: %q %v mints=%d",
			tok, err, mints)
	}
}
