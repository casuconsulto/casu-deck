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
