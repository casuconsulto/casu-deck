package logia

import "time"

// slice 2 library (oz dec 26): bound logger, never
// throws into producer, error/fatal routing with
// dedupe window. toast kind/test excluded (no loop).
type Logger struct {
	store  *Store
	source Source
	fields map[string]any
}

func (s *Store) Logger(src Source) *Logger {
	return &Logger{store: s, source: src}
}
func (l *Logger) Child(fields map[string]any) *Logger {
	f := map[string]any{}
	for k, v := range l.fields {
		f[k] = v
	}
	for k, v := range fields {
		f[k] = v
	}
	return &Logger{l.store, l.source, f}
}
func (l *Logger) log(level, kind, msg string, fields map[string]any) (e Entry) {
	defer func() { _ = recover() }()
	f := map[string]any{}
	for k, v := range l.fields {
		f[k] = v
	}
	for k, v := range fields {
		f[k] = v
	}
	if len(f) == 0 {
		f = nil
	}
	return l.store.Put(Entry{Level: level, Kind: kind,
		Message: msg, Fields: f, Source: l.source})
}
func (l *Logger) Debug(k, m string, f map[string]any) Entry {
	return l.log("debug", k, m, f)
}
func (l *Logger) Info(k, m string, f map[string]any) Entry {
	return l.log("info", k, m, f)
}
func (l *Logger) Warn(k, m string, f map[string]any) Entry {
	return l.log("warn", k, m, f)
}
func (l *Logger) Error(k, m string, f map[string]any) Entry {
	return l.log("error", k, m, f)
}
func (l *Logger) Fatal(k, m string, f map[string]any) Entry {
	return l.log("fatal", k, m, f)
}
func (l *Logger) Test(m string) Entry {
	return l.log("info", "test", m, nil)
}

// routing: store calls OnRoute once per dedupe window
// for error/fatal (not toast/test kinds). the wanted
// check runs under the store lock; the call itself
// runs after unlock in put, so a handler that logs
// cannot deadlock and routing stays ordered.
var RouteWindow = 60 * time.Second

func (s *Store) routeWantedLocked(e Entry) bool {
	if s.OnRoute == nil {
		return false
	}
	if e.Level != "error" && e.Level != "fatal" {
		return false
	}
	if e.Kind == "toast" || e.Kind == "test" {
		return false
	}
	if s.routed == nil {
		s.routed = map[string]time.Time{}
	}
	key := e.Source.Module + "|" + e.Kind + "|" + e.Message
	now := time.Now()
	if t, ok := s.routed[key]; ok &&
		now.Sub(t) < RouteWindow {
		return false
	}
	s.routed[key] = now
	return true
}

// library-less sidecar stdout/stderr, tagged.
func (s *Store) IngestSidecarLine(module, stream, line string) *Entry {
	if line == "" {
		return nil
	}
	lvl := "info"
	if stream == "stderr" {
		lvl = "warn"
	}
	e := s.Put(Entry{Level: lvl, Kind: stream,
		Message: line,
		Source:  Source{Component: "sidecar", Module: module}})
	return &e
}
