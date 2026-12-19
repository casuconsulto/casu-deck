package daemon

import "testing"

// per-artifact versioning: the daemon's own build counter
// parses out of its stamp; dev/unstamped is 0, and a feed
// snapshot suffix never becomes the component build.
func TestComponentBuildOf(t *testing.T) {
	cases := map[string]int{
		"0.1.71+build.71.abc1234":              71,
		"0.3.8+build.8.deadbee":                 8,
		"0.1.206+build.206.abc.snapshot.273":    206,
		"dev":                                   0,
		"":                                      0,
		"0.1.0":                                 0,
		"0.1.0+build.nope.abc":                  0,
	}
	for stamp, want := range cases {
		if got := componentBuildOf(stamp); got != want {
			t.Fatalf("componentBuildOf(%q) = %d, want %d",
				stamp, got, want)
		}
	}
}
