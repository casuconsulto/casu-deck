package config

import "testing"

func TestDeriveBasesAllForms(t *testing.T) {
	cases := []struct{ apiIn, webIn, web, api string }{
		{"", "", "https://tunes.casuconsulto.click", "https://api.casuconsulto.click/player"},
		{"", "https://x.example/", "https://x.example", "https://x.example/api/player"},
		{"https://api.example", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.example/api", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.example/api/player/", "", "https://api.example", "https://api.example/api/player"},
		{"https://api.casuconsulto.click/player", "", "https://api.casuconsulto.click", "https://api.casuconsulto.click/player"},
		{"https://api.example/player", "https://x.example", "https://x.example", "https://api.example/player"},
		{"https://api.example", "https://x.example", "https://x.example", "https://api.example/api/player"},
	}
	for _, c := range cases {
		web, api := DeriveBases(c.apiIn, c.webIn)
		if web != c.web || api != c.api {
			t.Errorf("DeriveBases(%q,%q)=(%q,%q) want (%q,%q)", c.apiIn, c.webIn, web, api, c.web, c.api)
		}
		// health url must never double-path
		if api+"/health" == "https://api.casuconsulto.click/player/player/health" {
			t.Errorf("double path for %q", c.apiIn)
		}
	}
}

func TestINIParse(t *testing.T) {
	m := ParseINI("[config]\napi_base_url=https://api.example/player\n; c\n[auth]\ntoken=abc\n")
	if m[[2]string{"config", "api_base_url"}] != "https://api.example/player" {
		t.Fatal(m)
	}
	if m[[2]string{"auth", "token"}] != "abc" {
		t.Fatal(m)
	}
}
