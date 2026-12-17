package player

import (
	"sort"
	"strings"
)

// NormalizeSort: "<key>:<asc|desc>", key none|title|artist|
// album|duration|added|playcount (oz dec 17 14:01 cst).
func NormalizeSort(spec string) string {
	s := strings.ToLower(strings.TrimSpace(spec))
	if s == "" {
		return "none:asc"
	}
	parts := strings.SplitN(s, ":", 2)
	key := strings.TrimSpace(parts[0])
	switch key {
	case "date", "date-added", "created":
		key = "added"
	case "plays", "play-count":
		key = "playcount"
	case "none", "title", "artist", "album", "duration",
		"added", "playcount":
	default:
		return "none:asc"
	}
	dir := "asc"
	if len(parts) > 1 && strings.TrimSpace(parts[1]) == "desc" {
		dir = "desc"
	}
	return key + ":" + dir
}

func sortMissing(t Track, key string) bool {
	switch key {
	case "duration":
		return t.DurationMS == nil
	case "added":
		return t.CreatedAt == ""
	case "album":
		return t.Album == ""
	}
	return false
}

func sortCompare(a, b Track, key string) int {
	str := func(x, y string) int {
		return strings.Compare(strings.ToLower(x),
			strings.ToLower(y))
	}
	title := func() int {
		if c := str(a.Title, b.Title); c != 0 {
			return c
		}
		return strings.Compare(a.ID, b.ID)
	}
	switch key {
	case "title":
		return title()
	case "artist":
		if c := str(a.Artist, b.Artist); c != 0 {
			return c
		}
		return title()
	case "album":
		if c := str(a.Album, b.Album); c != 0 {
			return c
		}
		return title()
	case "duration":
		if a.DurationMS != nil && b.DurationMS != nil {
			if *a.DurationMS < *b.DurationMS {
				return -1
			}
			if *a.DurationMS > *b.DurationMS {
				return 1
			}
		}
		return strings.Compare(a.ID, b.ID)
	case "added":
		if c := strings.Compare(a.CreatedAt, b.CreatedAt); c != 0 {
			return c
		}
		return strings.Compare(a.ID, b.ID)
	case "playcount":
		if a.PlayCount != b.PlayCount {
			if a.PlayCount < b.PlayCount {
				return -1
			}
			return 1
		}
		return title()
	}
	return 0
}

// SortTracks: stable, missing values last either direction.
// Returns a new slice; input untouched.
func SortTracks(tracks []Track, spec string) []Track {
	norm := NormalizeSort(spec)
	key := strings.SplitN(norm, ":", 2)[0]
	out := append([]Track{}, tracks...)
	if key == "none" {
		return out
	}
	desc := strings.HasSuffix(norm, ":desc")
	sort.SliceStable(out, func(i, j int) bool {
		mi, mj := sortMissing(out[i], key), sortMissing(out[j], key)
		if mi != mj {
			return mj
		}
		c := sortCompare(out[i], out[j], key)
		if desc {
			return c > 0
		}
		return c < 0
	})
	return out
}
