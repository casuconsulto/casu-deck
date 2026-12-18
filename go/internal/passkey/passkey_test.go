package passkey

import (
	"strings"
	"testing"
)

func TestParseOptionsRpOriginAllow(t *testing.T) {
	ch := B64Url(make([]byte, 32))
	o, err := ParseOptions(map[string]any{
		"challenge": ch,
		"rp_id":     "tunes.casuconsulto.click",
		"allow_credentials": []any{
			B64Url([]byte("cred-one")),
			map[string]any{"id": B64Url([]byte("cred-two"))},
			"!!not-b64!!",
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	if o.Origin != "https://tunes.casuconsulto.click" {
		t.Fatalf("origin %q", o.Origin)
	}
	if len(o.AllowCredentials) != 2 ||
		string(o.AllowCredentials[0]) != "cred-one" {
		t.Fatalf("allow %q", o.AllowCredentials)
	}
}

func TestParseOptionsRefusesMalformed(t *testing.T) {
	for _, data := range []map[string]any{
		{"challenge": "AA", "rp_id": "x.example"},
		{"challenge": B64Url(make([]byte, 32)), "rp_id": ""},
		{"challenge": B64Url(make([]byte, 32)),
			"rp_id": "x.example", "origin": "http://x.example"},
	} {
		if _, err := ParseOptions(data); err == nil {
			t.Fatalf("accepted %v", data)
		}
	}
}

func TestClientDataAndBodyShape(t *testing.T) {
	cd := ClientDataJSON(make([]byte, 32),
		"https://tunes.casuconsulto.click")
	if !strings.Contains(cd, `"type":"webauthn.get"`) ||
		!strings.Contains(cd, `"crossOrigin":false`) {
		t.Fatalf("clientData %s", cd)
	}
	body := AssertionBody(Assertion{
		CredentialID:      []byte("cid"),
		AuthenticatorData: []byte("ad"),
		Signature:         []byte("sig")}, cd)
	if body["credential_id"] != B64Url([]byte("cid")) ||
		body["client_data_json"] != B64Url([]byte(cd)) {
		t.Fatalf("body %v", body)
	}
}
