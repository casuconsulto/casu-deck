// Package holder is the tier-3 holder/brain seam
// (docs/hot-swap.md, sequencing slice 2): the holder owns
// what must not drop across a brain swap -- the local
// protocol listening socket, the single-writer lock, pending
// approval cards, the audit append, and the supervisor /
// handoff loop -- while the brain (command routing, policy,
// dialogue rendering data) is replaceable.
//
// Slice 2 is groundwork behind [hub] holder_enabled
// (default off, no behavior change): the current binary
// plays both roles in one process. The interfaces here are
// the contract a later slice splits across processes --
// holder forwards wire requests to the brain over a local
// pipe, health-gates a staged brain (version, config hash,
// state schema), flips routing, drains the old brain, and
// keeps the socket throughout. Nothing here renders cards
// or approves anything: the signing surface stays canonical
// and dumb, and approval hash/expiry are holder-owned so a
// brain swap can neither extend nor resurrect a card.
package holder

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net"
	"strings"

	"laplaya/internal/config"
)

// ProtocolVersion is the holder<->brain wire protocol. A
// candidate brain speaking another protocol never takes
// routing; the old brain keeps it (rollback is do-nothing).
const ProtocolVersion = 1

// StateSchemaVersion versions holder-owned durable state
// (pending-card snapshot). Incompatible schema = refuse the
// handoff, never a crash loop or a silent fresh start that
// drops parked cards.
const StateSchemaVersion = 1

// Health is the brain's handshake answer. Version is the
// brain build identity (any non-empty value; a different
// version is the point of the swap). ConfigHash binds the
// brain to the config the holder loaded, StateSchema to
// the holder state it would inherit.
type Health struct {
	Version     string `json:"version"`
	Protocol    int    `json:"protocol"`
	ConfigHash  string `json:"config_hash"`
	StateSchema int    `json:"state_schema"`
	Generation  int64  `json:"generation,omitempty"`
}

var (
	ErrVersionMissing      = errors.New("holder: brain health has no version")
	ErrProtocolMismatch    = errors.New("holder: brain protocol mismatch")
	ErrConfigHashMismatch  = errors.New("holder: brain config hash mismatch")
	ErrStateSchemaMismatch = errors.New("holder: brain state schema mismatch")
	ErrHandshakeTimeout    = errors.New("holder: brain health handshake timed out")
	ErrDrainTimeout        = errors.New("holder: old brain drain timed out")
	ErrCardPinned          = errors.New("holder: card already parked with different hash/expiry")
	ErrCardResolved        = errors.New("holder: card already resolved")
	ErrCardNotFound        = errors.New("holder: no such pending card")
	ErrCardHashMismatch    = errors.New("holder: card hash mismatch")
	ErrCardExpired         = errors.New("holder: card expired")
	ErrSnapshotSchema      = errors.New("holder: card snapshot schema mismatch")
	ErrCandidateMissing    = errors.New("holder: no candidate brain")
)

// ValidateHealth checks a candidate handshake against what
// the holder expects. expected.Version is ignored (version
// may -- should -- change); expected.ConfigHash empty means
// unbound. Protocol and state schema must match exactly:
// those are the surfaces a swap must not silently change.
func ValidateHealth(expected, got Health) error {
	if strings.TrimSpace(got.Version) == "" {
		return ErrVersionMissing
	}
	if got.Protocol != expected.Protocol {
		return fmt.Errorf("%w: brain %d, holder %d",
			ErrProtocolMismatch, got.Protocol, expected.Protocol)
	}
	if got.StateSchema != expected.StateSchema {
		return fmt.Errorf("%w: brain %d, holder %d",
			ErrStateSchemaMismatch, got.StateSchema, expected.StateSchema)
	}
	if expected.ConfigHash != "" && got.ConfigHash != expected.ConfigHash {
		return fmt.Errorf("%w: brain %s, holder %s",
			ErrConfigHashMismatch, got.ConfigHash, expected.ConfigHash)
	}
	return nil
}

// ConfigHash is sha256 hex over the canonical (sorted-key
// compact json) effective behavior config. Deliberately
// excludes the auth token (a credential, not behavior --
// token rotation must not fail a handoff, and the hash is
// logged) and filesystem dirs (holder and brain may be
// staged from different paths). A brain that loaded a
// different ini/policy set hashes differently and is
// refused before it can route a single request.
func ConfigHash(cfg *config.Config) string {
	if cfg == nil {
		cfg = &config.Config{}
	}
	payload := map[string]any{
		"base": cfg.Base, "api": cfg.API,
		"session_id": cfg.SessionID, "session_label": cfg.SessionLabel,
		"session_class": cfg.SessionClass,
		"poll_ms":       cfg.PollMS, "heartbeat_ms": cfg.HeartbeatMS,
		"cache_hours": cfg.CacheHours, "control_port": cfg.ControlPort,
		"stream_cache":                  cfg.StreamCache,
		"stream_cache_max_mb":           cfg.StreamCacheMaxMB,
		"stream_cache_track_max_mb":     cfg.StreamCacheTrackMaxMB,
		"approval_mode":                 cfg.ApprovalModeEffective(),
		"approval_auto_approve":         cfg.ApprovalAutoApprove,
		"approval_timeout_secs":         cfg.ApprovalTimeoutEffective(),
		"dialogue_timeout_secs":         cfg.DialogueTimeoutEffective(),
		"approval_policies":             cfg.ApprovalPolicies,
		"approval_phone_push":           cfg.ApprovalPhonePushEffective(),
		"approval_phone_relay_url":      cfg.ApprovalPhoneRelayURLEffective(),
		"approval_phone_approve_url":    cfg.ApprovalPhoneApproveURLEffective(),
		"approval_bus_url":              cfg.ApprovalBusURLEffective(),
		"approval_bus_idle_secs":        cfg.ApprovalBusIdleSecsEffective(),
		"approval_surface_policies":     cfg.ApprovalSurfacePolicies,
		"approval_default_veto_secs":    cfg.ApprovalDefaultVetoEffective(),
		"approval_presentation_default": cfg.ApprovalPresentationDefaultEffective(),
		"api_timeout_secs":              cfg.APITimeoutSecsEffective(),
		"stream_timeout_secs":           cfg.StreamTimeoutSecsEffective(),
		"volume":                        cfg.VolumeEffective(),
		"crossfade_on":                  cfg.CrossfadeOn,
		"crossfade_secs":                cfg.CrossfadeSecsEffective(),
		"restore_state":                 cfg.RestoreStateEffective(),
		"holder_enabled":                cfg.HolderEnabledEffective(),
		"holder_handshake_timeout_secs": cfg.HolderHandshakeTimeoutEffective(),
		"holder_drain_timeout_secs":     cfg.HolderDrainTimeoutEffective(),
	}
	b, _ := json.Marshal(payload) // map keys sort; deterministic
	sum := sha256.Sum256(b)
	return hex.EncodeToString(sum[:])
}

// Request is one wire request the holder forwards to the
// brain. It mirrors the daemon Cmd shape without importing
// the daemon (the brain adapter translates).
type Request struct {
	Cmd    string          `json:"cmd"`
	Args   json.RawMessage `json:"args,omitempty"`
	Origin string          `json:"origin,omitempty"`
	ID     string          `json:"id,omitempty"`
}

// Response is the brain's answer payload.
type Response struct {
	Payload map[string]any `json:"payload,omitempty"`
}

// Brain is the replaceable half. Handle serves one routed
// request; Drain finishes or hands off in-flight work after
// routing has flipped away (it must not accept new work);
// Stop releases the generation after a clean drain. A
// failed-health candidate is Stopped without ever routing.
type Brain interface {
	Health(ctx context.Context) (Health, error)
	Handle(ctx context.Context, req Request) (Response, error)
	Drain(ctx context.Context) error
	Stop() error
}

// Supervisor spawns a candidate brain (later slice: staged
// binary beside the live one, never the live name until
// cutover). Slice 2 exercises it with fakes and the
// in-process current binary.
type Supervisor interface {
	Spawn(ctx context.Context) (Brain, error)
}

// ListenerOwner owns the local protocol listening socket.
// The holder keeps it across brain generations, so clients
// see at most a slow request, never a refused connection.
type ListenerOwner interface {
	Listener() net.Listener
	Addr() net.Addr
	Close() error
}

// LockOwner owns the single-writer daemon lock marker.
type LockOwner interface {
	Write() error
	RemoveIfOwned() error
}
