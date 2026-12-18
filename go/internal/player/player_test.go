package player

import "testing"

func TestNextSemantics(t *testing.T) {
	if ResolveNext(0, -1, "off", false, .5) != -1 ||
		ResolveNext(3, 0, "off", false, .5) != 1 ||
		ResolveNext(3, 2, "off", false, .5) != -1 ||
		ResolveNext(3, 2, "all", false, .5) != 0 ||
		ResolveNext(3, 1, "one", false, .5) != 1 ||
		ResolveNext(3, 1, "off", true, .5) != 2 {
		t.Fatal("next semantics")
	}
}

func TestSearchAllTerms(t *testing.T) {
	tracks := []Track{{ID: "1", Title: "mvsk", Artist: "ozmos"}, {ID: "2", Title: "other", Artist: "ozmos"}}
	if len(FilterLibrary(tracks, "mvsk ozmos", 50)) != 1 || len(FilterLibrary(tracks, "ozmos", 50)) != 2 {
		t.Fatal("search")
	}
}

// oz dec 18 2026 14:58 cst: slug finds untypable
// display name, folded either way.
func TestSearchSlugFoldedName(t *testing.T) {
	tracks := []Track{
		{ID: "1", Title: "aphid",
			Artist:  "A N . K A L × B A D",
			Account: "an-kal-x-bad"},
		{ID: "2", Title: "other", Artist: "morbid",
			Account: "morbid"},
	}
	for _, q := range []string{"an-kal-x-bad",
		"ankalxbad", "ankal", "an kal"} {
		if got := FilterLibrary(tracks, q, 50); len(got) != 1 ||
			got[0].ID != "1" {
			t.Fatalf("query %q: %v", q, got)
		}
	}
}

// oz dec 18 2026: canonical ożmøs, ozmos is the search
// alias -- diacritic fold matches both spellings both
// ways (ż and ø; ø has no decomposition).
func TestSearchDiacriticFoldOzmos(t *testing.T) {
	tracks := []Track{
		{ID: "1", Title: "the m00n", Artist: "ożmøs"},
		{ID: "2", Title: "old spelling", Artist: "ozmos"},
		{ID: "3", Title: "other", Artist: "morbid"},
	}
	for _, q := range []string{"ozmos", "ożmøs", "OŻMØS",
		"m00n ozmos", "m00n ożmøs"} {
		got := FilterLibrary(tracks, q, 50)
		want := 2
		if q[0] == 'm' {
			want = 1
		}
		if len(got) != want {
			t.Fatalf("query %q: %d tracks %v", q, len(got), got)
		}
	}
	if FoldSearch("ożmøs") != "ozmos" ||
		FoldSearch("oz\u0307møs") != "ozmos" || // decomposed ż
		FoldSearch("Björk") != "bjork" {
		t.Fatalf("fold: %q %q %q", FoldSearch("ożmøs"),
			FoldSearch("oz\u0307møs"), FoldSearch("Björk"))
	}
}
