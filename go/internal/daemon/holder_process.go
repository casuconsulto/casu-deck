package daemon

// Holder process runner (docs/hot-swap.md slice 3, behind
// [hub] holder_enabled + holder_process_split, both
// default off): this process is the holder. It owns the
// control-port listener and the single-writer lock for
// its whole life, spawns the brain as a child process
// (same binary, LAPLAYA_BRAIN_CHILD=1, ephemeral port
// published via port file), health-gates it through the
// coordinator, and forwards wire requests to the current
// brain generation. __holder-reload (local only) spawns a
// candidate brain -- staged exe from args.brain_path, else
// [hub] holder_brain_path, else own exe -- and hands off:
// health gate, routing flip, old brain drain. Any failure
// leaves the old brain routing and answers
// fallback:"restart"; the ordinary restart path is never
// removed, only skipped when the handoff proves itself.
//
// Failure shapes at boot: bind failure = duplicate spawn
// (another daemon holds the port), no inline fallback --
// that would just duplicate again. Brain spawn/health
// failure before serving releases listener+lock and
// returns an error so Run falls through to the inline
// daemon. Once serving, exit is final: drain+stop the
// brain, remove the lock, return the code.

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"os/signal"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/holder"
)

// migrateDaemonExePath follows the daemon exe rename
// (laplaya.exe -> casu-daemon.exe, oz dec 26 2026) for
// configured/staged brain paths: a legacy-named path
// whose file is gone resolves to casu-daemon.exe beside
// it when present. anything else passes through.
func migrateDaemonExePath(exe string) string {
	if !strings.EqualFold(filepath.Base(exe), "laplaya.exe") {
		return exe
	}
	if _, err := os.Stat(exe); err == nil {
		return exe
	}
	sibling := filepath.Join(filepath.Dir(exe),
		"casu-daemon.exe")
	if _, err := os.Stat(sibling); err == nil {
		return sibling
	}
	return exe
}

// errHolderNoFallback marks holder exits Run must not
// paper over with an inline daemon: duplicate spawn, or
// any exit after serving began.
var errHolderNoFallback = errors.New("holder: no inline fallback")

// brainSupervisor is the daemon-side holder.Supervisor:
// every Spawn builds a fresh ProcessSpec -- unique port
// file, generation env naming the generation the
// candidate will become -- so generations never collide
// on a stale port file or inherit a predecessor's.
type brainSupervisor struct {
	cfg *config.Config
	exe string // staged/config/own exe for this spawn
	// coord, once set, names the current generation; the
	// candidate is current+1. Nil for the initial spawn
	// (generation 1). A refused candidate does not consume
	// the number: the next candidate is still current+1.
	coord   *holder.Coordinator
	counter atomic.Int64
	mu      sync.Mutex
	last    holder.Brain // most recent spawn (current after a successful Replace)
}

func (s *brainSupervisor) generation() int64 {
	if s.coord != nil {
		return s.coord.Generation() + 1
	}
	return 1
}

func (s *brainSupervisor) Spawn(ctx context.Context) (holder.Brain, error) {
	cfg := s.cfg
	n := s.counter.Add(1)
	portFile := filepath.Join(cfg.CacheDir, fmt.Sprintf(
		"brain-%d-%d-%d.port.json",
		os.Getpid(), time.Now().UnixNano(), n))
	// Env appends to os.Environ, later entries win.
	// LAPLAYA_DIR binds a staged exe in another directory
	// to this install's ini, which is what makes the
	// config-hash gate meaningful.
	env := []string{
		"LAPLAYA_BRAIN_CHILD=1",
		"LAPLAYA_BRAIN_PORT_FILE=" + portFile,
		fmt.Sprintf("LAPLAYA_HOLDER_GENERATION=%d",
			s.generation()),
		"LAPLAYA_DIR=" + cfg.Dir,
	}
	// brain boot (library cache, restore) precedes its
	// main loop answering health; the handshake timeout
	// alone is too tight a spawn-ready bound on a slow
	// disk, so floor it.
	ready := time.Duration(
		cfg.HolderHandshakeTimeoutEffective()) * time.Second
	if ready < 15*time.Second {
		ready = 15 * time.Second
	}
	spec := holder.ProcessSpec{
		Exe: s.exe, Args: []string{"daemon"}, Env: env,
		Dir: cfg.Dir, PortFile: portFile, ReadyTimeout: ready,
		Logf: func(line string) { Log(cfg, line) },
	}
	brain, err := holder.ProcessSupervisor{Spec: spec}.Spawn(ctx)
	if err != nil {
		return nil, err
	}
	// The port file lands at listen; __holder-health is
	// answered by the brain's main loop after boot
	// (library cache, restore), and ServeLocal answers a
	// bare {"ok":true} if the loop hasn't started within
	// its reply bound. Poll health here so the brain the
	// coordinator gates is actually answering -- a slow
	// boot must not read as a version-less refusal.
	if err := waitBrainAnswering(ctx, brain, ready); err != nil {
		_ = brain.Stop()
		return nil, err
	}
	s.mu.Lock()
	s.last = brain
	s.mu.Unlock()
	return brain, nil
}

// waitBrainAnswering polls brain health until it carries
// a version (validation stays the coordinator's gate --
// a hash/protocol mismatch returns the brain for the
// coordinator to refuse and audit), the deadline passes,
// or ctx ends. Transport errors retry too: listener up
// but loop not started is the normal boot shape.
func waitBrainAnswering(ctx context.Context, brain holder.Brain, bound time.Duration) error {
	deadline := time.Now().Add(bound)
	for {
		hctx, cancel := context.WithTimeout(ctx, 3*time.Second)
		health, err := brain.Health(hctx)
		cancel()
		if err == nil && health.Version != "" {
			return nil
		}
		if time.Now().After(deadline) {
			if err != nil {
				return fmt.Errorf(
					"holder: brain not answering health after %s: %w",
					bound, err)
			}
			return fmt.Errorf(
				"holder: brain health still empty after %s", bound)
		}
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-time.After(100 * time.Millisecond):
		}
	}
}

func (s *brainSupervisor) lastSpawned() holder.Brain {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.last
}

// holderRunner carries the serving holder's mutable bits:
// current brain (for drain/stop at exit; the coordinator
// deliberately exposes no brain accessor), reload
// serialization, and the shutdown trigger the intercept
// fires.
type holderRunner struct {
	cfg        *config.Config
	coord      *holder.Coordinator
	supervisor *brainSupervisor
	reloadMu   sync.Mutex
	mu         sync.Mutex
	current    holder.Brain
	shutdown   chan string
}

func (r *holderRunner) setCurrent(b holder.Brain) {
	r.mu.Lock()
	r.current = b
	r.mu.Unlock()
}

func (r *holderRunner) currentBrain() holder.Brain {
	r.mu.Lock()
	defer r.mu.Unlock()
	return r.current
}

// intercept handles holder-owned verbs before forwarding.
// Everything else forwards to the current brain.
func (r *holderRunner) intercept(req holder.Request) (holder.Response, bool) {
	switch req.Cmd {
	case "__holder-reload":
		return r.reload(req), true
	case "shutdown":
		// wpf's primary stop path is the shutdown verb.
		// Forwarding it would kill the brain and orphan
		// the holder on the control port; the holder
		// owns lifecycle, so it drains the brain and
		// exits itself. Local only, like every holder
		// verb; anything else forwards (the brain's gate
		// refuses mcp shutdown as before).
		if !localOrigin(req.Origin) {
			return holder.Response{}, false
		}
		reason := "protocol-shutdown"
		var a map[string]any
		if json.Unmarshal(req.Args, &a) == nil {
			if s, ok := a["reason"].(string); ok && s != "" {
				reason += ":" + s
			}
		}
		go func() {
			// let the reply land before teardown
			time.Sleep(holderDrainReplyGrace)
			select {
			case r.shutdown <- reason:
			default:
			}
		}()
		return holder.Response{Payload: map[string]any{
			"ok": true}}, true
	}
	return holder.Response{}, false
}

// reload is __holder-reload: spawn + health-gate + flip +
// drain via the coordinator. Failure at any step keeps
// the old brain routing (coordinator contract) and
// answers fallback:"restart" -- hub_reload reports it and
// the restart path stands.
func (r *holderRunner) reload(req holder.Request) holder.Response {
	fail := func(err error) holder.Response {
		Log(r.cfg, "holder: brain handoff refused, old brain "+
			"keeps routing, restart path stands: "+err.Error())
		return holder.Response{Payload: map[string]any{
			"ok": false, "error": err.Error(),
			"fallback": "restart"}}
	}
	if !localOrigin(req.Origin) {
		return fail(errors.New("holder reload is local-only"))
	}
	r.reloadMu.Lock()
	defer r.reloadMu.Unlock()
	exe := r.cfg.HolderBrainPathEffective()
	var a map[string]any
	if json.Unmarshal(req.Args, &a) == nil {
		if s, ok := a["brain_path"].(string); ok &&
			strings.TrimSpace(s) != "" {
			exe = strings.TrimSpace(s)
		}
	}
	if exe == "" {
		own, err := os.Executable()
		if err != nil {
			return fail(err)
		}
		exe = own
	}
	exe = migrateDaemonExePath(exe)
	// refresh the expected config hash from disk
	// (dec 25 2026 half-swap: hashed ini values
	// changed since holder boot -- volume alone
	// suffices -- brain read fresh config, holder
	// expected boot config, handoff refused after
	// daemon files had already swapped). the
	// candidate still must match config on disk.
	fresh := config.Load()
	if old := r.coord.SetExpectedConfigHash(
		holder.ConfigHash(fresh)); old !=
		holder.ConfigHash(fresh) {
		Log(r.cfg, "holder: config changed since "+
			"boot; expected hash refreshed for "+
			"handoff")
	}
	sup := &brainSupervisor{cfg: r.cfg, exe: exe,
		coord: r.coord}
	// spawn-ready + handshake + old-brain drain, bounded
	// generously; wpf waits on its own longer deadline.
	ctx, cancel := context.WithTimeout(context.Background(),
		2*time.Minute)
	defer cancel()
	if err := r.coord.Replace(ctx, sup); err != nil {
		return fail(err)
	}
	if b := sup.lastSpawned(); b != nil {
		r.setCurrent(b)
	}
	gen := r.coord.Generation()
	Log(r.cfg, fmt.Sprintf(
		"holder: brain hot-swapped, generation %d routing (exe %s)",
		gen, exe))
	return holder.Response{Payload: map[string]any{
		"ok": true, "generation": gen}}
}

// runHolderProcess is the holder's whole life. See the
// package comment for the failure shapes Run relies on.
func runHolderProcess(cfg *config.Config) (int, error) {
	bootID := fmt.Sprintf("%d-%d",
		time.Now().UnixMilli(), os.Getpid())
	owner, err := holder.ListenTCP(
		fmt.Sprintf("127.0.0.1:%d", cfg.ControlPort))
	if err != nil {
		recordDuplicateSpawn(cfg, bootID, cfg.ControlPort, err)
		return 1, fmt.Errorf("%w: duplicate spawn: %v",
			errHolderNoFallback, err)
	}
	ln := owner.Listener()
	exe, _ := os.Executable()
	lock := &holder.FileLock{
		Path: daemonLockPath(cfg),
		Info: holder.LockInfo{
			PID: os.Getpid(), BootID: bootID, Exe: exe,
			Engine: "go",
			StartedAt: time.Now().UTC().Format(
				"2006-01-02T15:04:05.000Z"),
		},
	}
	// release undoes listener+lock for the pre-serving
	// failure path: inline fallback must be able to bind.
	release := func() {
		_ = ln.Close()
		_ = lock.RemoveIfOwned()
	}
	if err := lock.Write(); err != nil {
		Log(cfg, "daemon lock write failed: "+err.Error())
	}
	// stale port files from a previous holder's brains
	if stale, _ := filepath.Glob(filepath.Join(
		cfg.CacheDir, "brain-*.port.json")); len(stale) > 0 {
		for _, f := range stale {
			_ = os.Remove(f)
		}
	}
	brainExe := cfg.HolderBrainPathEffective()
	if brainExe == "" {
		brainExe = exe
	}
	brainExe = migrateDaemonExePath(brainExe)
	hash := holder.ConfigHash(cfg)
	sup := &brainSupervisor{cfg: cfg, exe: brainExe}
	ctx, cancel := context.WithTimeout(context.Background(),
		2*time.Minute)
	brain, err := sup.Spawn(ctx)
	if err != nil {
		cancel()
		release()
		return 1, fmt.Errorf("holder: initial brain spawn: %w", err)
	}
	health, err := brain.Health(ctx)
	cancel()
	if err != nil {
		_ = brain.Stop()
		release()
		return 1, fmt.Errorf("holder: initial brain health: %w", err)
	}
	sink := holder.NewFileAuditSink(
		filepath.Join(cfg.CacheDir, "laplaya-mcp-audit.jsonl"),
		500)
	coord, err := holder.NewCoordinator(brain, health,
		holder.CoordinatorConfig{
			ExpectedConfigHash: hash,
			HandshakeTimeout: time.Duration(
				cfg.HolderHandshakeTimeoutEffective()) *
				time.Second,
			DrainTimeout: time.Duration(
				cfg.HolderDrainTimeoutEffective()) *
				time.Second,
			Audit: sink,
		})
	if err != nil {
		_ = brain.Stop()
		release()
		return 1, fmt.Errorf("holder: initial brain refused: %w", err)
	}
	// initial brain boots dormant for cards; no
	// predecessor routes, so activate at once.
	actx, acancel := context.WithTimeout(
		context.Background(), 5*time.Second)
	_, _ = brain.Handle(actx, holder.Request{
		Cmd: "__holder-activate", Origin: "local"})
	acancel()
	runner := &holderRunner{cfg: cfg, coord: coord,
		supervisor: sup, current: brain,
		shutdown: make(chan string, 1)}
	Log(cfg, fmt.Sprintf("holder: process split serving 127.0.0.1:%d, brain generation %d (exe %s) protocol %d state_schema %d config_hash %s",
		cfg.ControlPort, coord.Generation(), brainExe,
		holder.ProtocolVersion, holder.StateSchemaVersion, hash))

	serveDone := make(chan struct{})
	go func() {
		holder.ServeForward(ln, coord, runner.intercept)
		close(serveDone)
	}()
	sigCh := make(chan os.Signal, 1)
	signal.Notify(sigCh, os.Interrupt)
	defer signal.Stop(sigCh)

	code := 0
	reason := ""
	select {
	case <-serveDone:
		// listener closed under us (ServeForward only
		// returns then): served, so no fallback
		code = 1
		reason = "listener-closed"
		Log(cfg, "holder: forward listener closed")
	case sig := <-sigCh:
		reason = "signal:" + sig.String()
	case reason = <-runner.shutdown:
	}
	Log(cfg, "holder: shutting down ("+reason+
		"), draining brain generation "+
		fmt.Sprint(coord.Generation()))
	_ = ln.Close()
	if b := runner.currentBrain(); b != nil {
		dctx, dcancel := context.WithTimeout(
			context.Background(),
			time.Duration(cfg.HolderDrainTimeoutEffective())*
				time.Second)
		if err := b.Drain(dctx); err != nil {
			Log(cfg, "holder: brain drain failed: "+err.Error())
		}
		dcancel()
		_ = b.Stop()
	}
	_ = lock.RemoveIfOwned()
	if code != 0 {
		return code, fmt.Errorf("%w: %s",
			errHolderNoFallback, reason)
	}
	return 0, nil
}
