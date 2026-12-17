package player

import "testing"

func TestSortTracks(t *testing.T) {
	d100, d300 := 100.0, 300.0
	ts := []Track{
		{ID: "1", Title: "beta", Artist: "zed", Album: "b",
			DurationMS: &d300, CreatedAt: "2026-01-02", PlayCount: 5},
		{ID: "2", Title: "Alpha", Artist: "amy", Album: "a",
			DurationMS: &d100, CreatedAt: "2026-01-01", PlayCount: 9},
		{ID: "3", Title: "gamma", Artist: "amy"},
	}
	ids := func(spec string) string {
		s := ""
		for _, tr := range SortTracks(ts, spec) {
			s += tr.ID
		}
		return s
	}
	for spec, want := range map[string]string{
		"title:asc": "213", "title:desc": "312",
		"artist:asc": "231", "album:asc": "213",
		"album:desc": "123", "duration:asc": "213",
		"duration:desc": "123", "added:asc": "213",
		"playcount:desc": "213", "none:asc": "123",
		"bogus": "123",
	} {
		if got := ids(spec); got != want {
			t.Errorf("%s = %s, want %s", spec, got, want)
		}
	}
	if ts[0].ID != "1" {
		t.Error("input mutated")
	}
	if NormalizeSort("date-added:desc") != "added:desc" {
		t.Error("alias")
	}
}
