package holder

// Process-split tests run real child processes: the test
// binary re-execs itself as a fake brain (TestMain
// helper-process pattern), so spawn, port file, wire
// health/handle/drain, and kill are all exercised for
// real. Windows-compatible: no signals, exit is via
// os.Exit in the fake and Process.Kill in Stop.

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"strconv"
	"testing"
	"time"
)

func TestMain(m *testing.M) {
	if os.Getenv("HOLDER_FAKE_BRAIN") == "1" {
		os.Exit(runFakeBrainProcess())
	}
	os.Exit(m.Run())
}

// runFakeBrainProcess is the fake brain: listen on an
// ephemeral loopback port, announce {port,pid} in
// HOLDER_FAKE_PORTFILE, serve one JSON line per conn.
// __holder-health answers the handshake (version /
// protocol / config_hash from env), __holder-drain
// replies ok then exits 0 (unless HOLDER_FAKE_IGNORE_
// DRAIN=1, for the never-yank test), anything else
// echoes.
func runFakeBrainProcess() int {
	portFile := os.Getenv("HOLDER_FAKE_PORTFILE")
	if portFile == "" {
		fmt.Fprintln(os.Stderr, "fake brain: no HOLDER_FAKE_PORTFILE")
		return 2
	}
	version := os.Getenv("HOLDER_FAKE_VERSION")
	if version == "" {
		version = "fake-1"
	}
	protocol := 1
	if v := os.Getenv("HOLDER_FAKE_PROTOCOL"); v != "" {
		if n, err := strconv.Atoi(v); err == nil {
			protocol = n
		}
	}
	hash := os.Getenv("HOLDER_FAKE_HASH")
	if hash == "" {
		hash = "h"
	}
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		fmt.Fprintln(os.Stderr, "fake brain: listen:", err)
		return 2
	}
	ann, _ := json.Marshal(map[string]any{
		"port": ln.Addr().(*net.TCPAddr).Port,
		"pid":  os.Getpid(),
	})
	if err := os.WriteFile(portFile, ann, 0o644); err != nil {
		fmt.Fprintln(os.Stderr, "fake brain: port file:", err)
		return 2
	}
	for {
		conn, err := ln.Accept()
		if err != nil {
			return 0
		}
		go func(conn net.Conn) {
			defer conn.Close()
			line, err := bufio.NewReader(conn).ReadBytes('\n')
			if err != nil && len(line) == 0 {
				return
			}
			var req Request
			if err := json.Unmarshal(line, &req); err != nil {
				return
			}
			var resp map[string]any
			drain := false
			switch req.Cmd {
			case "__holder-health":
				resp = map[string]any{"ok": true, "version": version,
					"protocol": protocol, "config_hash": hash,
					"state_schema": 1}
			case "__holder-drain":
				resp = map[string]any{"ok": true}
				drain = os.Getenv("HOLDER_FAKE_IGNORE_DRAIN") != "1"
			default:
				resp = map[string]any{"ok": true, "echo": req.Cmd,
					"version": version, "id": req.ID, "origin": req.Origin}
			}
			out, _ := json.Marshal(resp)
			_, _ = conn.Write(append(out, '\n'))
			if drain {
				_ = conn.Close()
				os.Exit(0)
			}
		}(conn)
	}
}

// fakeProcessSpec points a ProcessSpec at this test
// binary as a fake brain of the given version. Each call
// gets its own port file.
func fakeProcessSpec(t *testing.T, version string, extraEnv ...string) ProcessSpec {
	t.Helper()
	portFile := filepath.Join(t.TempDir(), "brain-port.json")
	env := []string{
		"HOLDER_FAKE_BRAIN=1",
		"HOLDER_FAKE_PORTFILE=" + portFile,
		"HOLDER_FAKE_VERSION=" + version,
		"HOLDER_FAKE_HASH=h",
	}
	env = append(env, extraEnv...)
	return ProcessSpec{
		Exe: os.Args[0],
		// If the env gate ever failed, run no tests and
		// exit instead of recursing into the suite.
		Args:         []string{"-test.run=^$"},
		Env:          env,
		PortFile:     portFile,
		ReadyTimeout: 10 * time.Second,
	}
}

func spawnFake(t *testing.T, version string, extraEnv ...string) *ProcessBrain {
	t.Helper()
	pb, err := SpawnProcessBrain(context.Background(),
		fakeProcessSpec(t, version, extraEnv...))
	if err != nil {
		t.Fatalf("spawn fake %s: %v", version, err)
	}
	t.Cleanup(func() { _ = pb.Stop() })
	return pb
}

// processCoordinator builds a Coordinator routing to pb,
// health-gated on the fake's config hash "h".
func processCoordinator(t *testing.T, pb *ProcessBrain) *Coordinator {
	t.Helper()
	health, err := pb.Health(context.Background())
	if err != nil {
		t.Fatalf("initial health: %v", err)
	}
	coord, err := NewCoordinator(pb, health, CoordinatorConfig{
		ExpectedConfigHash: "h",
		HandshakeTimeout:   2 * time.Second,
		DrainTimeout:       5 * time.Second,
	})
	if err != nil {
		t.Fatalf("coordinator: %v", err)
	}
	return coord
}

func dispatchEcho(t *testing.T, coord *Coordinator) map[string]any {
	t.Helper()
	resp, err := coord.Dispatch(context.Background(),
		Request{Cmd: "echo", Origin: "test"})
	if err != nil {
		t.Fatalf("dispatch: %v", err)
	}
	return resp.Payload
}

// assertExited fails unless pb's process is reaped
// within the bound.
func assertExited(t *testing.T, pb *ProcessBrain, what string) {
	t.Helper()
	select {
	case <-pb.done:
	case <-time.After(2 * time.Second):
		t.Fatalf("%s: pid %d still running", what, pb.PID())
	}
}

func TestProcessBrainSpawnHealthHandleDrain(t *testing.T) {
	pb := spawnFake(t, "fake-1")
	if pb.PID() <= 0 || pb.Port() <= 0 {
		t.Fatalf("pid/port not stored: pid %d port %d", pb.PID(), pb.Port())
	}

	health, err := pb.Health(context.Background())
	if err != nil {
		t.Fatalf("health: %v", err)
	}
	want := Health{Version: "fake-1", Protocol: 1, ConfigHash: "h", StateSchema: 1}
	if health != want {
		t.Fatalf("health = %+v, want %+v", health, want)
	}

	resp, err := pb.Handle(context.Background(), Request{
		Cmd: "ping", Args: json.RawMessage(`{"n":1}`),
		Origin: "test", ID: "req-1"})
	if err != nil {
		t.Fatalf("handle: %v", err)
	}
	if resp.Payload["ok"] != true || resp.Payload["echo"] != "ping" ||
		resp.Payload["version"] != "fake-1" || resp.Payload["id"] != "req-1" ||
		resp.Payload["origin"] != "test" {
		t.Fatalf("handle payload = %v", resp.Payload)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	if err := pb.Drain(ctx); err != nil {
		t.Fatalf("drain: %v", err)
	}
	assertExited(t, pb, "after drain")
	if pb.waitErr != nil {
		t.Fatalf("drained brain exit = %v, want clean", pb.waitErr)
	}
	// Stop after a clean drain is a no-op, twice over.
	if err := pb.Stop(); err != nil {
		t.Fatalf("stop after drain: %v", err)
	}
	if err := pb.Stop(); err != nil {
		t.Fatalf("second stop: %v", err)
	}
}

func TestProcessHandoffFlipsRouting(t *testing.T) {
	old := spawnFake(t, "fake-1")
	coord := processCoordinator(t, old)
	if got := dispatchEcho(t, coord)["version"]; got != "fake-1" {
		t.Fatalf("pre-handoff version = %v, want fake-1", got)
	}

	sup := &recordingSupervisor{
		inner: ProcessSupervisor{Spec: fakeProcessSpec(t, "fake-2")}}
	if err := coord.Replace(context.Background(), sup); err != nil {
		t.Fatalf("replace: %v", err)
	}
	candidate := sup.lastProcess(t)
	t.Cleanup(func() { _ = candidate.Stop() })

	if got := dispatchEcho(t, coord)["version"]; got != "fake-2" {
		t.Fatalf("post-handoff version = %v, want fake-2", got)
	}
	if coord.Generation() != 2 {
		t.Fatalf("generation = %d, want 2", coord.Generation())
	}
	assertExited(t, old, "old generation after handoff")
}

func TestProcessHandoffRefusedProtocolCandidateStopped(t *testing.T) {
	old := spawnFake(t, "fake-1")
	coord := processCoordinator(t, old)

	sup := &recordingSupervisor{inner: ProcessSupervisor{
		Spec: fakeProcessSpec(t, "fake-2", "HOLDER_FAKE_PROTOCOL=99")}}
	err := coord.Replace(context.Background(), sup)
	if !errors.Is(err, ErrProtocolMismatch) {
		t.Fatalf("replace err = %v, want protocol mismatch", err)
	}
	candidate := sup.lastProcess(t)
	t.Cleanup(func() { _ = candidate.Stop() })
	assertExited(t, candidate, "refused candidate")

	if got := dispatchEcho(t, coord)["version"]; got != "fake-1" {
		t.Fatalf("version after refusal = %v, want fake-1 still routing", got)
	}
	if coord.Generation() != 1 {
		t.Fatalf("generation = %d, want 1", coord.Generation())
	}
}

func TestProcessDrainTimeoutDoesNotYank(t *testing.T) {
	pb := spawnFake(t, "fake-1", "HOLDER_FAKE_IGNORE_DRAIN=1")
	ctx, cancel := context.WithTimeout(context.Background(), 300*time.Millisecond)
	defer cancel()
	if err := pb.Drain(ctx); err == nil {
		t.Fatal("drain of drain-ignoring brain: want timeout error")
	}
	select {
	case <-pb.done:
		t.Fatal("drain timeout killed the brain (never-yank violated)")
	default:
	}
	// Still routing after the refused drain; Stop is the
	// explicit kill and is idempotent.
	if _, err := pb.Handle(context.Background(), Request{Cmd: "echo"}); err != nil {
		t.Fatalf("handle after drain timeout: %v", err)
	}
	if err := pb.Stop(); err != nil {
		t.Fatalf("stop: %v", err)
	}
	assertExited(t, pb, "after stop")
	if err := pb.Stop(); err != nil {
		t.Fatalf("second stop: %v", err)
	}
}

func TestSpawnProcessBrainFailsFastOnExit(t *testing.T) {
	spec := fakeProcessSpec(t, "fake-1")
	// No port file env: the fake exits 2 immediately.
	spec.Env = []string{"HOLDER_FAKE_BRAIN=1"}
	spec.ReadyTimeout = 10 * time.Second
	start := time.Now()
	_, err := SpawnProcessBrain(context.Background(), spec)
	if err == nil {
		t.Fatal("spawn of immediately-exiting brain: want error")
	}
	if elapsed := time.Since(start); elapsed > 3*time.Second {
		t.Fatalf("spawn took %s, want fail-fast on exit", elapsed)
	}
}

func TestServeForwardForwardsAndIntercept(t *testing.T) {
	pb := spawnFake(t, "fake-1")
	coord := processCoordinator(t, pb)
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	intercept := func(req Request) (Response, bool) {
		if req.Cmd == "holder-owned" {
			return Response{Payload: map[string]any{
				"ok": true, "intercepted": true}}, true
		}
		return Response{}, false
	}
	served := make(chan struct{})
	go func() {
		defer close(served)
		ServeForward(ln, coord, intercept)
	}()

	// Forwarded to the brain.
	got := forwardLine(t, ln.Addr().String(), `{"cmd":"echo","origin":"test"}`)
	if got["ok"] != true || got["echo"] != "echo" || got["version"] != "fake-1" {
		t.Fatalf("forwarded response = %v", got)
	}
	// Intercepted by the holder, never reaches the brain
	// (the fake would have echoed it with a version).
	got = forwardLine(t, ln.Addr().String(), `{"cmd":"holder-owned"}`)
	if got["ok"] != true || got["intercepted"] != true || got["version"] != nil {
		t.Fatalf("intercepted response = %v", got)
	}
	// Bad request gets the fixed refusal, listener lives.
	got = forwardLine(t, ln.Addr().String(), `not json`)
	if got["ok"] != false || got["error"] != "bad request" {
		t.Fatalf("bad-request response = %v", got)
	}
	got = forwardLine(t, ln.Addr().String(), `{"cmd":"echo"}`)
	if got["version"] != "fake-1" {
		t.Fatalf("after bad request, forwarded = %v", got)
	}

	if err := ln.Close(); err != nil {
		t.Fatal(err)
	}
	select {
	case <-served:
	case <-time.After(2 * time.Second):
		t.Fatal("ServeForward did not return on listener close")
	}
}

func forwardLine(t *testing.T, addr, line string) map[string]any {
	t.Helper()
	conn, err := net.DialTimeout("tcp", addr, 2*time.Second)
	if err != nil {
		t.Fatalf("dial forward: %v", err)
	}
	defer conn.Close()
	_ = conn.SetDeadline(time.Now().Add(5 * time.Second))
	if _, err := conn.Write([]byte(line + "\n")); err != nil {
		t.Fatalf("write forward: %v", err)
	}
	resp, err := bufio.NewReader(conn).ReadBytes('\n')
	if err != nil {
		t.Fatalf("read forward: %v", err)
	}
	var payload map[string]any
	if err := json.Unmarshal(resp, &payload); err != nil {
		t.Fatalf("forward response %q: %v", resp, err)
	}
	return payload
}

// recordingSupervisor wraps a Supervisor and keeps the
// last spawned brain so tests can assert on the actual
// process (stopped, drained) behind the Brain interface.
type recordingSupervisor struct {
	inner Supervisor
	last  Brain
}

func (s *recordingSupervisor) Spawn(ctx context.Context) (Brain, error) {
	brain, err := s.inner.Spawn(ctx)
	if err == nil {
		s.last = brain
	}
	return brain, err
}

func (s *recordingSupervisor) lastProcess(t *testing.T) *ProcessBrain {
	t.Helper()
	pb, ok := s.last.(*ProcessBrain)
	if !ok {
		t.Fatalf("last spawned brain = %T, want *ProcessBrain", s.last)
	}
	return pb
}
