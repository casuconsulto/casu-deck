package holder

// Process split (docs/hot-swap.md tier 3, slice 3): the
// brain as a child process. The holder spawns a staged
// brain binary beside the live one, the brain announces
// its local-protocol port through a port file, and the
// holder forwards wire requests to it one JSON line at a
// time. Health-gating, routing flips, and the drain /
// never-yank rules stay in the Coordinator; this file is
// only spawn + wire + forward.

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"time"
)

// Wire bounds for holder<->brain lines. A brain response
// may carry a rendered dialogue payload, so it gets the
// larger cap; a forwarded client request does not.
const (
	maxBrainLine   = 64 << 20
	maxRequestLine = 16 << 20
)

// ProcessSpec describes one brain generation as a child
// process. PortFile is where the brain announces
// {"port":int,"pid":int} once its local-protocol listener
// is up; it is removed before spawn so a stale file from
// a previous generation is never read as this one's.
// Env is appended to os.Environ (later entries win).
// ReadyTimeout bounds the wait for PortFile (default 15s).
// Logf, when set, receives holder lifecycle lines and the
// child's stdout/stderr, one line per call; calls are
// serialized. When nil, child output goes to the null
// device.
type ProcessSpec struct {
	Exe          string
	Args         []string
	Env          []string
	Dir          string
	PortFile     string
	ReadyTimeout time.Duration
	Logf         func(string)
}

// ProcessBrain is a Brain running as a child process,
// reached over 127.0.0.1:<port> with one JSON line per
// request/response. Safe for concurrent Handle; the
// Coordinator counts in-flight requests per generation.
type ProcessBrain struct {
	spec ProcessSpec
	cmd  *exec.Cmd
	port int
	pid  int

	done    chan struct{} // closed once cmd.Wait returns
	waitErr error         // written before done closes

	logMu sync.Mutex
	out   *lineWriter // nil when Logf is nil

	stopOnce sync.Once
	stopErr  error
}

var _ Brain = (*ProcessBrain)(nil)
var _ Supervisor = ProcessSupervisor{}

// SpawnProcessBrain starts spec.Exe and waits for it to
// announce its port via spec.PortFile. ctx bounds only
// the ready wait -- it is usually request-scoped, so it
// must never kill a brain that already came up. On any
// failure (exit before ready, timeout, ctx done) the
// child is killed and reaped before returning.
func SpawnProcessBrain(ctx context.Context, spec ProcessSpec) (*ProcessBrain, error) {
	if strings.TrimSpace(spec.Exe) == "" {
		return nil, errors.New("holder: process brain spec has no exe")
	}
	if strings.TrimSpace(spec.PortFile) == "" {
		return nil, errors.New("holder: process brain spec has no port file")
	}
	ready := spec.ReadyTimeout
	if ready <= 0 {
		ready = 15 * time.Second
	}
	if dir := filepath.Dir(spec.PortFile); dir != "." && dir != "" {
		if err := os.MkdirAll(dir, 0o755); err != nil {
			return nil, fmt.Errorf("holder: brain port file dir: %w", err)
		}
	}
	// A leftover port file names a previous generation's
	// port; reading it would health-gate the wrong brain.
	if err := os.Remove(spec.PortFile); err != nil && !errors.Is(err, os.ErrNotExist) {
		return nil, fmt.Errorf("holder: remove stale brain port file: %w", err)
	}

	pb := &ProcessBrain{spec: spec, done: make(chan struct{})}
	// Deliberately not exec.CommandContext: see ctx note
	// above. Lifetime is Drain/Stop, owned by the holder.
	cmd := exec.Command(spec.Exe, spec.Args...)
	cmd.Dir = spec.Dir
	env := make([]string, 0, len(os.Environ())+len(spec.Env))
	env = append(env, os.Environ()...)
	env = append(env, spec.Env...)
	cmd.Env = env
	// headless brain: never a terminal window, even
	// though the brain exe is console-subsystem and
	// this holder has no console to inherit
	// (process_windows.go).
	hideBrainCmd(cmd)
	if spec.Logf != nil {
		pb.out = &lineWriter{emit: pb.log}
		cmd.Stdout = pb.out
		cmd.Stderr = pb.out
		// Bound Wait's pipe-copy wait if a grandchild
		// inherits the child's stdout and holds it open.
		cmd.WaitDelay = 2 * time.Second
	}
	pb.cmd = cmd
	if err := cmd.Start(); err != nil {
		return nil, fmt.Errorf("holder: spawn brain %s: %w", spec.Exe, err)
	}
	pb.pid = cmd.Process.Pid
	childPID := pb.pid // captured: pb.pid may be overwritten from the port file
	go func() {
		pb.waitErr = cmd.Wait()
		if pb.out != nil {
			pb.out.flush()
		}
		close(pb.done)
		pb.log(fmt.Sprintf("holder: brain pid %d exited: %v", childPID, pb.waitErr))
	}()
	pb.log(fmt.Sprintf("holder: brain spawned pid %d exe %s, waiting for %s",
		pb.pid, spec.Exe, spec.PortFile))

	deadline := time.NewTimer(ready)
	defer deadline.Stop()
	poll := time.NewTicker(25 * time.Millisecond)
	defer poll.Stop()
	for {
		// Fail fast on exit, checked before the port
		// file: a brain that wrote the file and then
		// crashed is not ready.
		select {
		case <-pb.done:
			return nil, fmt.Errorf(
				"holder: brain pid %d exited before ready: %v", pb.pid, pb.waitErr)
		default:
		}
		if port, pid, ok := readPortFile(spec.PortFile); ok {
			pb.port = port
			if pid > 0 {
				pb.pid = pid
			}
			pb.log(fmt.Sprintf("holder: brain pid %d ready on 127.0.0.1:%d",
				pb.pid, pb.port))
			return pb, nil
		}
		select {
		case <-pb.done:
			return nil, fmt.Errorf(
				"holder: brain pid %d exited before ready: %v", pb.pid, pb.waitErr)
		case <-ctx.Done():
			_ = pb.Stop()
			return nil, fmt.Errorf("holder: brain spawn wait: %w", ctx.Err())
		case <-deadline.C:
			_ = pb.Stop()
			return nil, fmt.Errorf(
				"holder: brain pid %d not ready after %s (no valid %s)",
				pb.pid, ready, spec.PortFile)
		case <-poll.C:
		}
	}
}

// readPortFile parses the brain's announcement. Anything
// unreadable, partial, or out of range is "not ready
// yet", never a spawn failure: the writer may be
// mid-write, and the ready timeout is the bound.
func readPortFile(path string) (port, pid int, ok bool) {
	b, err := os.ReadFile(path)
	if err != nil {
		return 0, 0, false
	}
	var ann struct {
		Port int `json:"port"`
		PID  int `json:"pid"`
	}
	if err := json.Unmarshal(b, &ann); err != nil {
		return 0, 0, false
	}
	if ann.Port < 1 || ann.Port > 65535 {
		return 0, 0, false
	}
	return ann.Port, ann.PID, true
}

// PID is the pid the brain announced (the child's pid
// unless the port file said otherwise).
func (b *ProcessBrain) PID() int { return b.pid }

// Port is the brain's local-protocol port on 127.0.0.1.
func (b *ProcessBrain) Port() int { return b.port }

func (b *ProcessBrain) log(line string) {
	if b.spec.Logf == nil {
		return
	}
	b.logMu.Lock()
	defer b.logMu.Unlock()
	b.spec.Logf(line)
}

// Health asks the brain for its handshake over the wire.
// An explicit ok:false is an error; field validation
// (protocol, config hash, state schema) is the
// Coordinator's gate, not this method's.
func (b *ProcessBrain) Health(ctx context.Context) (Health, error) {
	payload, err := b.roundtrip(ctx, Request{Cmd: "__holder-health", Origin: "local"})
	if err != nil {
		return Health{}, err
	}
	if ok, present := payload["ok"].(bool); present && !ok {
		return Health{}, fmt.Errorf("holder: brain health refused: %v", payload["error"])
	}
	// Re-marshal through the map so the wire shape and
	// the Health shape stay one definition.
	raw, err := json.Marshal(payload)
	if err != nil {
		return Health{}, err
	}
	var h Health
	if err := json.Unmarshal(raw, &h); err != nil {
		return Health{}, fmt.Errorf("holder: brain health parse: %w", err)
	}
	return h, nil
}

// Handle forwards one wire request and returns the
// brain's payload verbatim, ok:false included -- a
// brain-level refusal is a response, not a transport
// error.
func (b *ProcessBrain) Handle(ctx context.Context, req Request) (Response, error) {
	payload, err := b.roundtrip(ctx, req)
	if err != nil {
		return Response{}, err
	}
	return Response{Payload: payload}, nil
}

// Drain tells the brain to finish in-flight work and
// exit, then waits for the exit bounded by ctx. It
// never kills: on timeout the old brain is left running
// (the Coordinator's never-yank rule) and the caller
// decides when to retry or Stop. An already-exited brain
// is drained by definition.
func (b *ProcessBrain) Drain(ctx context.Context) error {
	select {
	case <-b.done:
		return nil
	default:
	}
	if _, err := b.roundtrip(ctx, Request{Cmd: "__holder-drain", Origin: "local"}); err != nil {
		// The reply may simply have lost the race with
		// the exit it asked for; the wait below is the
		// real verdict either way.
		b.log(fmt.Sprintf("holder: brain pid %d drain send: %v", b.pid, err))
	}
	select {
	case <-b.done:
		return nil
	case <-ctx.Done():
		select {
		case <-b.done:
			return nil
		default:
		}
		return fmt.Errorf("holder: brain pid %d drain wait: %w", b.pid, ctx.Err())
	}
}

// Stop kills the child if it is still running and waits
// for it to be reaped. Idempotent; an already-exited
// brain (clean drain or crash) is not an error.
func (b *ProcessBrain) Stop() error {
	b.stopOnce.Do(func() {
		select {
		case <-b.done:
			return
		default:
		}
		if err := b.cmd.Process.Kill(); err != nil {
			// Lost the race with a natural exit is
			// fine; anything else surfaces if the
			// process is still there after the wait.
			b.log(fmt.Sprintf("holder: brain pid %d kill: %v", b.pid, err))
		}
		select {
		case <-b.done:
		case <-time.After(10 * time.Second):
			b.stopErr = fmt.Errorf(
				"holder: brain pid %d did not exit after kill", b.pid)
		}
	})
	return b.stopErr
}

// roundtrip sends one JSON line and reads one JSON line
// back. Dial is bounded at 2s; the connection deadline
// is ctx's, or 10s when ctx has none. ctx cancellation
// without a deadline still interrupts the read.
func (b *ProcessBrain) roundtrip(ctx context.Context, req Request) (map[string]any, error) {
	if b.port < 1 {
		return nil, errors.New("holder: brain has no port (not spawned?)")
	}
	line, err := json.Marshal(req)
	if err != nil {
		return nil, fmt.Errorf("holder: marshal brain request: %w", err)
	}
	dialer := net.Dialer{Timeout: 2 * time.Second}
	conn, err := dialer.DialContext(ctx, "tcp",
		net.JoinHostPort("127.0.0.1", strconv.Itoa(b.port)))
	if err != nil {
		return nil, fmt.Errorf("holder: dial brain pid %d port %d: %w", b.pid, b.port, err)
	}
	defer conn.Close()
	if dl, ok := ctx.Deadline(); ok {
		_ = conn.SetDeadline(dl)
	} else {
		_ = conn.SetDeadline(time.Now().Add(10 * time.Second))
	}
	stopWatch := make(chan struct{})
	defer close(stopWatch)
	go func() {
		select {
		case <-ctx.Done():
			_ = conn.Close()
		case <-stopWatch:
		}
	}()
	if _, err := conn.Write(append(line, '\n')); err != nil {
		return nil, fmt.Errorf("holder: write brain request: %w", err)
	}
	respLine, err := readLine(bufio.NewReader(conn), maxBrainLine)
	if err != nil {
		return nil, fmt.Errorf("holder: read brain response: %w", err)
	}
	var payload map[string]any
	if err := json.Unmarshal(respLine, &payload); err != nil {
		return nil, fmt.Errorf("holder: brain response is not a JSON object: %w", err)
	}
	if payload == nil {
		return nil, errors.New("holder: brain response is null, not an object")
	}
	return payload, nil
}

// readLine reads one '\n'-terminated line (returned
// without the terminator), tolerating a final line that
// ends at EOF. Lines over max are an error, not a
// truncation.
func readLine(r *bufio.Reader, max int) ([]byte, error) {
	var buf []byte
	for {
		chunk, err := r.ReadSlice('\n')
		buf = append(buf, chunk...)
		if len(buf) > max {
			return nil, fmt.Errorf("line exceeds %d bytes", max)
		}
		switch {
		case err == nil:
			return []byte(strings.TrimRight(string(buf), "\r\n")), nil
		case errors.Is(err, bufio.ErrBufferFull):
			continue
		case errors.Is(err, io.EOF) && len(strings.TrimSpace(string(buf))) > 0:
			return []byte(strings.TrimRight(string(buf), "\r\n")), nil
		default:
			return nil, err
		}
	}
}

// lineWriter adapts child stdout/stderr to Logf, one
// call per line. exec's copying goroutine writes; flush
// runs after Wait returns, when no writer remains.
type lineWriter struct {
	emit func(string)
	mu   sync.Mutex
	rest []byte
}

func (w *lineWriter) Write(p []byte) (int, error) {
	w.mu.Lock()
	defer w.mu.Unlock()
	w.rest = append(w.rest, p...)
	for {
		i := strings.IndexByte(string(w.rest), '\n')
		if i < 0 {
			break
		}
		w.emit(strings.TrimRight(string(w.rest[:i]), "\r"))
		w.rest = w.rest[i+1:]
	}
	return len(p), nil
}

func (w *lineWriter) flush() {
	w.mu.Lock()
	defer w.mu.Unlock()
	if len(w.rest) > 0 {
		w.emit(strings.TrimRight(string(w.rest), "\r"))
		w.rest = nil
	}
}

// ProcessSupervisor spawns candidate brains from one
// spec -- the staged binary beside the live one. Spawns
// are sequential by Coordinator design (handoffs
// serialize), so reusing Spec.PortFile across generations
// is safe; concurrent spawns need distinct port files.
type ProcessSupervisor struct {
	Spec ProcessSpec
}

// Spawn starts a candidate brain; health-gating it is
// the Coordinator's job.
func (s ProcessSupervisor) Spawn(ctx context.Context) (Brain, error) {
	return SpawnProcessBrain(ctx, s.Spec)
}

// ServeForward is the holder's side of the local
// protocol listener: accept, read one JSON line per
// connection (5s read deadline), answer one JSON line.
// intercept, when non-nil, gets first claim on a request
// (holder-owned commands: cards, diagnostics); handled
// requests never reach the brain. Everything else routes
// through coord.Dispatch, so a brain swap mid-serve is
// invisible to clients beyond at most a slow request.
// Returns when the listener is closed.
func ServeForward(ln net.Listener, coord *Coordinator, intercept func(Request) (Response, bool)) {
	for {
		conn, err := ln.Accept()
		if err != nil {
			if errors.Is(err, net.ErrClosed) {
				return
			}
			// Transient accept failure (fd pressure):
			// brief pause instead of a busy loop, keep
			// serving -- dropping the listener is the
			// one thing the holder must not do.
			time.Sleep(25 * time.Millisecond)
			continue
		}
		go serveForwardConn(conn, coord, intercept)
	}
}

func serveForwardConn(conn net.Conn, coord *Coordinator, intercept func(Request) (Response, bool)) {
	defer conn.Close()
	_ = conn.SetReadDeadline(time.Now().Add(5 * time.Second))
	line, err := readLine(bufio.NewReader(conn), maxRequestLine)
	if err != nil {
		writePayload(conn, map[string]any{"ok": false, "error": "bad request"})
		return
	}
	var req Request
	if err := json.Unmarshal(line, &req); err != nil || strings.TrimSpace(req.Cmd) == "" {
		writePayload(conn, map[string]any{"ok": false, "error": "bad request"})
		return
	}
	// Read bound served its purpose; dispatch gets the
	// brain wire's own deadline (10s default), not the
	// remainder of the client's 5s.
	_ = conn.SetReadDeadline(time.Time{})

	var resp Response
	var handled bool
	if intercept != nil {
		resp, handled = intercept(req)
	}
	if !handled {
		if coord == nil {
			writePayload(conn, map[string]any{
				"ok": false, "error": "holder: no coordinator"})
			return
		}
		var derr error
		resp, derr = coord.Dispatch(context.Background(), req)
		if derr != nil {
			writePayload(conn, map[string]any{
				"ok": false, "error": derr.Error()})
			return
		}
	}
	payload := resp.Payload
	if payload == nil {
		payload = map[string]any{"ok": true}
	}
	writePayload(conn, payload)
}

func writePayload(conn net.Conn, payload map[string]any) {
	line, err := json.Marshal(payload)
	if err != nil {
		line = []byte(`{"ok":false,"error":"holder: unmarshalable response"}`)
	}
	_ = conn.SetWriteDeadline(time.Now().Add(10 * time.Second))
	_, _ = conn.Write(append(line, '\n'))
}
