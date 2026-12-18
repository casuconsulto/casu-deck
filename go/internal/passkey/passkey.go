// Package passkey: passkey login alternative for the go clients
// (driver cli + tui), mirroring the wpf PasskeyLogin contract
// (oz dec 17 2026): POST {api}/auth/passkey/options {} ->
// {challenge, rp_id, origin?, allow_credentials?} (b64url), native
// webauthn assertion (windows hello / passkey picker, uv
// required), POST {api}/auth/passkey {credential_id,
// client_data_json, authenticator_data, signature} -> same token
// body as passcode auth. passcode stays as the fallback
// everywhere; enrollment happens on the web surfaces.
package passkey

import (
	"encoding/base64"
	"encoding/json"
	"fmt"
	"strings"
)

type Options struct {
	Challenge        []byte
	RpID             string
	Origin           string
	AllowCredentials [][]byte
}

func b64urlDecode(s string) ([]byte, error) {
	return base64.RawURLEncoding.DecodeString(
		strings.TrimRight(strings.TrimSpace(s), "="))
}

func B64Url(b []byte) string {
	return base64.RawURLEncoding.EncodeToString(b)
}

// ParseOptions validates the server options body the same way
// core PasskeyLogin.ParseOptions does: refuse malformed options
// before any ceremony.
func ParseOptions(data map[string]any) (Options, error) {
	var o Options
	ch, _ := data["challenge"].(string)
	b, err := b64urlDecode(ch)
	if err != nil || len(b) < 16 {
		return o, fmt.Errorf("passkey options: challenge missing/short")
	}
	o.Challenge = b
	o.RpID = strings.ToLower(strings.TrimSpace(
		fmt.Sprint(data["rp_id"])))
	if data["rp_id"] == nil || o.RpID == "" ||
		strings.ContainsAny(o.RpID, "/: ") {
		return o, fmt.Errorf("passkey options: rp_id missing/invalid")
	}
	o.Origin, _ = data["origin"].(string)
	o.Origin = strings.TrimSpace(o.Origin)
	if o.Origin == "" {
		o.Origin = "https://" + o.RpID
	}
	if !strings.HasPrefix(o.Origin, "https://") {
		return o, fmt.Errorf("passkey options: origin not https")
	}
	if allow, ok := data["allow_credentials"].([]any); ok {
		for _, c := range allow {
			id := ""
			switch v := c.(type) {
			case string:
				id = v
			case map[string]any:
				id, _ = v["id"].(string)
			}
			if id == "" {
				continue
			}
			if raw, err := b64urlDecode(id); err == nil &&
				len(raw) > 0 {
				o.AllowCredentials = append(
					o.AllowCredentials, raw)
			}
		}
	}
	return o, nil
}

func ClientDataJSON(challenge []byte, origin string) string {
	return `{"type":"webauthn.get","challenge":"` +
		B64Url(challenge) + `","origin":"` + origin +
		`","crossOrigin":false}`
}

type Assertion struct {
	CredentialID      []byte
	AuthenticatorData []byte
	Signature         []byte
}

func AssertionBody(a Assertion, clientData string) map[string]any {
	return map[string]any{
		"credential_id":      B64Url(a.CredentialID),
		"authenticator_data": B64Url(a.AuthenticatorData),
		"client_data_json":   B64Url([]byte(clientData)),
		"signature":          B64Url(a.Signature),
	}
}

// Post posts json to an /api/player/... path and returns
// (status, decoded body, error); daemon.API satisfies it via a
// closure in the caller, keeping this package cycle-free.
type Post func(path string, body any) (int, map[string]any, error)

// Login runs the full ceremony and returns the token the server
// minted (same token passcode auth mints).
func Login(post Post) (string, error) {
	status, data, err := post("/api/player/auth/passkey/options",
		map[string]any{})
	if err != nil {
		return "", err
	}
	if status != 200 {
		return "", fmt.Errorf(
			"passkey options failed: http %d (server may not "+
				"offer passkey yet; passcode still works)", status)
	}
	opts, err := ParseOptions(data)
	if err != nil {
		return "", err
	}
	clientData := ClientDataJSON(opts.Challenge, opts.Origin)
	assertion, err := GetAssertion(opts.RpID, clientData,
		opts.AllowCredentials)
	if err != nil {
		return "", err
	}
	status, data, err = post("/api/player/auth/passkey",
		AssertionBody(assertion, clientData))
	if err != nil {
		return "", err
	}
	if status != 200 {
		msg, _ := json.Marshal(data)
		return "", fmt.Errorf("passkey login refused: http %d %s",
			status, msg)
	}
	token, _ := data["token"].(string)
	if token == "" {
		return "", fmt.Errorf("passkey auth returned no token")
	}
	return token, nil
}
