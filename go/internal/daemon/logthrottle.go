package daemon

import (
	"fmt"
	"sync"
	"time"

	"laplaya/internal/config"
)

// failureLog: time-throttled failure logging (oz dec 14 2026:
// heartbeat/poll timeout lines repeated over and over). isolated
// failures reset the consecutive counter on success, so count-based
// throttling logged every single one. this logs at most once per
// window per kind, counts suppressed repeats, and notes recovery
// once when the api answers again after a logged failure.
type failureLog struct {
	mu         sync.Mutex
	window     time.Duration
	lastLogged map[string]time.Time
	suppressed map[string]int
	failing    map[string]bool
}

var apiFailures = &failureLog{
	window:     5 * time.Minute,
	lastLogged: map[string]time.Time{},
	suppressed: map[string]int{},
	failing:    map[string]bool{},
}

// fail records a failure of kind; logs if the window allows.
func (f *failureLog) fail(cfg *config.Config, kind, msg string) {
	f.mu.Lock()
	now := time.Now()
	f.failing[kind] = true
	if last, ok := f.lastLogged[kind]; ok && now.Sub(last) < f.window {
		f.suppressed[kind]++
		f.mu.Unlock()
		return
	}
	suppressed := f.suppressed[kind]
	f.suppressed[kind] = 0
	f.lastLogged[kind] = now
	f.mu.Unlock()
	if suppressed > 0 {
		msg = fmt.Sprintf("%s (+%d similar suppressed)", msg, suppressed)
	}
	Log(cfg, msg)
}

// ok records a success; logs recovery once if failures were logged.
func (f *failureLog) ok(cfg *config.Config, kind string) {
	f.mu.Lock()
	wasFailing := f.failing[kind]
	suppressed := f.suppressed[kind]
	f.failing[kind] = false
	f.suppressed[kind] = 0
	f.mu.Unlock()
	if wasFailing {
		if suppressed > 0 {
			Log(cfg, fmt.Sprintf("%s recovered (+%d failures suppressed)", kind, suppressed))
		} else {
			Log(cfg, kind+" recovered")
		}
	}
}
