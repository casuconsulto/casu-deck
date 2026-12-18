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
