package daemon

// Holder/brain seam wiring (docs/hot-swap.md tier 3,
// sequencing slice 2). Behind [hub] holder_enabled,
// default off: with it off rt.holder is nil and every path
// below is a no-op -- listener, lock, cards, and audit run
// exactly as before, and hub_reload/hub_update are
// untouched. With it on, the current binary plays both
// roles in one process: the holder owns the listening
// socket, single-writer lock, pending-card store (mirror
// of build-91 cards; bus cards are already externalized on
// the card bus), audit sink, and the supervisor/handoff
// coordinator, while the brain adapter routes through the
// existing command loop. Slice 3 (holder_process_split,
// also default off) splits the roles across processes --
// see holder_process.go -- and lets hub_reload attempt the
// handoff with the restart path as fallback.

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"strconv"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/holder"
)

// holderSeam bundles the holder-owned pieces for one boot.
type holderSeam struct {
	coord      *holder.Coordinator
	cards      *holder.MemoryCardStore
	audit      *holder.FileAuditSink
	lock       *holder.FileLock
	listener   *holder.TCPListenerOwner
	configHash string
}

// localBrain adapts the in-process daemon to holder.Brain:
// both roles, one binary. Handle routes through the same
// command channel the local protocol uses, so a future
// holder forwarding wire requests changes transport, not
// semantics. Drain/Stop are no-ops in-process -- stopping
// the brain must not kill the holder sharing its process;
// the coordinator's in-flight accounting still bounds the
// drain. Process-split brains implement real drain/stop.
type localBrain struct {
	rt         *runtime
	configHash string
}

func (b *localBrain) Health(context.Context) (holder.Health, error) {
	return holder.Health{
		Version:     "go-daemon",
		Protocol:    holder.ProtocolVersion,
		ConfigHash:  b.configHash,
		StateSchema: holder.StateSchemaVersion,
	}, nil
}

func (b *localBrain) Handle(ctx context.Context, req holder.Request) (holder.Response, error) {
	c := Cmd{Cmd: req.Cmd, Args: req.Args, Origin: req.Origin,
		ID: req.ID, reply: make(chan map[string]any, 1)}
	select {
	case b.rt.cmds <- c:
	case <-ctx.Done():
		return holder.Response{}, ctx.Err()
	}
	select {
	case resp := <-c.reply:
		return holder.Response{Payload: resp}, nil
	case <-ctx.Done():
		return holder.Response{}, ctx.Err()
	}
}

func (b *localBrain) Drain(context.Context) error { return nil }
func (b *localBrain) Stop() error                 { return nil }

// newHolderSeam builds the holder pieces for an enabled
// boot. The coordinator starts at generation 1 routing to
// the local brain; its audit sink is the same jsonl the
// daemon audit writes, so generation changes would land in
// the one audit trail.
func newHolderSeam(rt *runtime) (*holderSeam, error) {
	cfg := rt.cfg
	hash := holder.ConfigHash(cfg)
	sink := holder.NewFileAuditSink(
		filepath.Join(cfg.CacheDir, "laplaya-mcp-audit.jsonl"), 500)
	brain := &localBrain{rt: rt, configHash: hash}
	health, _ := brain.Health(context.Background())
	coord, err := holder.NewCoordinator(brain, health, holder.CoordinatorConfig{
		ExpectedConfigHash: hash,
		HandshakeTimeout: time.Duration(
			cfg.HolderHandshakeTimeoutEffective()) * time.Second,
		DrainTimeout: time.Duration(
			cfg.HolderDrainTimeoutEffective()) * time.Second,
		Audit: sink,
	})
	if err != nil {
		return nil, err
	}
	return &holderSeam{
		coord: coord, cards: holder.NewMemoryCardStore(),
		audit: sink, configHash: hash,
	}, nil
}

// holderPark mirrors a parked build-91 card into the
// holder store at hash-pin time (parkPhoneCard). Mirror
// failure logs and never blocks the card: this slice the
// brain's pending list is still authoritative, the holder
// store is the extraction groundwork. Bus cards skip the
// mirror -- hash/expiry already live on the bus.
func (rt *runtime) holderPark(p *pendingDialogue) {
	if rt.holder == nil || p.Bus {
		return
	}
	parked, _ := time.Parse("2006-01-02T15:04:05.000Z", p.RequestedAt)
	err := rt.holder.cards.Park(holder.PendingCard{
		ID: p.ID, Kind: p.Kind, Cmd: p.Cmd, Origin: p.Origin,
		Class: p.Class, Policy: p.Policy, Args: p.Args,
		Hash: p.phoneHash, ParkedAt: parked, ExpiresAt: p.expires,
		Paused: p.paused, Remaining: p.pausedRemaining,
	})
	if err != nil {
		Log(rt.cfg, fmt.Sprintf("holder card mirror park failed for %s: %v", p.ID, err))
	}
}

// holderSettle mirrors a resolution (postPhoneResolved is
// called on every build-91 resolution path).
func (rt *runtime) holderSettle(id string) {
	if rt.holder == nil {
		return
	}
	rt.holder.cards.Settle(id)
}

// holderPauseResume mirrors the interaction pause toggle so
// holder expiry tracks the frozen remainder.
func (rt *runtime) holderPauseResume(p *pendingDialogue, paused bool) {
	if rt.holder == nil || p.Bus {
		return
	}
	now := time.Now()
	var err error
	if paused {
		_, err = rt.holder.cards.Pause(p.ID, now)
	} else {
		_, err = rt.holder.cards.Resume(p.ID, now)
	}
	if err != nil {
		Log(rt.cfg, fmt.Sprintf("holder card mirror pause/resume failed for %s: %v", p.ID, err))
	}
}

// holderStatus is the status readout block, present only
// when holder_enabled -- default status shape unchanged.
// Process-split brain children report role "brain" +
// process_split; slice 2 in-process keeps role "both" and
// no process_split key.
func holderStatus(cfg *config.Config, st *state) map[string]any {
	gen := st.holderGeneration
	if gen <= 0 {
		gen = 1
	}
	hash := st.holderConfigHash
	if hash == "" {
		hash = holder.ConfigHash(cfg)
	}
	role := st.holderRole
	if role == "" {
		role = "both"
	}
	block := map[string]any{
		"enabled": true, "role": role, "generation": gen,
		"protocol":     holder.ProtocolVersion,
		"state_schema": holder.StateSchemaVersion,
		"config_hash":  hash,
	}
	if st.holderProcessSplit {
		block["process_split"] = true
	}
	return block
}

// brainChild reports whether this process is the brain
// half of a process split (holder_process.go spawns it
// with LAPLAYA_BRAIN_CHILD=1). A brain child never builds
// its own holder seam or lock -- the holder owns those --
// and listens on an ephemeral port it publishes via
// LAPLAYA_BRAIN_PORT_FILE.
func brainChild() bool {
	return os.Getenv("LAPLAYA_BRAIN_CHILD") == "1"
}

// brainGeneration is the generation the holder assigned
// this brain child (LAPLAYA_HOLDER_GENERATION); absent or
// invalid = 1.
func brainGeneration() int64 {
	if n, err := strconv.ParseInt(
		os.Getenv("LAPLAYA_HOLDER_GENERATION"), 10, 64); err == nil && n > 0 {
		return n
	}
	return 1
}

// localOrigin: holder verbs are local-protocol only.
// "" / "local" is the local protocol; remote/mcp/
// local-approved never reach them.
func localOrigin(origin string) bool {
	return origin == "" || origin == "local"
}

// holderLockInfo builds the lock marker content in the
// existing shape (see holder.FileLock).
func holderLockInfo(st *state) holder.LockInfo {
	exe, _ := os.Executable()
	return holder.LockInfo{
		PID: os.Getpid(), BootID: st.bootID, Exe: exe,
		Engine:    "go",
		StartedAt: st.bootStartedAt.UTC().Format("2006-01-02T15:04:05.000Z"),
	}
}
