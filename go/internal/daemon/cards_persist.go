package daemon

// Pending-card persistence (docs/hot-swap.md tier 3,
// oz dec 17 2026 15:42 cst: hub_update trusts the holder
// handoff, so a card parked before a brain generation
// swap must still be answerable after it). Pending
// dialogues/approvals/proposals and approved hub actions
// serialize to cache_dir/laplaya-pending-cards.json on
// every change (tick hash check) and restore at boot:
// hash pin, policy kind, pause remainder, phone hash and
// the held command all survive, expiry deadlines are
// absolute so a swap can neither extend nor resurrect a
// card. Stale cards (deadline long past -- daemon was
// off, not swapping) drop with an audit line instead of
// lapse-approving days later.
//
// Generation guard: a candidate brain (generation N+1)
// restores while the old brain (N) still routes. The old
// brain's writes never overwrite a newer generation's
// file, and the candidate reconciles predecessor writes
// for a short window: a card the old brain resolved
// during candidate boot disappears here too, a card it
// parked during boot is adopted. After the window the
// file is this generation's alone.

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"os"
	"path/filepath"
	"time"
)

const cardsFileVersion = 1

// cardsStaleGrace: a deadline this far past at restore
// means the daemon was off, not mid-swap; drop, never
// lapse-approve. Inside the grace the ordinary expiry
// tick resolves it with its real semantics.
const cardsStaleGrace = 5 * time.Minute

// cardsReconcileWindow bounds predecessor reconcile after
// boot; the holder flips routing seconds after health,
// so two minutes is generous.
const cardsReconcileWindow = 2 * time.Minute

// cardsDormantMax bounds candidate dormancy when the
// holder's activate verb never lands (older holder,
// lost request): expiry/persist resume on their own.
const cardsDormantMax = 15 * time.Second

// explicit persisted shapes: embedding the unexported
// pendingDialogue/hubAction types marshals fine but
// encoding/json cannot unmarshal into an unexported
// embedded pointer -- fields would silently vanish.
type persistedCard struct {
	ID              string          `json:"id"`
	Kind            string          `json:"kind"`
	Title           string          `json:"title"`
	Body            string          `json:"body"`
	Fields          []dialogueField `json:"fields"`
	Origin          string          `json:"origin"`
	Cmd             string          `json:"cmd,omitempty"`
	Args            json.RawMessage `json:"args,omitempty"`
	RequestedAt     string          `json:"requested_at"`
	ExpiresAt       string          `json:"expires_at"`
	TimeoutSecs     int             `json:"timeout_secs"`
	Class           string          `json:"approval_class,omitempty"`
	Policy          string          `json:"policy,omitempty"`
	Presentation    string          `json:"presentation,omitempty"`
	Paused          bool            `json:"paused,omitempty"`
	RemainingSecs   int             `json:"remaining_secs,omitempty"`
	Bus             bool            `json:"bus,omitempty"`
	BusHash         string          `json:"card_hash,omitempty"`
	BusScheduledAt  string          `json:"bus_scheduled_at,omitempty"`
	BusScheduledVia string          `json:"bus_scheduled_via,omitempty"`
	BusPresent      []string        `json:"bus_present_surfaces,omitempty"`
	ApproveURL      string          `json:"approve_url,omitempty"`
	ProposalKind    string          `json:"proposal_kind,omitempty"`
	SurfaceSeq      int             `json:"surface_seq,omitempty"`
	DedupeKey       string          `json:"dedupe_key,omitempty"`
	AskCount        int             `json:"ask_count,omitempty"`
	LastAskedAt     string          `json:"last_asked_at,omitempty"`
	Consequence     string          `json:"consequence,omitempty"`
	Waiters         []string        `json:"waiters,omitempty"`

	HeldCmd           Cmd            `json:"held_cmd"`
	PolicyKind        string         `json:"policy_kind,omitempty"`
	PausedRemainingMs int64          `json:"paused_remaining_ms,omitempty"`
	PhoneHash         string         `json:"phone_hash,omitempty"`
	LegacyPolicy      approvalPolicy `json:"legacy_policy"`
}

func persistCard(p *pendingDialogue) persistedCard {
	pc := persistedCard{
		ID: p.ID, Kind: p.Kind, Title: p.Title,
		Body: p.Body, Fields: p.Fields, Origin: p.Origin,
		Cmd: p.Cmd, Args: p.Args,
		RequestedAt: p.RequestedAt,
		ExpiresAt:   p.ExpiresAt,
		TimeoutSecs: p.TimeoutSecs, Class: p.Class,
		Policy: p.Policy, Presentation: p.Presentation,
		Paused: p.paused, Bus: p.Bus, BusHash: p.BusHash,
		BusScheduledAt:  p.BusScheduledAt,
		BusScheduledVia: p.BusScheduledVia,
		BusPresent:      p.BusPresent,
		ApproveURL:      p.ApproveURL,
		ProposalKind:    p.ProposalKind,
		SurfaceSeq:      p.SurfaceSeq,
		DedupeKey:       p.DedupeKey,
		AskCount:        p.AskCount,
		LastAskedAt:     p.LastAskedAt,
		Consequence:     p.Consequence,
		Waiters:         p.waiters,
		HeldCmd:         p.held, PolicyKind: p.policyKind,
		PausedRemainingMs: p.pausedRemaining.Milliseconds(),
		PhoneHash:         p.phoneHash,
		LegacyPolicy:      p.legacyPolicy,
	}
	if pc.Paused {
		pc.RemainingSecs =
			int(p.pausedRemaining.Seconds())
	} else {
		pc.RemainingSecs = p.RemainingSecs
	}
	return pc
}

type persistedHubAction struct {
	ID     string `json:"id"`
	Action string `json:"action"`
	// Modules: per-module scope (oz dec 28 2026);
	// the approved scope survives the brain swap
	// exactly, never widening to all modules.
	Modules     []string        `json:"modules,omitempty"`
	Settings    json.RawMessage `json:"settings,omitempty"`
	Reason      string          `json:"reason,omitempty"`
	Origin      string          `json:"origin"`
	RequestedAt string          `json:"requested_at"`
	ExpiresAt   string          `json:"expires_at"`
	Decision    string          `json:"decision,omitempty"`
	OtherKind   string          `json:"other_kind,omitempty"`
	Text        string          `json:"text,omitempty"`
	Via         string          `json:"via,omitempty"`
	Waiters     []string        `json:"waiters,omitempty"`
	DedupeKey   string          `json:"dedupe_key,omitempty"`
	AskCount    int             `json:"ask_count,omitempty"`
}

type cardsFile struct {
	Version    int                  `json:"version"`
	Generation int64                `json:"generation"`
	BootID     string               `json:"boot_id"`
	WrittenAt  string               `json:"written_at"`
	Cards      []persistedCard      `json:"cards"`
	HubActions []persistedHubAction `json:"hub_actions"`
}

func (rt *runtime) cardsGeneration() int64 {
	if rt.st.holderGeneration > 0 {
		return rt.st.holderGeneration
	}
	return 1
}

func (rt *runtime) snapshotCardsFile() cardsFile {
	st := rt.st
	f := cardsFile{
		Version:    cardsFileVersion,
		Generation: rt.cardsGeneration(),
		BootID:     st.bootID,
		WrittenAt:  isoNow(),
		Cards:      []persistedCard{},
		HubActions: []persistedHubAction{},
	}
	for _, p := range st.pendingDialogues {
		f.Cards = append(f.Cards, persistCard(p))
	}
	for _, h := range st.hubActions {
		var modules []string
		if len(h.Modules) > 0 {
			modules = append([]string{},
				h.Modules...)
		}
		f.HubActions = append(f.HubActions,
			persistedHubAction{
				ID: h.ID, Action: h.Action,
				Modules:  modules,
				Settings: h.Settings, Reason: h.Reason,
				Origin:      h.Origin,
				RequestedAt: h.RequestedAt,
				ExpiresAt:   h.ExpiresAt,
				Decision:    h.decision,
				OtherKind:   h.otherKind,
				Text:        h.text, Via: h.via,
				Waiters:   h.waiters,
				DedupeKey: h.dedupeKey,
				AskCount:  h.askCount,
			})
	}
	return f
}

// cardsContentHash hashes the file minus written_at so
// tick can persist on change only.
func cardsContentHash(f cardsFile) string {
	f.WrittenAt = ""
	raw, _ := json.Marshal(f)
	sum := sha256.Sum256(raw)
	return hex.EncodeToString(sum[:])
}

func readCardsFile(path string) (cardsFile, bool) {
	raw, err := os.ReadFile(path)
	if err != nil {
		return cardsFile{}, false
	}
	var f cardsFile
	if json.Unmarshal(raw, &f) != nil ||
		f.Version != cardsFileVersion {
		return cardsFile{}, false
	}
	return f, true
}

// persistCards writes pending cards/actions when changed.
// A newer generation's file is never overwritten by an
// older brain draining behind it.
func (rt *runtime) persistCards() {
	if rt.st.cardsDormant {
		return // predecessor file stands until activation
	}
	f := rt.snapshotCardsFile()
	hash := cardsContentHash(f)
	if hash == rt.st.cardsHash {
		return
	}
	path := filepath.Join(rt.cfg.CacheDir,
		"laplaya-pending-cards.json")
	if existing, ok := readCardsFile(path); ok &&
		existing.Generation > f.Generation {
		rt.st.cardsHash = hash // predecessor: stop retrying
		return
	}
	raw, err := json.Marshal(f)
	if err != nil {
		Log(rt.cfg, "pending cards persist marshal: "+
			err.Error())
		return
	}
	tmp := path + ".tmp"
	if err := os.WriteFile(tmp, raw, 0o600); err != nil {
		Log(rt.cfg, "pending cards persist write: "+
			err.Error())
		return
	}
	if err := os.Rename(tmp, path); err != nil {
		Log(rt.cfg, "pending cards persist rename: "+
			err.Error())
		_ = os.Remove(tmp)
		return
	}
	rt.st.cardsHash = hash
	if info, err := os.Stat(path); err == nil {
		rt.st.cardsFileStamp = info.ModTime()
		rt.st.cardsFileSize = info.Size()
	}
}

// restoreCards loads pending cards/actions at boot.
// Returns counts restored/dropped for the boot log.
func (rt *runtime) restoreCards(now time.Time) (int, int) {
	if brainChild() {
		// candidate beside a routing predecessor (or
		// first brain of a fresh holder, activated
		// immediately by it): dormant until flip.
		rt.st.cardsDormant = true
		rt.st.cardsDormantSince = now
	}
	path := filepath.Join(rt.cfg.CacheDir,
		"laplaya-pending-cards.json")
	f, ok := readCardsFile(path)
	if !ok {
		return 0, 0
	}
	restored, dropped := 0, 0
	for _, pc := range f.Cards {
		p, keep := reviveCard(pc, now)
		if !keep {
			dropped++
			rt.audit("card-dropped-stale", pc.ID,
				pc.Origin, pc.Kind, pc.Cmd, pc.Title,
				map[string]any{"via": "restore"})
			continue
		}
		rt.st.pendingDialogues =
			append(rt.st.pendingDialogues, p)
		restored++
	}
	for _, pa := range f.HubActions {
		h, keep := reviveHubAction(pa, now)
		if !keep {
			dropped++
			continue
		}
		rt.st.hubActions = append(rt.st.hubActions, h)
		restored++
	}
	rt.st.cardsRestoredAt = now
	rt.st.cardsRestoredIDs = map[string]bool{}
	for _, p := range rt.st.pendingDialogues {
		rt.st.cardsRestoredIDs[p.ID] = true
	}
	for _, h := range rt.st.hubActions {
		rt.st.cardsRestoredIDs[h.ID] = true
	}
	rt.st.cardsSeen = map[string]bool{}
	for _, p := range rt.st.pendingDialogues {
		rt.st.cardsSeen[p.ID] = true
	}
	for _, h := range rt.st.hubActions {
		rt.st.cardsSeen[h.ID] = true
	}
	if info, err := os.Stat(path); err == nil {
		rt.st.cardsFileStamp = info.ModTime()
		rt.st.cardsFileSize = info.Size()
	}
	// first persist must not rewrite identical content
	// under our generation until something changes --
	// except the generation stamp itself, which is how
	// the predecessor learns to stop writing. Force one
	// write on the first tick.
	rt.st.cardsHash = ""
	return restored, dropped
}

func reviveCard(pc persistedCard, now time.Time) (*pendingDialogue, bool) {
	if pc.ID == "" {
		return nil, false
	}
	p := &pendingDialogue{
		ID: pc.ID, Kind: pc.Kind, Title: pc.Title,
		Body: pc.Body, Fields: pc.Fields,
		Origin: pc.Origin, Cmd: pc.Cmd, Args: pc.Args,
		RequestedAt: pc.RequestedAt,
		ExpiresAt:   pc.ExpiresAt,
		TimeoutSecs: pc.TimeoutSecs, Class: pc.Class,
		Policy: pc.Policy, Presentation: pc.Presentation,
		Paused: pc.Paused, RemainingSecs: pc.RemainingSecs,
		Bus: pc.Bus, BusHash: pc.BusHash,
		BusScheduledAt:  pc.BusScheduledAt,
		BusScheduledVia: pc.BusScheduledVia,
		BusPresent:      pc.BusPresent,
		ApproveURL:      pc.ApproveURL,
		ProposalKind:    pc.ProposalKind,
		SurfaceSeq:      pc.SurfaceSeq,
		DedupeKey:       pc.DedupeKey,
		AskCount:        pc.AskCount,
		LastAskedAt:     pc.LastAskedAt,
		Consequence:     pc.Consequence,
		waiters:         pc.Waiters,
	}
	p.held = pc.HeldCmd
	p.policyKind = pc.PolicyKind
	p.phoneHash = pc.PhoneHash
	p.legacyPolicy = pc.LegacyPolicy
	p.paused = pc.Paused
	p.pausedRemaining =
		time.Duration(pc.PausedRemainingMs) * time.Millisecond
	if p.paused {
		if p.pausedRemaining <= 0 {
			p.pausedRemaining =
				time.Duration(p.RemainingSecs) * time.Second
		}
		p.expires = now.Add(p.pausedRemaining)
		p.ExpiresAt = p.expires.UTC().Format(
			"2006-01-02T15:04:05.000Z")
		return p, true
	}
	expires, err := time.Parse(
		"2006-01-02T15:04:05.000Z", p.ExpiresAt)
	if err != nil {
		expires, err = time.Parse(time.RFC3339, p.ExpiresAt)
		if err != nil {
			return nil, false
		}
	}
	p.expires = expires
	if now.After(expires.Add(cardsStaleGrace)) {
		return nil, false
	}
	return p, true
}

func reviveHubAction(pa persistedHubAction, now time.Time) (*hubAction, bool) {
	if pa.ID == "" {
		return nil, false
	}
	// a persisted scope that no longer validates (or
	// rides a non-module-update action) drops the
	// action: reviving it unscoped would apply wider
	// than oz approved.
	var modules []string
	if len(pa.Modules) > 0 {
		if pa.Action != "module-update" {
			return nil, false
		}
		deduped, problem := validateModuleIDs(pa.Modules)
		if problem != "" {
			return nil, false
		}
		modules = deduped
	}
	h := &hubAction{
		ID: pa.ID, Action: pa.Action,
		Modules:  modules,
		Settings: pa.Settings, Reason: pa.Reason,
		Origin: pa.Origin, RequestedAt: pa.RequestedAt,
		ExpiresAt: pa.ExpiresAt,
	}
	h.decision = pa.Decision
	h.otherKind = pa.OtherKind
	h.text = pa.Text
	h.via = pa.Via
	h.waiters = pa.Waiters
	h.dedupeKey = pa.DedupeKey
	h.askCount = pa.AskCount
	expires, err := time.Parse(
		"2006-01-02T15:04:05.000Z", h.ExpiresAt)
	if err != nil {
		expires, err = time.Parse(time.RFC3339, h.ExpiresAt)
		if err != nil {
			return nil, false
		}
	}
	h.expires = expires
	if now.After(expires.Add(cardsStaleGrace)) {
		return nil, false
	}
	return h, true
}

// reconcileCards merges predecessor-generation writes
// during the boot window (see package comment). Pure
// merge core is reconcileCardSets for tests.
func (rt *runtime) reconcileCards(now time.Time) {
	st := rt.st
	if st.cardsDormant &&
		now.Sub(st.cardsDormantSince) > cardsDormantMax {
		st.cardsDormant = false
		Log(rt.cfg, "holder: brain self-activated after "+
			"dormancy bound (no activate verb)")
		rt.persistCards()
	}
	if st.cardsRestoredAt.IsZero() ||
		now.Sub(st.cardsRestoredAt) > cardsReconcileWindow {
		return
	}
	path := filepath.Join(rt.cfg.CacheDir,
		"laplaya-pending-cards.json")
	info, err := os.Stat(path)
	if err != nil {
		return
	}
	if info.ModTime().Equal(st.cardsFileStamp) &&
		info.Size() == st.cardsFileSize {
		return
	}
	f, ok := readCardsFile(path)
	if !ok || f.Generation >= rt.cardsGeneration() {
		st.cardsFileStamp = info.ModTime()
		st.cardsFileSize = info.Size()
		return
	}
	st.cardsFileStamp = info.ModTime()
	st.cardsFileSize = info.Size()

	localIDs := map[string]bool{}
	for _, p := range st.pendingDialogues {
		localIDs[p.ID] = true
	}
	fileIDs := map[string]bool{}
	for _, pc := range f.Cards {
		fileIDs[pc.ID] = true
	}
	// resolved by predecessor during our boot: was
	// restored here, gone from predecessor file.
	kept := st.pendingDialogues[:0]
	changed := false
	for _, p := range st.pendingDialogues {
		if st.cardsSeen[p.ID] && !fileIDs[p.ID] &&
			f.Generation < rt.cardsGeneration() &&
			restoredBefore(st, p.ID) {
			rt.audit("card-resolved-predecessor", p.ID,
				p.Origin, p.Kind, p.Cmd, p.Title,
				map[string]any{"via": "reconcile"})
			changed = true
			continue
		}
		kept = append(kept, p)
	}
	st.pendingDialogues = kept
	// parked by predecessor during our boot: adopt ids
	// never seen locally.
	for _, pc := range f.Cards {
		if localIDs[pc.ID] || st.cardsSeen[pc.ID] {
			continue
		}
		if p, keep := reviveCard(pc, now); keep {
			st.pendingDialogues =
				append(st.pendingDialogues, p)
			st.cardsSeen[p.ID] = true
			changed = true
		}
	}
	// hub actions: same adopt rule; predecessor-resolved
	// actions are claimed-by-wpf bookkeeping, dropping
	// them here matches the card rule.
	fileActionIDs := map[string]bool{}
	for _, pa := range f.HubActions {
		fileActionIDs[pa.ID] = true
	}
	keptActions := st.hubActions[:0]
	for _, h := range st.hubActions {
		if st.cardsSeen[h.ID] && !fileActionIDs[h.ID] &&
			restoredBefore(st, h.ID) {
			changed = true
			continue
		}
		keptActions = append(keptActions, h)
	}
	st.hubActions = keptActions
	localActionIDs := map[string]bool{}
	for _, h := range st.hubActions {
		localActionIDs[h.ID] = true
	}
	for _, pa := range f.HubActions {
		if localActionIDs[pa.ID] || st.cardsSeen[pa.ID] {
			continue
		}
		if h, keep := reviveHubAction(pa, now); keep {
			st.hubActions = append(st.hubActions, h)
			st.cardsSeen[h.ID] = true
			changed = true
		}
	}
	if changed {
		st.cardsHash = "" // persist merged truth
		writeStatus(rt.cfg, st)
	}
}

// restoredBefore: id was in the boot restore set. Local
// parks after boot join cardsSeen via persistCards'
// caller (tick marks seen), but they were never in the
// predecessor file, so the file-absence rule must only
// apply to the restore set.
func restoredBefore(st *state, id string) bool {
	return st.cardsRestoredIDs[id]
}

// markCardsSeen records locally-parked ids so reconcile
// never re-adopts a card this generation resolved.
func (rt *runtime) markCardsSeen() {
	if rt.st.cardsSeen == nil {
		rt.st.cardsSeen = map[string]bool{}
	}
	for _, p := range rt.st.pendingDialogues {
		rt.st.cardsSeen[p.ID] = true
	}
	for _, h := range rt.st.hubActions {
		rt.st.cardsSeen[h.ID] = true
	}
}
