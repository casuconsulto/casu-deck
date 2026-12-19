package daemon

// ArtifactVersion is the daemon artifact's own build
// history (oz ruling dec 19 2026: each artifact its own
// version; the deck build number is the release train,
// not any single artifact's version):
// 0.1.0+daemon.<commit count over go/>.<sha7>, stamped
// by ci via -ldflags -X
// laplaya/internal/daemon.ArtifactVersion=...
// unstamped local builds read dev, honestly.
var ArtifactVersion = "0.1.0+daemon.dev"
