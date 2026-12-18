// Package player: queue semantics + library, pure where possible.
// mirrors rust player.rs / ps1 Apply-Command exactly.
package player

import (
	"strings"
	"unicode"
)

type Track struct {
	ID         string   `json:"id"`
	Title      string   `json:"title"`
	Artist     string   `json:"artist"`
	Account    string   `json:"account"` // soundcloud slug; artist is display name (dec 18)
	AudioURL   string   `json:"audio_url"`
	DurationMS *float64 `json:"duration_ms"`
	Source     string   `json:"source"`
	SunoGroup  string   `json:"suno_group"`
	Album      string   `json:"album"`
	CreatedAt  string   `json:"created_at,omitempty"`
	PlayCount  int      `json:"play_count,omitempty"`
}

// ResolveNext: where "next" lands. -1 = stop. rand injected.
func ResolveNext(count, index int, repeat string, shuffle bool, rand float64) int {
	if count == 0 {
		return -1
	}
	if repeat == "one" && index >= 0 {
		return index
	}
	if shuffle && count > 1 {
		n := int(rand * float64(count))
		if n >= count {
			n = count - 1
		}
		if n == index {
			n = (n + 1) % count
		}
		return n
	}
	if index+1 < count {
		return index + 1
	}
	if repeat == "all" {
		return 0
	}
	return -1
}

// foldSearch: letters/digits only, lowercased, so
// untypable display names match their slug (oz dec 18
// 2026 14:58 cst: an-kal-x-bad finds
// "A N . K A L × B A D"). mirrors c# ArtistNames.Fold
// (minus diacritic stripping; library ui folds fully).
func foldSearch(text string) string {
	var b strings.Builder
	for _, r := range text {
		if unicode.IsLetter(r) || unicode.IsDigit(r) {
			b.WriteRune(unicode.ToLower(r))
		}
	}
	return b.String()
}

func FilterLibrary(tracks []Track, query string, cap int) []Track {
	terms := strings.Fields(strings.ToLower(query))
	// artist rename alias (oz dec 17): 888hgc is hgc now;
	// searching the old name still finds them.
	for i, term := range terms {
		if term == "888hgc" {
			terms[i] = "hgc"
		}
	}
	var out []Track
	for _, t := range tracks {
		hay := strings.ToLower(t.Title + " " + t.Artist + " " + t.Account) // slug stays searchable (dec 18)
		folded := foldSearch(hay)
		ok := true
		for _, term := range terms {
			if !strings.Contains(hay, term) &&
				!strings.Contains(folded, foldSearch(term)) {
				ok = false
				break
			}
		}
		if ok {
			out = append(out, t)
			if len(out) >= cap {
				break
			}
		}
	}
	return out
}
