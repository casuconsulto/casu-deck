package cast

import (
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestDLNABrowseDIDL(t *testing.T) {
	d := newDLNAServer()
	d.base = "http://192.168.1.9:49152"
	d.publish([]Track{{
		Title: "a & b <live>", Artist: "oz",
		Album: "x", DurationMS: 185000,
		AudioURL: "https://tunes.casuconsulto.click/a.mp3",
	}})
	root, n := d.didl("0", "BrowseDirectChildren")
	if n != 1 || !strings.Contains(root, `id="1"`) {
		t.Fatalf("root: %s", root)
	}
	list, n := d.didl("1", "BrowseDirectChildren")
	if n != 1 ||
		!strings.Contains(list, "a &amp; b &lt;live&gt;") ||
		!strings.Contains(list,
			`protocolInfo="http-get:*:audio/mpeg:*"`) ||
		!strings.Contains(list, `duration="0:03:05"`) ||
		!strings.Contains(list,
			"https://tunes.casuconsulto.click/a.mp3") {
		t.Fatalf("list: %s", list)
	}
	if _, n := d.didl("t9", "BrowseMetadata"); n != 0 {
		t.Fatalf("stale item n=%d", n)
	}
}

func TestDLNAControlBrowseSOAP(t *testing.T) {
	d := newDLNAServer()
	d.publish([]Track{{Title: "song",
		AudioURL: "https://example.com/s.flac"}})
	body := `<?xml version="1.0"?><s:Envelope ` +
		`xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">` +
		`<s:Body><u:Browse xmlns:u="urn:schemas-upnp-org:service:ContentDirectory:1">` +
		`<ObjectID>1</ObjectID>` +
		`<BrowseFlag>BrowseDirectChildren</BrowseFlag>` +
		`</u:Browse></s:Body></s:Envelope>`
	req := httptest.NewRequest("POST", "/dlna/control",
		strings.NewReader(body))
	req.Header.Set("SOAPAction",
		`"urn:schemas-upnp-org:service:ContentDirectory:1#Browse"`)
	rec := httptest.NewRecorder()
	d.handleControl(rec, req)
	out, _ := io.ReadAll(rec.Result().Body)
	if !strings.Contains(string(out), "song") ||
		!strings.Contains(string(out), "audio/flac") ||
		!strings.Contains(string(out),
			"<NumberReturned>1</NumberReturned>") {
		t.Fatalf("soap: %s", out)
	}
	if !strings.Contains(d.descriptionXML(),
		"MediaServer:1") ||
		!strings.Contains(d.descriptionXML(),
			dlnaFriendlyName) {
		t.Fatal("description")
	}
	resps := d.ssdpResponses("M-SEARCH * HTTP/1.1\r\n" +
		"ST: ssdp:all\r\n\r\n")
	if len(resps) != len(ssdpTargets) ||
		!strings.Contains(resps[0], "LOCATION: ") {
		t.Fatalf("ssdp: %v", resps)
	}
	if got := d.ssdpResponses("M-SEARCH * HTTP/1.1\r\n" +
		"ST: roku:ecp\r\n\r\n"); len(got) != 0 {
		t.Fatalf("roku st must not match: %v", got)
	}
}

func TestSendTrackDLNAFallback(t *testing.T) {
	fake, srv := newFakeRoku(t)
	fake.apps = `<?xml version="1.0" encoding="UTF-8" ?>` +
		`<apps><app id="837" type="appl">YouTube</app>` +
		`<app id="2213" type="appl">Roku Media Player</app></apps>`
	svc := NewService(Config{Enabled: true, IP: srv.URL})
	// no lan bind in tests: pre-seed a started-flag
	// server whose start() is a no-op.
	svc.dlna = newDLNAServer()
	svc.dlna.srv = &http.Server{}
	svc.dlna.base = "http://192.168.1.9:49152"
	res := svc.SendTrack(Track{
		Title:    "song",
		AudioURL: "https://tunes.casuconsulto.click/a.mp3",
	})
	if !res.OK || res.Detail["via"] != "dlna" {
		t.Fatalf("dlna fallback: %+v", res)
	}
	if !fake.saw("POST /launch/2213") {
		t.Fatalf("rmp not launched: %v", fake.requests)
	}
	if got := svc.dlna.snapshot(); len(got) != 1 ||
		got[0].Title != "song" {
		t.Fatalf("published: %+v", got)
	}
	if !strings.Contains(res.Message, "la.cast") {
		t.Fatalf("message: %s", res.Message)
	}
}

func TestSendTrackNoReceiverNamesAlternatives(t *testing.T) {
	fake, srv := newFakeRoku(t)
	fake.apps = `<?xml version="1.0" encoding="UTF-8" ?>` +
		`<apps><app id="837" type="appl">YouTube</app></apps>`
	svc := NewService(Config{Enabled: true, IP: srv.URL})
	res := svc.SendTrack(Track{
		Title:    "song",
		AudioURL: "https://tunes.casuconsulto.click/a.mp3",
	})
	if res.OK ||
		!strings.Contains(res.Message, "media assistant") ||
		!strings.Contains(res.Message, "roku media player") ||
		!strings.Contains(res.Message, "win+k") {
		t.Fatalf("alternatives: %+v", res)
	}
	if fake.count("POST /launch/") != 0 {
		t.Fatalf("doomed launch: %v", fake.requests)
	}
}
