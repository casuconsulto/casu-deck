package holder

// Holder-owned pending cards: the approval-integrity core
// of tier 3. A card parked before a brain swap is
// answerable after it, with the hash pinned at park time
// and the expiry deadline holder-owned -- a swap (or a
// buggy/malicious new brain) cannot extend the deadline,
// re-pin a different hash, or resurrect a resolved card.
// Pause/resume is the one legitimate deadline move and it
// preserves active time exactly: resume = now + the
// remainder frozen at pause, never more.

import (
	"crypto/subtle"
	"encoding/json"
	"fmt"
	"sync"
	"time"
)

// PendingCard is the holder's record of a parked approval
// or dialogue. Hash is the card_hash pinned when the card
// was rendered/parked; ExpiresAt is the holder deadline.
// Args is the held command payload, copied on the way in
// and out so no caller can mutate a parked card.
type PendingCard struct {
	ID        string          `json:"id"`
	Kind      string          `json:"kind"` // approval | dialogue
	Cmd       string          `json:"cmd,omitempty"`
	Origin    string          `json:"origin,omitempty"`
	Class     string          `json:"approval_class,omitempty"`
	Policy    string          `json:"policy,omitempty"`
	Args      json.RawMessage `json:"args,omitempty"`
	Hash      string          `json:"card_hash"`
	ParkedAt  time.Time       `json:"parked_at"`
	ExpiresAt time.Time       `json:"expires_at"`
	Paused    bool            `json:"paused,omitempty"`
	// Remaining is the frozen active-time remainder while
	// Paused; zero otherwise.
	Remaining time.Duration `json:"remaining_ns,omitempty"`
}

func (c PendingCard) clone() PendingCard {
	if c.Args != nil {
		c.Args = append(json.RawMessage(nil), c.Args...)
	}
	return c
}

// CardSnapshot is the durable form of the store: schema
// versioned, tombstones included so a restore cannot
// resurrect a card resolved before the snapshot.
type CardSnapshot struct {
	Schema   int           `json:"schema"`
	Cards    []PendingCard `json:"cards"`
	Resolved []string      `json:"resolved,omitempty"`
}

// CardStore is the holder's pending-card ownership seam.
type CardStore interface {
	Park(card PendingCard) error
	Get(id string) (PendingCard, bool)
	List() []PendingCard
	ValidateAnswer(id, hash string, now time.Time) (PendingCard, error)
	Resolve(id, hash string, now time.Time) (PendingCard, error)
	// Settle removes + tombstones without answer validation
	// (the brain resolved it through its existing path and
	// the holder mirror follows). Reports whether a card
	// was present.
	Settle(id string) bool
	Pause(id string, now time.Time) (time.Duration, error)
	Resume(id string, now time.Time) (time.Time, error)
	Expire(now time.Time) []PendingCard
	Snapshot() CardSnapshot
	Restore(snap CardSnapshot) error
}

// MemoryCardStore is the in-process CardStore. A later
// slice backs it with the durable card store file; the
// semantics (pin, expiry, tombstone) are the contract.
type MemoryCardStore struct {
	mu       sync.Mutex
	order    []string
	cards    map[string]PendingCard
	resolved map[string]bool
}

func NewMemoryCardStore() *MemoryCardStore {
	return &MemoryCardStore{
		cards:    map[string]PendingCard{},
		resolved: map[string]bool{},
	}
}

// Park records a card with its pinned hash and deadline.
// Re-parking the identical card is idempotent (mirror
// retries); re-parking the same id with a different hash
// or expiry is refused -- that is exactly the extension /
// re-pin a swap must not allow. A resolved id can never
// park again.
func (s *MemoryCardStore) Park(card PendingCard) error {
	if card.ID == "" || card.Hash == "" || card.ExpiresAt.IsZero() {
		return fmt.Errorf("holder: card needs id, pinned hash, expiry")
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.resolved[card.ID] {
		return fmt.Errorf("%w: %s", ErrCardResolved, card.ID)
	}
	if old, ok := s.cards[card.ID]; ok {
		if old.Hash == card.Hash && old.ExpiresAt.Equal(card.ExpiresAt) {
			return nil
		}
		return fmt.Errorf("%w: %s", ErrCardPinned, card.ID)
	}
	s.cards[card.ID] = card.clone()
	s.order = append(s.order, card.ID)
	return nil
}

func (s *MemoryCardStore) Get(id string) (PendingCard, bool) {
	s.mu.Lock()
	defer s.mu.Unlock()
	c, ok := s.cards[id]
	return c.clone(), ok
}

// List returns pending cards oldest-first.
func (s *MemoryCardStore) List() []PendingCard {
	s.mu.Lock()
	defer s.mu.Unlock()
	out := make([]PendingCard, 0, len(s.order))
	for _, id := range s.order {
		if c, ok := s.cards[id]; ok {
			out = append(out, c.clone())
		}
	}
	return out
}

// ValidateAnswer is the holder gate an answer must pass:
// card still pending, hash matches the pin (constant-time),
// deadline not passed (paused cards are answerable -- the
// timer is held by interaction, as today).
func (s *MemoryCardStore) ValidateAnswer(id, hash string, now time.Time) (PendingCard, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.validateLocked(id, hash, now)
}

func (s *MemoryCardStore) validateLocked(id, hash string, now time.Time) (PendingCard, error) {
	c, ok := s.cards[id]
	if !ok {
		if s.resolved[id] {
			return PendingCard{}, fmt.Errorf("%w: %s", ErrCardResolved, id)
		}
		return PendingCard{}, fmt.Errorf("%w: %s", ErrCardNotFound, id)
	}
	if subtle.ConstantTimeCompare([]byte(hash), []byte(c.Hash)) != 1 {
		return PendingCard{}, fmt.Errorf("%w: %s", ErrCardHashMismatch, id)
	}
	if !c.Paused && now.After(c.ExpiresAt) {
		return PendingCard{}, fmt.Errorf("%w: %s", ErrCardExpired, id)
	}
	return c.clone(), nil
}

// Resolve validates then removes + tombstones: first
// answer wins, every later answer finds a resolved card.
func (s *MemoryCardStore) Resolve(id, hash string, now time.Time) (PendingCard, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	c, err := s.validateLocked(id, hash, now)
	if err != nil {
		return PendingCard{}, err
	}
	s.removeLocked(id)
	return c, nil
}

func (s *MemoryCardStore) Settle(id string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	if _, ok := s.cards[id]; !ok {
		return false
	}
	s.removeLocked(id)
	return true
}

func (s *MemoryCardStore) removeLocked(id string) {
	delete(s.cards, id)
	s.resolved[id] = true
	for i, oid := range s.order {
		if oid == id {
			s.order = append(s.order[:i], s.order[i+1:]...)
			break
		}
	}
}

// Pause freezes the remaining active time. Idempotent.
func (s *MemoryCardStore) Pause(id string, now time.Time) (time.Duration, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	c, ok := s.cards[id]
	if !ok {
		return 0, fmt.Errorf("%w: %s", ErrCardNotFound, id)
	}
	if c.Paused {
		return c.Remaining, nil
	}
	rem := c.ExpiresAt.Sub(now)
	if rem < 0 {
		rem = 0
	}
	c.Paused, c.Remaining = true, rem
	s.cards[id] = c
	return rem, nil
}

// Resume re-arms the deadline at now + frozen remainder:
// total active time is preserved, never extended.
func (s *MemoryCardStore) Resume(id string, now time.Time) (time.Time, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	c, ok := s.cards[id]
	if !ok {
		return time.Time{}, fmt.Errorf("%w: %s", ErrCardNotFound, id)
	}
	if !c.Paused {
		return c.ExpiresAt, nil
	}
	c.ExpiresAt = now.Add(c.Remaining)
	c.Paused, c.Remaining = false, 0
	s.cards[id] = c
	return c.ExpiresAt, nil
}

// Expire removes + tombstones every card past its holder
// deadline (paused never expires) and returns them
// oldest-first for the brain to resolve as timeout/lapse.
func (s *MemoryCardStore) Expire(now time.Time) []PendingCard {
	s.mu.Lock()
	defer s.mu.Unlock()
	var due []PendingCard
	for _, id := range append([]string(nil), s.order...) {
		if c, ok := s.cards[id]; ok && !c.Paused && now.After(c.ExpiresAt) {
			due = append(due, c.clone())
			s.removeLocked(id)
		}
	}
	return due
}

func (s *MemoryCardStore) Snapshot() CardSnapshot {
	s.mu.Lock()
	defer s.mu.Unlock()
	snap := CardSnapshot{Schema: StateSchemaVersion}
	for _, id := range s.order {
		if c, ok := s.cards[id]; ok {
			snap.Cards = append(snap.Cards, c.clone())
		}
	}
	for id := range s.resolved {
		snap.Resolved = append(snap.Resolved, id)
	}
	return snap
}

// Restore replaces the store from a snapshot, preserving
// hash and expiry exactly. Wrong schema, duplicate ids, or
// a card that is also tombstoned refuse the whole restore
// (store untouched) -- a half-restored card set is worse
// than a refused handoff.
func (s *MemoryCardStore) Restore(snap CardSnapshot) error {
	if snap.Schema != StateSchemaVersion {
		return fmt.Errorf("%w: snapshot %d, holder %d",
			ErrSnapshotSchema, snap.Schema, StateSchemaVersion)
	}
	cards := map[string]PendingCard{}
	order := []string{}
	resolved := map[string]bool{}
	for _, id := range snap.Resolved {
		resolved[id] = true
	}
	for _, c := range snap.Cards {
		if c.ID == "" || c.Hash == "" || c.ExpiresAt.IsZero() {
			return fmt.Errorf("holder: snapshot card needs id, pinned hash, expiry")
		}
		if resolved[c.ID] {
			return fmt.Errorf("%w: %s in snapshot cards and tombstones",
				ErrCardResolved, c.ID)
		}
		if _, dup := cards[c.ID]; dup {
			return fmt.Errorf("holder: duplicate card %s in snapshot", c.ID)
		}
		cards[c.ID] = c.clone()
		order = append(order, c.ID)
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.cards, s.order, s.resolved = cards, order, resolved
	return nil
}
