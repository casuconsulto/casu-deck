package daemon

// Holder seam wiring proofs (docs/hot-swap.md slice 2):
// default off = no holder, no status block, hub_reload
// path unchanged; enabled = same binary both roles, audit
// through the sink, build-91 cards mirrored with pinned
// hash/expiry and settled on resolution.

import (
	"context"
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
	"laplaya/internal/holder"
)

func holderTestRuntime(t *testing.T, enabled bool) *runtime {
	t.Helper()
	cfg := &config.Config{CacheDir: t.TempDir(), Dir: t.TempDir(),
		HolderEnabled: enabled}
	rt := testRuntime(cfg)
	if enabled {
		seam, err := newHolderSeam(rt)
		if err != nil {
			t.Fatal(err)
		}
		rt.holder = seam
		rt.st.holderGeneration = seam.coord.Generation()
		rt.st.holderConfigHash = seam.configHash
	}
	return rt
}

func TestHolderDefaultOffNoStatusBlockHubReloadUnchanged(t *testing.T) {
	rt := holderTestRuntime(t, false)
	if rt.holder != nil {
		t.Fatal("holder must be nil by default")
	}
	status := statusSnapshot(rt.cfg, rt.st)
	if _, ok := status["holder"]; ok {
		t.Fatalf("default status must have no holder block: %v",
			status["holder"])
	}
	// local hub-reload queues ungated exactly as before
	_, resp := rt.apply(Cmd{Cmd: "hub-reload", Args: []byte(`{}`)})
	if resp["ok"] != true || len(rt.st.hubActions) != 1 ||
		rt.st.hubActions[0].Action != "reload" {
		t.Fatalf("local hub-reload default path: %v actions=%v",
			resp, rt.st.hubActions)
	}
}

func TestHolderEnabledStatusAndHubReloadUnchanged(t *testing.T) {
	rt := holderTestRuntime(t, true)
	status := statusSnapshot(rt.cfg, rt.st)
	block, ok := status["holder"].(map[string]any)
	if !ok {
		t.Fatalf("enabled status holder block: %v", status["holder"])
	}
	if block["enabled"] != true || block["role"] != "both" ||
		block["generation"] != int64(1) ||
		block["protocol"] != holder.ProtocolVersion ||
		block["state_schema"] != holder.StateSchemaVersion ||
		block["config_hash"] != rt.holder.configHash {
		t.Fatalf("holder block: %v", block)
	}
	// hub_reload path is not rerouted by the seam this slice
	_, resp := rt.apply(Cmd{Cmd: "hub-reload", Args: []byte(`{}`)})
	if resp["ok"] != true || len(rt.st.hubActions) != 1 {
		t.Fatalf("local hub-reload enabled path: %v", resp)
	}
	// brain adapter health binds version/protocol/hash/schema
	health, err := (&localBrain{rt: rt,
		configHash: rt.holder.configHash}).Health(context.Background())
	if err != nil || health.ConfigHash != rt.holder.configHash ||
		health.Protocol != holder.ProtocolVersion {
		t.Fatalf("local brain health: %+v %v", health, err)
	}
}

func TestHolderAuditThroughSink(t *testing.T) {
	rt := holderTestRuntime(t, true)
	rt.audit("requested", "id-1", "mcp", "approval", "pause",
		"mcp request: pause", map[string]any{"decision": "ask"})
	if len(rt.st.auditTail) != 1 ||
		rt.st.auditTail[0]["event"] != "requested" {
		t.Fatalf("audit tail: %v", rt.st.auditTail)
	}
	b, err := os.ReadFile(filepath.Join(rt.cfg.CacheDir,
		"laplaya-mcp-audit.jsonl"))
	if err != nil || !strings.Contains(string(b), `"id-1"`) {
		t.Fatalf("audit jsonl: %v %q", err, b)
	}
	// a fresh seam over the same cache dir loads the tail
	rt2 := holderTestRuntime(t, true)
	rt2.cfg.CacheDir = rt.cfg.CacheDir
	seam, err := newHolderSeam(rt2)
	if err != nil {
		t.Fatal(err)
	}
	rt2.holder = seam
	rt2.loadAuditTail()
	if len(rt2.st.auditTail) != 1 {
		t.Fatalf("loaded audit tail: %v", rt2.st.auditTail)
	}
}

func TestHolderCardMirrorParkPauseSettle(t *testing.T) {
	rt := holderTestRuntime(t, true)
	// park an approval through the real gate path
	_, resp := rt.apply(Cmd{Cmd: "pause", Origin: "mcp", ID: "card-9",
		Args: json.RawMessage(`{}`)})
	if resp["pending"] != true || len(rt.st.pendingDialogues) != 1 {
		t.Fatalf("park: %v", resp)
	}
	p := rt.st.pendingDialogues[0]
	mirrored, ok := rt.holder.cards.Get(p.ID)
	if !ok {
		t.Fatal("card not mirrored into holder store")
	}
	if mirrored.Hash != p.phoneHash || mirrored.Hash == "" ||
		!mirrored.ExpiresAt.Equal(p.expires) ||
		mirrored.Cmd != "pause" {
		t.Fatalf("mirror pin/expiry: %+v vs hash=%s expires=%v",
			mirrored, p.phoneHash, p.expires)
	}
	// holder gate accepts the pinned hash before expiry,
	// refuses a wrong one and a post-expiry answer
	if _, err := rt.holder.cards.ValidateAnswer(p.ID,
		"wrong", time.Now()); err == nil {
		t.Fatal("wrong hash must refuse")
	}
	if _, err := rt.holder.cards.ValidateAnswer(p.ID,
		p.phoneHash, p.expires.Add(time.Second)); err == nil {
		t.Fatal("post-expiry answer must refuse")
	}
	// interaction pause mirrors into holder expiry
	rt.pauseDialogue(map[string]any{"id": p.ID, "paused": true})
	if got, _ := rt.holder.cards.Get(p.ID); !got.Paused {
		t.Fatalf("holder pause mirror: %+v", got)
	}
	rt.pauseDialogue(map[string]any{"id": p.ID, "paused": false})
	if got, _ := rt.holder.cards.Get(p.ID); got.Paused {
		t.Fatalf("holder resume mirror: %+v", got)
	}
	// answering settles the mirror; it cannot resurrect
	rt.apply(Cmd{Cmd: "dialogue-answer", Args: json.RawMessage(
		`{"id":"` + p.ID + `","decision":"no"}`)})
	if _, ok := rt.holder.cards.Get(p.ID); ok {
		t.Fatal("resolved card still in holder store")
	}
	if err := rt.holder.cards.Park(mirrored); err == nil {
		t.Fatal("resolved card resurrected in holder store")
	}
}

func TestHolderOffCardParkNoMirrorNoPanic(t *testing.T) {
	rt := holderTestRuntime(t, false)
	_, resp := rt.apply(Cmd{Cmd: "pause", Origin: "mcp", ID: "card-1",
		Args: json.RawMessage(`{}`)})
	if resp["pending"] != true {
		t.Fatalf("park default: %v", resp)
	}
	p := rt.st.pendingDialogues[0]
	rt.apply(Cmd{Cmd: "dialogue-answer", Args: json.RawMessage(
		`{"id":"` + p.ID + `","decision":"no"}`)})
	if len(rt.st.pendingDialogues) != 0 {
		t.Fatal("default answer path changed")
	}
}
