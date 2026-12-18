package cast

import (
	"strings"
	"testing"
)

func TestParsePLS(t *testing.T) {
	u, err := ParsePLS("[playlist]\nNumberOfEntries=1\n" +
		"File1=https://api.casuconsulto.click/player/radio.mp3\n" +
		"Title1=la.playa\n")
	if err != nil || !strings.HasSuffix(u, "radio.mp3") {
		t.Fatalf("pls: %q %v", u, err)
	}
	if _, err := ParsePLS("[playlist]\n"); err == nil {
		t.Fatal("empty pls must fail by name")
	}
}

func TestSendStreamAndPlaylistMediaAssistant(t *testing.T) {
	fake, srv := newFakeRoku(t)
	svc := NewService(Config{Enabled: true, IP: srv.URL})
	res := svc.SendStream(
		"https://api.casuconsulto.click/player/radio.mp3", "")
	if !res.OK {
		t.Fatalf("stream: %+v", res)
	}
	joined := strings.Join(fake.requests, "\n")
	if !strings.Contains(joined, "isLive=true") ||
		!strings.Contains(joined, "songFormat=mp3") {
		t.Fatalf("stream launch: %s", joined)
	}
	res = svc.SendPlaylist([]Track{
		{Title: "one", AudioURL: "https://x/1.mp3",
			DurationMS: 60000},
		{Title: "two", AudioURL: "https://x/2.mp3",
			DurationMS: 60000},
		{Title: "local", AudioURL: `C:\m\3.mp3`},
	}, "test list")
	if !res.OK || res.Detail["tracks"] != 2 ||
		res.Detail["skipped"] != 1 {
		t.Fatalf("playlist: %+v", res)
	}
	joined = strings.Join(fake.requests, "\n")
	if !strings.Contains(joined, "/input?") ||
		!strings.Contains(joined, "enqueue=true") {
		t.Fatalf("enqueue second: %s", joined)
	}
}
