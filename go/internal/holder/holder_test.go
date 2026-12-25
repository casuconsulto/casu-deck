package holder

import (
	"context"
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"laplaya/internal/config"
)

// fakeBrain is the slice-2 stand-in for a staged brain
// binary: scriptable health, blocking handle, drain/stop
// observability.
type fakeBrain struct {
	health    Health
	healthErr error
	healthLag time.Duration

	mu       sync.Mutex
	handled  []string
	drained  bool
	stopped  bool
	block    chan struct{} // when set, Handle waits on it
	entered  chan struct{} // closed on first Handle entry
	enterOne sync.Once
}

func newFakeBrain(version, hash string) *fakeBrain {
	return &fakeBrain{health: Health{Version: version,
		Protocol: ProtocolVersion, ConfigHash: hash,
		StateSchema: StateSchemaVersion}}
}

func (f *fakeBrain) Health(ctx context.Context) (Health, error) {
	if f.healthLag > 0 {
		select {
		case <-time.After(f.healthLag):
		case <-ctx.Done():
			return Health{}, ctx.Err()
		}
	}
	return f.health, f.healthErr
}

func (f *fakeBrain) Handle(ctx context.Context, req Request) (Response, error) {
	if f.entered != nil {
		f.enterOne.Do(func() { close(f.entered) })
	}
	if f.block != nil {
		select {
		case <-f.block:
		case <-ctx.Done():
			return Response{}, ctx.Err()
		}
	}
	f.mu.Lock()
	f.handled = append(f.handled, req.Cmd)
	f.mu.Unlock()
	return Response{Payload: map[string]any{"ok": true,
		"brain": f.health.Version, "cmd": req.Cmd}}, nil
}

func (f *fakeBrain) Drain(context.Context) error {
	f.mu.Lock()
	f.drained = true
	f.mu.Unlock()
	return nil
}

func (f *fakeBrain) Stop() error {
	f.mu.Lock()
	f.stopped = true
	f.mu.Unlock()
	return nil
}

func (f *fakeBrain) state() (handled []string, drained, stopped bool) {
	f.mu.Lock()
	defer f.mu.Unlock()
	return append([]string(nil), f.handled...), f.drained, f.stopped
}

type fakeSupervisor struct {
	brain Brain
	err   error
}

func (s fakeSupervisor) Spawn(context.Context) (Brain, error) {
	return s.brain, s.err
}

func testCoordinator(t *testing.T, initial *fakeBrain, hash string) (*Coordinator, *FileAuditSink) {
	t.Helper()
	sink := NewFileAuditSink(filepath.Join(t.TempDir(), "audit.jsonl"), 500)
	coord, err := NewCoordinator(initial, initial.health, CoordinatorConfig{
		ExpectedConfigHash: hash,
		HandshakeTimeout:   200 * time.Millisecond,
		DrainTimeout:       2 * time.Second,
		Audit:              sink,
	})
	if err != nil {
		t.Fatal(err)
	}
	return coord, sink
}

func TestConfigHashBindsBehaviorNotSecrets(t *testing.T) {
	a := &config.Config{API: "https://api.example/player",
		Token: "secret-one", Dir: "/one", CacheDir: "/one",
		ControlPort: 47831}
	b := *a
	b.Token = "secret-two"
	b.Dir, b.CacheDir = "/two", "/two"
	if ConfigHash(a) != ConfigHash(&b) {
		t.Fatal("token/dir change must not change config hash")
	}
	c := *a
	c.ApprovalPolicies = map[string]string{"hub-update": "ask:60"}
	if ConfigHash(a) == ConfigHash(&c) {
		t.Fatal("policy change must change config hash")
	}
	d := *a
	d.HolderEnabled = true
	if ConfigHash(a) == ConfigHash(&d) {
		t.Fatal("holder enablement must change config hash")
	}
	if len(ConfigHash(a)) != 64 {
		t.Fatalf("hash shape: %s", ConfigHash(a))
	}
}

// dec 25 2026: config changed since holder boot
// (volume) -> boot hash stale -> handoff refused
// after file swap. Refreshing the expectation
// from disk config lets the same candidate in.
func TestHandoffAfterConfigHashRefresh(t *testing.T) {
	initial := newFakeBrain("old", "boot-hash")
	coord, _ := testCoordinator(t, initial,
		"boot-hash")
	candidate := newFakeBrain("new", "fresh-hash")
	if err := coord.Handoff(context.Background(),
		candidate); err == nil {
		t.Fatal("stale expectation must refuse")
	}
	if old := coord.SetExpectedConfigHash(
		"fresh-hash"); old != "boot-hash" {
		t.Fatalf("old hash = %q", old)
	}
	candidate2 := newFakeBrain("new", "fresh-hash")
	if err := coord.Handoff(context.Background(),
		candidate2); err != nil {
		t.Fatalf("refreshed handoff: %v", err)
	}
	if coord.Generation() != 2 {
		t.Fatalf("generation = %d",
			coord.Generation())
	}
}

func TestValidateHealth(t *testing.T) {
	expected := Health{Protocol: ProtocolVersion,
		ConfigHash: "abc", StateSchema: StateSchemaVersion}
	good := Health{Version: "build-999", Protocol: ProtocolVersion,
		ConfigHash: "abc", StateSchema: StateSchemaVersion}
	if err := ValidateHealth(expected, good); err != nil {
		t.Fatalf("version change must pass: %v", err)
	}
	cases := []struct {
		mutate func(*Health)
		want   error
	}{
		{func(h *Health) { h.Version = "" }, ErrVersionMissing},
		{func(h *Health) { h.Protocol++ }, ErrProtocolMismatch},
		{func(h *Health) { h.StateSchema++ }, ErrStateSchemaMismatch},
		{func(h *Health) { h.ConfigHash = "other" }, ErrConfigHashMismatch},
	}
	for _, tc := range cases {
		h := good
		tc.mutate(&h)
		if err := ValidateHealth(expected, h); !errors.Is(err, tc.want) {
			t.Errorf("got %v want %v", err, tc.want)
		}
	}
}

func TestHandoffFlipsRoutingAndDrainsOld(t *testing.T) {
	hash := "cfg-hash"
	old := newFakeBrain("build-1", hash)
	old.block = make(chan struct{})
	old.entered = make(chan struct{})
	coord, sink := testCoordinator(t, old, hash)

	// in-flight request on the old brain
	inflight := make(chan error, 1)
	go func() {
		_, err := coord.Dispatch(context.Background(),
			Request{Cmd: "pause"})
		inflight <- err
	}()
	<-old.entered

	candidate := newFakeBrain("build-2", hash)
	handoff := make(chan error, 1)
	go func() { handoff <- coord.Handoff(context.Background(), candidate) }()

	// routing flips while old still drains: new work lands
	// on the new brain, handoff not yet complete.
	deadline := time.Now().Add(2 * time.Second)
	for coord.Generation() != 2 {
		if time.Now().After(deadline) {
			t.Fatal("routing never flipped")
		}
		time.Sleep(time.Millisecond)
	}
	resp, err := coord.Dispatch(context.Background(), Request{Cmd: "play"})
	if err != nil || resp.Payload["brain"] != "build-2" {
		t.Fatalf("post-flip dispatch: %v %v", resp, err)
	}
	select {
	case err := <-handoff:
		t.Fatalf("handoff finished before drain: %v", err)
	default:
	}

	close(old.block) // in-flight finishes on old brain
	if err := <-inflight; err != nil {
		t.Fatal(err)
	}
	if err := <-handoff; err != nil {
		t.Fatal(err)
	}
	handled, drained, stopped := old.state()
	if len(handled) != 1 || handled[0] != "pause" || !drained || !stopped {
		t.Fatalf("old brain: handled=%v drained=%v stopped=%v",
			handled, drained, stopped)
	}
	if got := coord.CurrentHealth(); got.Version != "build-2" ||
		got.Generation != 2 {
		t.Fatalf("current health: %+v", got)
	}
	// generation change is its own audit event
	found := false
	for _, e := range sink.Tail(10) {
		if e["event"] == "generation-change" &&
			e["from_generation"] == int64(1) &&
			e["to_generation"] == int64(2) {
			found = true
		}
	}
	if !found {
		t.Fatalf("no generation-change audit: %v", sink.Tail(10))
	}
}

func TestHandoffRefusedKeepsOldRouting(t *testing.T) {
	hash := "cfg-hash"
	for name, mutate := range map[string]func(*fakeBrain){
		"protocol":   func(f *fakeBrain) { f.health.Protocol++ },
		"schema":     func(f *fakeBrain) { f.health.StateSchema++ },
		"cfg-hash":   func(f *fakeBrain) { f.health.ConfigHash = "other" },
		"no-version": func(f *fakeBrain) { f.health.Version = "" },
		"health-err": func(f *fakeBrain) { f.healthErr = errors.New("boom") },
		"lag":        func(f *fakeBrain) { f.healthLag = time.Second },
	} {
		t.Run(name, func(t *testing.T) {
			old := newFakeBrain("build-1", hash)
			coord, sink := testCoordinator(t, old, hash)
			candidate := newFakeBrain("build-2", hash)
			mutate(candidate)
			err := coord.Handoff(context.Background(), candidate)
			if err == nil {
				t.Fatal("handoff must refuse")
			}
			if name == "lag" && !errors.Is(err, ErrHandshakeTimeout) {
				t.Fatalf("lag: %v", err)
			}
			if coord.Generation() != 1 {
				t.Fatal("generation moved on refused handoff")
			}
			if _, _, stopped := candidate.state(); !stopped {
				t.Fatal("refused candidate must be stopped/quarantined")
			}
			resp, derr := coord.Dispatch(context.Background(),
				Request{Cmd: "status"})
			if derr != nil || resp.Payload["brain"] != "build-1" {
				t.Fatalf("old brain must keep routing: %v %v", resp, derr)
			}
			refused := false
			for _, e := range sink.Tail(10) {
				if e["event"] == "handoff-refused" {
					refused = true
				}
			}
			if !refused {
				t.Fatal("refusal not audited")
			}
		})
	}
}

func TestHandoffDrainTimeoutNewRoutesOldNotYanked(t *testing.T) {
	hash := "cfg-hash"
	old := newFakeBrain("build-1", hash)
	old.block = make(chan struct{})
	old.entered = make(chan struct{})
	sink := NewFileAuditSink(filepath.Join(t.TempDir(), "audit.jsonl"), 500)
	coord, err := NewCoordinator(old, old.health, CoordinatorConfig{
		ExpectedConfigHash: hash, HandshakeTimeout: time.Second,
		DrainTimeout: 50 * time.Millisecond, Audit: sink})
	if err != nil {
		t.Fatal(err)
	}
	go func() {
		_, _ = coord.Dispatch(context.Background(), Request{Cmd: "pause"})
	}()
	<-old.entered
	candidate := newFakeBrain("build-2", hash)
	err = coord.Handoff(context.Background(), candidate)
	if !errors.Is(err, ErrDrainTimeout) {
		t.Fatalf("want drain timeout, got %v", err)
	}
	if coord.Generation() != 2 {
		t.Fatal("new brain must be routing after flip")
	}
	if _, _, stopped := old.state(); stopped {
		t.Fatal("old brain yanked on drain timeout")
	}
	close(old.block)
}

func TestReplaceViaSupervisor(t *testing.T) {
	hash := "cfg-hash"
	old := newFakeBrain("build-1", hash)
	coord, _ := testCoordinator(t, old, hash)
	if err := coord.Replace(context.Background(),
		fakeSupervisor{err: errors.New("spawn failed")}); err == nil {
		t.Fatal("spawn failure must surface")
	}
	if coord.Generation() != 1 {
		t.Fatal("spawn failure moved generation")
	}
	candidate := newFakeBrain("build-2", hash)
	if err := coord.Replace(context.Background(),
		fakeSupervisor{brain: candidate}); err != nil {
		t.Fatal(err)
	}
	if coord.Generation() != 2 {
		t.Fatal("supervisor replace did not hand off")
	}
}

func TestCardIntegrityAcrossSwap(t *testing.T) {
	t0 := time.Date(2026, 12, 16, 23, 0, 0, 0, time.UTC)
	store := NewMemoryCardStore()
	card := PendingCard{ID: "card-1", Kind: "approval",
		Cmd: "hub-reload", Origin: "mcp", Policy: "veto:120",
		Args: json.RawMessage(`{"action":"reload"}`),
		Hash: "pinned-hash", ParkedAt: t0,
		ExpiresAt: t0.Add(120 * time.Second)}
	if err := store.Park(card); err != nil {
		t.Fatal(err)
	}
	// idempotent re-park of the identical card
	if err := store.Park(card); err != nil {
		t.Fatal(err)
	}
	// a swap cannot extend expiry or re-pin the hash
	extended := card
	extended.ExpiresAt = t0.Add(time.Hour)
	if err := store.Park(extended); !errors.Is(err, ErrCardPinned) {
		t.Fatalf("extend: %v", err)
	}
	repinned := card
	repinned.Hash = "other-hash"
	if err := store.Park(repinned); !errors.Is(err, ErrCardPinned) {
		t.Fatalf("re-pin: %v", err)
	}
	// snapshot -> restore into a fresh store (the swap):
	// hash and expiry survive exactly, card still answerable.
	snap := store.Snapshot()
	raw, _ := json.Marshal(snap)
	var decoded CardSnapshot
	if err := json.Unmarshal(raw, &decoded); err != nil {
		t.Fatal(err)
	}
	restored := NewMemoryCardStore()
	if err := restored.Restore(decoded); err != nil {
		t.Fatal(err)
	}
	got, ok := restored.Get("card-1")
	if !ok || got.Hash != "pinned-hash" ||
		!got.ExpiresAt.Equal(card.ExpiresAt) {
		t.Fatalf("restored card: %+v ok=%v", got, ok)
	}
	// wrong hash refused; right hash resolves; second
	// answer finds a resolved card, and it cannot re-park.
	if _, err := restored.Resolve("card-1", "wrong",
		t0.Add(time.Minute)); !errors.Is(err, ErrCardHashMismatch) {
		t.Fatalf("wrong hash: %v", err)
	}
	if _, err := restored.Resolve("card-1", "pinned-hash",
		t0.Add(time.Minute)); err != nil {
		t.Fatal(err)
	}
	if _, err := restored.Resolve("card-1", "pinned-hash",
		t0.Add(time.Minute)); !errors.Is(err, ErrCardResolved) {
		t.Fatalf("second answer: %v", err)
	}
	if err := restored.Park(card); !errors.Is(err, ErrCardResolved) {
		t.Fatalf("resurrect: %v", err)
	}
	// tombstone survives snapshot/restore too
	again := NewMemoryCardStore()
	if err := again.Restore(restored.Snapshot()); err != nil {
		t.Fatal(err)
	}
	if err := again.Park(card); !errors.Is(err, ErrCardResolved) {
		t.Fatalf("resurrect after restore: %v", err)
	}
}

func TestCardExpiryPauseResume(t *testing.T) {
	t0 := time.Date(2026, 12, 16, 23, 0, 0, 0, time.UTC)
	store := NewMemoryCardStore()
	mk := func(id string, secs int) PendingCard {
		return PendingCard{ID: id, Kind: "approval", Hash: "h-" + id,
			ParkedAt: t0, ExpiresAt: t0.Add(time.Duration(secs) * time.Second)}
	}
	for _, c := range []PendingCard{mk("a", 60), mk("b", 60), mk("c", 3600)} {
		if err := store.Park(c); err != nil {
			t.Fatal(err)
		}
	}
	// expired answer refused
	if _, err := store.ValidateAnswer("a", "h-a",
		t0.Add(61*time.Second)); !errors.Is(err, ErrCardExpired) {
		t.Fatalf("expired answer: %v", err)
	}
	// pause b at +10s (50s remain), resume at +1000s:
	// deadline = resume + 50s, active time preserved.
	rem, err := store.Pause("b", t0.Add(10*time.Second))
	if err != nil || rem != 50*time.Second {
		t.Fatalf("pause: %v %v", rem, err)
	}
	if rem2, _ := store.Pause("b", t0.Add(20*time.Second)); rem2 != rem {
		t.Fatalf("pause not idempotent: %v", rem2)
	}
	// paused card does not expire and stays answerable
	if due := store.Expire(t0.Add(500 * time.Second)); len(due) != 1 ||
		due[0].ID != "a" {
		t.Fatalf("expire due: %v", due)
	}
	if _, err := store.ValidateAnswer("b", "h-b",
		t0.Add(500*time.Second)); err != nil {
		t.Fatalf("paused answer: %v", err)
	}
	exp, err := store.Resume("b", t0.Add(1000*time.Second))
	if err != nil || !exp.Equal(t0.Add(1050*time.Second)) {
		t.Fatalf("resume expiry: %v %v", exp, err)
	}
	if due := store.Expire(t0.Add(1051 * time.Second)); len(due) != 1 ||
		due[0].ID != "b" {
		t.Fatalf("expire after resume: %v", due)
	}
	if _, ok := store.Get("c"); !ok {
		t.Fatal("long card must survive")
	}
}

func TestCardSnapshotRestoreRefusals(t *testing.T) {
	t0 := time.Now()
	store := NewMemoryCardStore()
	good := PendingCard{ID: "x", Kind: "approval", Hash: "h",
		ParkedAt: t0, ExpiresAt: t0.Add(time.Minute)}
	if err := store.Park(good); err != nil {
		t.Fatal(err)
	}
	bad := store.Snapshot()
	bad.Schema++
	if err := store.Restore(bad); !errors.Is(err, ErrSnapshotSchema) {
		t.Fatalf("schema: %v", err)
	}
	dup := CardSnapshot{Schema: StateSchemaVersion,
		Cards: []PendingCard{good, good}}
	if err := store.Restore(dup); err == nil {
		t.Fatal("duplicate snapshot cards must refuse")
	}
	tomb := CardSnapshot{Schema: StateSchemaVersion,
		Cards: []PendingCard{good}, Resolved: []string{"x"}}
	if err := store.Restore(tomb); !errors.Is(err, ErrCardResolved) {
		t.Fatalf("tombstoned snapshot card: %v", err)
	}
	// refused restores leave the store untouched
	if got, ok := store.Get("x"); !ok || got.Hash != "h" {
		t.Fatalf("store mutated by refused restore: %+v", got)
	}
}

func TestAuditSinkAppendTailLoad(t *testing.T) {
	path := filepath.Join(t.TempDir(), "audit.jsonl")
	sink := NewFileAuditSink(path, 3)
	for i := 0; i < 5; i++ {
		if err := sink.Append(map[string]any{
			"event": "e", "n": i}); err != nil {
			t.Fatal(err)
		}
	}
	if tail := sink.Tail(10); len(tail) != 3 || tail[0]["n"] != 2 {
		t.Fatalf("tail cap: %v", tail)
	}
	b, err := os.ReadFile(path)
	if err != nil || strings.Count(string(b), "\n") != 5 {
		t.Fatalf("jsonl lines: %v %q", err, b)
	}
	fresh := NewFileAuditSink(path, 500)
	if err := fresh.LoadTail(2); err != nil {
		t.Fatal(err)
	}
	if tail := fresh.Tail(10); len(tail) != 2 ||
		tail[1]["n"] != float64(4) {
		t.Fatalf("load tail: %v", tail)
	}
	missing := NewFileAuditSink(filepath.Join(t.TempDir(), "nope.jsonl"), 10)
	if err := missing.LoadTail(10); err != nil {
		t.Fatalf("missing audit file must not error: %v", err)
	}
}

func TestListenerAndLockOwnership(t *testing.T) {
	owner, err := ListenTCP("127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	if owner.Addr() == nil || owner.Listener() == nil {
		t.Fatal("listener owner shape")
	}
	// second bind on the same addr is the duplicate signal
	if _, err := ListenTCP(owner.Addr().String()); err == nil {
		t.Fatal("duplicate bind must fail")
	}
	if err := owner.Close(); err != nil {
		t.Fatal(err)
	}

	path := filepath.Join(t.TempDir(), "laplaya-daemon.lock")
	lock := &FileLock{Path: path, Info: LockInfo{PID: 42,
		BootID: "boot-1", Exe: "laplaya.exe", Engine: "go",
		StartedAt: "2026-12-16T23:00:00.000Z"}}
	if err := lock.Write(); err != nil {
		t.Fatal(err)
	}
	b, _ := os.ReadFile(path)
	var decoded map[string]any
	if err := json.Unmarshal(b, &decoded); err != nil {
		t.Fatal(err)
	}
	// shape compatible with the existing daemon lock reader
	for _, k := range []string{"pid", "boot_id", "exe", "engine", "started_at"} {
		if _, ok := decoded[k]; !ok {
			t.Fatalf("lock missing %s: %s", k, b)
		}
	}
	// a successor's lock is not removed by the old boot
	successor := &FileLock{Path: path, Info: LockInfo{PID: 43,
		BootID: "boot-2", Engine: "go"}}
	if err := successor.Write(); err != nil {
		t.Fatal(err)
	}
	if err := lock.RemoveIfOwned(); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(path); err != nil {
		t.Fatal("successor lock removed by old boot")
	}
	if err := successor.RemoveIfOwned(); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(path); !os.IsNotExist(err) {
		t.Fatal("own lock not removed")
	}
}
