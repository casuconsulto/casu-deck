package holder

// Handoff coordinator: health-gate a candidate brain, flip
// routing, drain the old generation. Failed health = old
// brain keeps routing, candidate stopped/quarantined,
// rollback is do-nothing. Drain timeout = new brain already
// routing (honest), old brain not yanked. Every outcome is
// an audit event, generation change included.

import (
	"context"
	"fmt"
	"sync"
	"time"
)

// CoordinatorConfig bounds and binds handoffs. Zero
// protocol/schema default to the holder constants; zero
// timeouts default to 5s handshake / 10s drain.
type CoordinatorConfig struct {
	ExpectedProtocol    int
	ExpectedConfigHash  string
	ExpectedStateSchema int
	HandshakeTimeout    time.Duration
	DrainTimeout        time.Duration
	Audit               AuditSink
}

type generation struct {
	id       int64
	brain    Brain
	health   Health
	inflight sync.WaitGroup
}

// Coordinator owns routing across brain generations. Safe
// for concurrent Dispatch; handoffs serialize.
type Coordinator struct {
	cfg       CoordinatorConfig
	mu        sync.Mutex
	handoffMu sync.Mutex
	current   *generation
	nextGen   int64
	now       func() time.Time
}

// NewCoordinator starts routing to initial as generation 1,
// after validating its health against the expected shape.
func NewCoordinator(initial Brain, initialHealth Health, cfg CoordinatorConfig) (*Coordinator, error) {
	if initial == nil {
		return nil, ErrCandidateMissing
	}
	if cfg.ExpectedProtocol == 0 {
		cfg.ExpectedProtocol = ProtocolVersion
	}
	if cfg.ExpectedStateSchema == 0 {
		cfg.ExpectedStateSchema = StateSchemaVersion
	}
	if cfg.HandshakeTimeout <= 0 {
		cfg.HandshakeTimeout = 5 * time.Second
	}
	if cfg.DrainTimeout <= 0 {
		cfg.DrainTimeout = 10 * time.Second
	}
	expected := Health{Protocol: cfg.ExpectedProtocol,
		ConfigHash:  cfg.ExpectedConfigHash,
		StateSchema: cfg.ExpectedStateSchema}
	if err := ValidateHealth(expected, initialHealth); err != nil {
		return nil, err
	}
	initialHealth.Generation = 1
	return &Coordinator{
		cfg: cfg, nextGen: 1, now: time.Now,
		current: &generation{id: 1, brain: initial, health: initialHealth},
	}, nil
}

// SetExpectedConfigHash refreshes the handoff
// config expectation. The holder boot hash goes
// stale the moment any hashed ini value changes
// (volume alone did it dec 25 2026: brain read
// fresh config, holder expected boot config,
// handoff refused after daemon files swapped).
// Reload re-reads config from disk and calls
// this before Replace; the guard still binds
// the candidate to the config on disk now.
func (c *Coordinator) SetExpectedConfigHash(
	hash string) string {
	c.handoffMu.Lock()
	defer c.handoffMu.Unlock()
	old := c.cfg.ExpectedConfigHash
	c.cfg.ExpectedConfigHash = hash
	return old
}

func (c *Coordinator) Generation() int64 {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.current.id
}

func (c *Coordinator) CurrentHealth() Health {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.current.health
}

// Dispatch routes one request to the current generation
// and counts it in-flight, so a handoff drain waits for
// exactly the requests the old brain accepted.
func (c *Coordinator) Dispatch(ctx context.Context, req Request) (Response, error) {
	c.mu.Lock()
	g := c.current
	g.inflight.Add(1)
	c.mu.Unlock()
	defer g.inflight.Done()
	return g.brain.Handle(ctx, req)
}

// Replace spawns a candidate via the supervisor and hands
// off to it. Spawn failure leaves routing untouched.
func (c *Coordinator) Replace(ctx context.Context, sup Supervisor) error {
	candidate, err := sup.Spawn(ctx)
	if err != nil {
		c.audit("handoff-refused", map[string]any{
			"reason":     "spawn failed: " + err.Error(),
			"generation": c.Generation()})
		return err
	}
	return c.Handoff(ctx, candidate)
}

// Handoff health-gates candidate, flips routing to it, and
// drains the previous generation. See package contract for
// the failure shapes; none of them drop the listener, the
// cards, or a request the old brain already accepted.
func (c *Coordinator) Handoff(ctx context.Context, candidate Brain) error {
	if candidate == nil {
		return ErrCandidateMissing
	}
	c.handoffMu.Lock()
	defer c.handoffMu.Unlock()

	health, err := c.handshake(ctx, candidate)
	if err != nil {
		_ = candidate.Stop() // quarantine: never routed
		c.audit("handoff-refused", map[string]any{
			"reason": err.Error(), "generation": c.Generation()})
		return err
	}

	c.mu.Lock()
	old := c.current
	c.nextGen++
	health.Generation = c.nextGen
	c.current = &generation{id: c.nextGen, brain: candidate, health: health}
	gen := c.nextGen
	c.mu.Unlock()
	c.audit("generation-change", map[string]any{
		"from_generation": old.id, "to_generation": gen,
		"version": health.Version, "config_hash": health.ConfigHash,
		"state_schema": health.StateSchema})

	// activate: candidate brains boot dormant for card
	// expiry/persist (predecessor owns both until the
	// flip); routing is theirs now. best-effort -- a
	// candidate without the verb self-activates on its
	// dormancy bound, audited here either way it fails.
	actx, acancel := context.WithTimeout(ctx,
		c.cfg.HandshakeTimeout)
	_, aerr := candidate.Handle(actx, Request{
		Cmd: "__holder-activate", Origin: "local"})
	acancel()
	if aerr != nil {
		c.audit("activate-failed", map[string]any{
			"generation": gen, "reason": aerr.Error()})
	}

	if err := c.drain(ctx, old); err != nil {
		// new brain is routing; old is left running rather
		// than yanked mid-flight. honest audit, caller
		// decides when to retry the drain/stop.
		c.audit("drain-timeout", map[string]any{
			"generation": old.id, "to_generation": gen,
			"reason": err.Error()})
		return err
	}
	_ = old.brain.Stop()
	return nil
}

func (c *Coordinator) handshake(ctx context.Context, candidate Brain) (Health, error) {
	hctx, cancel := context.WithTimeout(ctx, c.cfg.HandshakeTimeout)
	defer cancel()
	type result struct {
		health Health
		err    error
	}
	ch := make(chan result, 1)
	go func() {
		h, err := candidate.Health(hctx)
		ch <- result{h, err}
	}()
	select {
	case r := <-ch:
		if r.err != nil {
			return Health{}, fmt.Errorf("holder: brain health failed: %w", r.err)
		}
		expected := Health{Protocol: c.cfg.ExpectedProtocol,
			ConfigHash:  c.cfg.ExpectedConfigHash,
			StateSchema: c.cfg.ExpectedStateSchema}
		if err := ValidateHealth(expected, r.health); err != nil {
			return Health{}, err
		}
		return r.health, nil
	case <-hctx.Done():
		return Health{}, fmt.Errorf("%w after %s",
			ErrHandshakeTimeout, c.cfg.HandshakeTimeout)
	}
}

// drain waits for the old generation's in-flight requests
// and its own Drain, bounded by DrainTimeout.
func (c *Coordinator) drain(ctx context.Context, old *generation) error {
	dctx, cancel := context.WithTimeout(ctx, c.cfg.DrainTimeout)
	defer cancel()
	done := make(chan error, 1)
	go func() {
		err := old.brain.Drain(dctx)
		old.inflight.Wait()
		done <- err
	}()
	select {
	case err := <-done:
		if err != nil {
			return fmt.Errorf("holder: old brain drain failed: %w", err)
		}
		return nil
	case <-dctx.Done():
		return fmt.Errorf("%w after %s (generation %d)",
			ErrDrainTimeout, c.cfg.DrainTimeout, old.id)
	}
}

func (c *Coordinator) audit(event string, extra map[string]any) {
	if c.cfg.Audit == nil {
		return
	}
	entry := map[string]any{
		"ts":    c.now().UTC().Format("2006-01-02T15:04:05.000Z"),
		"event": event, "origin": "holder", "kind": "handoff",
	}
	for k, v := range extra {
		entry[k] = v
	}
	_ = c.cfg.Audit.Append(entry)
}
