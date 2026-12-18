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

// foldSearch: letters/digits only, lowercased, diacritics
// stripped, so untypable display names match their slug
// (oz dec 18 2026 14:58 cst: an-kal-x-bad finds
// "A N . K A L × B A D") and canonical ożmøs matches the
// ozmos alias either way (dec 18: ż/ø must fold to z/o --
// ø has no unicode decomposition, so the table below is
// load-bearing, not decoration). mirrors c#
// ArtistNames.Fold.
func foldSearch(text string) string {
	var b strings.Builder
	for _, r := range text {
		if unicode.Is(unicode.Mn, r) {
			continue // combining mark (decomposed form)
		}
		if folded, ok := foldRunes[unicode.ToLower(r)]; ok {
			b.WriteString(folded)
			continue
		}
		if unicode.IsLetter(r) || unicode.IsDigit(r) {
			b.WriteRune(unicode.ToLower(r))
		}
	}
	return b.String()
}

// FoldSearch is foldSearch for daemon-side artist matching.
func FoldSearch(text string) string { return foldSearch(text) }

// foldRunes: precomposed latin letters -> ascii base.
// covers latin-1 supplement + latin extended-a common
// letters; anything else keeps its letter (still
// searchable verbatim, just not ascii-folded).
var foldRunes = map[rune]string{
	'à': "a", 'á': "a", 'â': "a", 'ã': "a", 'ä': "a",
	'å': "a", 'æ': "ae", 'ç': "c", 'è': "e", 'é': "e",
	'ê': "e", 'ë': "e", 'ì': "i", 'í': "i", 'î': "i",
	'ï': "i", 'ð': "d", 'ñ': "n", 'ò': "o", 'ó': "o",
	'ô': "o", 'õ': "o", 'ö': "o", 'ø': "o", 'ù': "u",
	'ú': "u", 'û': "u", 'ü': "u", 'ý': "y", 'þ': "th",
	'ÿ': "y", 'ß': "ss", 'ā': "a", 'ă': "a", 'ą': "a",
	'ć': "c", 'ĉ': "c", 'ċ': "c", 'č': "c", 'ď': "d",
	'đ': "d", 'ē': "e", 'ĕ': "e", 'ė': "e", 'ę': "e",
	'ě': "e", 'ĝ': "g", 'ğ': "g", 'ġ': "g", 'ģ': "g",
	'ĥ': "h", 'ħ': "h", 'ĩ': "i", 'ī': "i", 'ĭ': "i",
	'į': "i", 'ı': "i", 'ĵ': "j", 'ķ': "k", 'ĺ': "l",
	'ļ': "l", 'ľ': "l", 'ŀ': "l", 'ł': "l", 'ń': "n",
	'ņ': "n", 'ň': "n", 'ŋ': "n", 'ō': "o", 'ŏ': "o",
	'ő': "o", 'œ': "oe", 'ŕ': "r", 'ŗ': "r", 'ř': "r",
	'ś': "s", 'ŝ': "s", 'ş': "s", 'š': "s", 'ţ': "t",
	'ť': "t", 'ŧ': "t", 'ũ': "u", 'ū': "u", 'ŭ': "u",
	'ů': "u", 'ű': "u", 'ų': "u", 'ŵ': "w", 'ŷ': "y",
	'ź': "z", 'ż': "z", 'ž': "z", 'ƒ': "f", 'ơ': "o",
	'ư': "u", 'ǎ': "a", 'ǐ': "i", 'ǒ': "o", 'ǔ': "u",
	'ǧ': "g", 'ȟ': "h", 'ȧ': "a", 'ȩ': "e", 'ȯ': "o",
	'ȳ': "y",
}

func FilterLibrary(tracks []Track, query string, cap int) []Track {
	terms := strings.Fields(strings.ToLower(query))
	// artist rename alias (oz dec 17): 888hgc is hgc now;
	// searching the old name still finds them. ozmos ->
	// ożmøs needs no alias entry: the diacritic fold makes
	// both spellings match both ways.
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
