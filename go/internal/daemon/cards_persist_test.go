package daemon

// Pending cards survive a brain generation swap
// (cards_persist.go, oz dec 17 2026 15:42 cst).

import (
	"encoding/json"
	"os"
	"path/filepath"
	"testing"
	"time"

	"laplaya/internal/config"
)

func cardsTestRuntime(t *testing.T, dir string,
	gen int64) *runtime {
	t.Helper()
	cfg := &config.Config{CacheDir: dir, Token: "tok"}
	rt := testRuntime(cfg)
	rt.st.holderGeneration = gen
	rt.st.bootID = "boot-test"
	return rt
}

func parkTestCard(rt *runtime, id string,
	expires time.Time) *pendingDialogue {
	p := &pendingDialogue{
		ID: id, Kind: "approval", Title: "play x",
		Origin: "mcp", Cmd: "play-track",
		Args:        json.RawMessage(`{"id":"b"}`),
		RequestedAt: isoNow(),
		ExpiresAt: expires.UTC().Format(
			"2006-01-02T15:04:05.000Z"),
		TimeoutSecs: 120,
		Class:       "player.play", Policy: "veto:120",
		held: Cmd{Cmd: "play-track",
			Args:   json.RawMessage(`{"id":"b"}`),
			Origin: "mcp", ID: id},
		expires:    expires,
		policyKind: policyVeto,
		phoneHash:  "hash-" + id,
		legacyPolicy: approvalPolicy{
			Kind: policyVeto, Secs: 120},
	}
	rt.st.pendingDialogues =
		append(rt.st.pendingDialogues, p)
	return p
}

func TestCardsSurviveBrainSwap(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	old := cardsTestRuntime(t, dir, 1)
	parkTestCard(old, "card-1", now.Add(90*time.Second))
	paused := parkTestCard(old, "card-2",
		now.Add(90*time.Second))
	paused.paused = true
	paused.Paused = true
	paused.pausedRemaining = 42 * time.Second
	old.st.hubActions = append(old.st.hubActions,
		&hubAction{ID: "act-1", Action: "reload",
			Origin: "mcp", decision: "yes", via: "wpf",
			ExpiresAt: now.Add(time.Minute).UTC().Format(
				"2006-01-02T15:04:05.000Z"),
			expires: now.Add(time.Minute)})
	old.persistCards()

	// candidate brain, next generation, same cache dir
	cand := cardsTestRuntime(t, dir, 2)
	kept, dropped := cand.restoreCards(now)
	if kept != 3 || dropped != 0 {
		t.Fatalf("kept=%d dropped=%d, want 3/0",
			kept, dropped)
	}
	if len(cand.st.pendingDialogues) != 2 {
		t.Fatalf("pending=%d, want 2",
			len(cand.st.pendingDialogues))
	}
	c1 := cand.st.pendingDialogues[0]
	if c1.phoneHash != "hash-card-1" ||
		c1.policyKind != policyVeto ||
		c1.held.Cmd != "play-track" ||
		c1.held.ID != "card-1" {
		t.Fatalf("card-1 revived wrong: %+v held=%+v",
			c1, c1.held)
	}
	if !c1.expires.Equal(
		now.Add(90*time.Second).Truncate(time.Millisecond)) &&
		c1.expires.Sub(now) > 91*time.Second {
		t.Fatalf("deadline moved: %v", c1.expires)
	}
	c2 := cand.st.pendingDialogues[1]
	if !c2.paused ||
		c2.pausedRemaining != 42*time.Second {
		t.Fatalf("paused card revived wrong: %+v", c2)
	}
	if len(cand.st.hubActions) != 1 ||
		cand.st.hubActions[0].decision != "yes" {
		t.Fatalf("hub action not restored: %+v",
			cand.st.hubActions)
	}
}

func TestCardsStaleDroppedNotLapsed(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	old := cardsTestRuntime(t, dir, 1)
	// veto card expired an hour ago: daemon was off,
	// silence was not consent to execute now.
	parkTestCard(old, "stale", now.Add(-time.Hour))
	// expired 30s ago: mid-swap shape, expiry tick
	// resolves with real semantics.
	parkTestCard(old, "fresh-expired",
		now.Add(-30*time.Second))
	old.persistCards()

	cand := cardsTestRuntime(t, dir, 2)
	kept, dropped := cand.restoreCards(now)
	if kept != 1 || dropped != 1 {
		t.Fatalf("kept=%d dropped=%d, want 1/1",
			kept, dropped)
	}
	if cand.st.pendingDialogues[0].ID != "fresh-expired" {
		t.Fatalf("wrong survivor: %s",
			cand.st.pendingDialogues[0].ID)
	}
}

func TestPredecessorCannotOverwriteNewerGeneration(
	t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	cand := cardsTestRuntime(t, dir, 2)
	parkTestCard(cand, "new-card", now.Add(time.Minute))
	cand.persistCards()

	old := cardsTestRuntime(t, dir, 1)
	parkTestCard(old, "old-card", now.Add(time.Minute))
	old.persistCards() // must refuse: gen 2 file stands

	f, ok := readCardsFile(filepath.Join(dir,
		"laplaya-pending-cards.json"))
	if !ok || f.Generation != 2 ||
		len(f.Cards) != 1 || f.Cards[0].ID != "new-card" {
		t.Fatalf("newer generation overwritten: %+v", f)
	}
}

func TestReconcilePredecessorResolutionAndPark(
	t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	old := cardsTestRuntime(t, dir, 1)
	parkTestCard(old, "answered-during-boot",
		now.Add(time.Minute))
	old.persistCards()

	cand := cardsTestRuntime(t, dir, 2)
	if kept, _ := cand.restoreCards(now); kept != 1 {
		t.Fatalf("kept=%d, want 1", kept)
	}
	// predecessor resolves the restored card and parks
	// a new one while candidate boots; its file write
	// is generation 1 (candidate has not persisted yet
	// in this simulation -- clear hash guard by writing
	// directly).
	old.st.pendingDialogues = nil
	parkTestCard(old, "parked-during-boot",
		now.Add(time.Minute))
	f := old.snapshotCardsFile()
	raw, _ := json.Marshal(f)
	path := filepath.Join(dir,
		"laplaya-pending-cards.json")
	// ensure mtime visibly moves
	time.Sleep(10 * time.Millisecond)
	if err := os.WriteFile(path, raw, 0o600); err != nil {
		t.Fatal(err)
	}
	cand.reconcileCards(now.Add(time.Second))
	if len(cand.st.pendingDialogues) != 1 ||
		cand.st.pendingDialogues[0].ID !=
			"parked-during-boot" {
		t.Fatalf("reconcile wrong: %+v",
			cand.st.pendingDialogues)
	}
}

func TestCandidateDormantUntilActivate(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	old := cardsTestRuntime(t, dir, 1)
	// veto card already past deadline: predecessor owns
	// expiry; candidate must not lapse-execute it too.
	parkTestCard(old, "due", now.Add(-time.Second))
	old.persistCards()

	t.Setenv("LAPLAYA_BRAIN_CHILD", "1")
	cand := cardsTestRuntime(t, dir, 2)
	if kept, _ := cand.restoreCards(now); kept != 1 {
		t.Fatalf("kept=%d, want 1", kept)
	}
	if !cand.st.cardsDormant {
		t.Fatal("candidate not dormant")
	}
	cand.expireDialogues(now.Add(time.Second))
	if len(cand.st.pendingDialogues) != 1 {
		t.Fatal("dormant candidate expired predecessor card")
	}
	cand.persistCards()
	f, ok := readCardsFile(filepath.Join(dir,
		"laplaya-pending-cards.json"))
	if !ok || f.Generation != 1 {
		t.Fatalf("dormant candidate overwrote file: %+v", f)
	}
	// activation: expiry + persist go live
	cand.st.cardsDormant = false
	cand.expireDialogues(now.Add(time.Second))
	if len(cand.st.pendingDialogues) != 0 {
		t.Fatal("activated candidate did not expire card")
	}
}

// per-module scope (oz dec 28 2026) survives the brain
// swap exactly; a persisted scope that no longer
// validates, or rides a non-module-update action,
// drops the action instead of reviving it unscoped.
func TestHubActionModulesSurviveBrainSwap(t *testing.T) {
	dir := t.TempDir()
	now := time.Now()
	old := cardsTestRuntime(t, dir, 1)
	old.st.hubActions = append(old.st.hubActions,
		&hubAction{ID: "scoped-1",
			Action:  "module-update",
			Modules: []string{"la.pet", "la.irc"},
			Origin:  "mcp", decision: "yes",
			via: "wpf",
			ExpiresAt: now.Add(time.Minute).UTC().
				Format("2006-01-02T15:04:05.000Z"),
			expires: now.Add(time.Minute)})
	old.persistCards()

	cand := cardsTestRuntime(t, dir, 2)
	kept, dropped := cand.restoreCards(now)
	if kept != 1 || dropped != 0 ||
		len(cand.st.hubActions) != 1 {
		t.Fatalf("kept=%d dropped=%d actions=%v",
			kept, dropped, cand.st.hubActions)
	}
	revived := cand.st.hubActions[0]
	if len(revived.Modules) != 2 ||
		revived.Modules[0] != "la.pet" ||
		revived.Modules[1] != "la.irc" {
		t.Fatalf("scope did not survive swap: %+v",
			revived)
	}

	// invalid persisted scope: dropped, never widened
	dir2 := t.TempDir()
	old2 := cardsTestRuntime(t, dir2, 1)
	old2.st.hubActions = append(old2.st.hubActions,
		&hubAction{ID: "bad-scope",
			Action:  "module-update",
			Modules: []string{"Bad Id"},
			Origin:  "mcp", decision: "yes",
			ExpiresAt: now.Add(time.Minute).UTC().
				Format("2006-01-02T15:04:05.000Z"),
			expires: now.Add(time.Minute)},
		&hubAction{ID: "wrong-action",
			Action:  "reload",
			Modules: []string{"la.pet"},
			Origin:  "mcp", decision: "yes",
			ExpiresAt: now.Add(time.Minute).UTC().
				Format("2006-01-02T15:04:05.000Z"),
			expires: now.Add(time.Minute)})
	old2.persistCards()
	cand2 := cardsTestRuntime(t, dir2, 2)
	kept, dropped = cand2.restoreCards(now)
	if kept != 0 || dropped != 2 ||
		len(cand2.st.hubActions) != 0 {
		t.Fatalf("invalid scope must drop: kept=%d "+
			"dropped=%d actions=%v",
			kept, dropped, cand2.st.hubActions)
	}
}
