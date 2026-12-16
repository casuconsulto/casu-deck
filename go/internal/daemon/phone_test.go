package daemon

// phone approvals, daemon side (docs/phone-approvals.md):
// parked cards post live to the relay, every resolution
// posts resolved, __phone_answer/__phone_pause (mcp origin
// only, hash-bound) resolve through the desktop core with
// via=phone, first answer wins.

import (
	"encoding/json"
	"strings"
	"testing"
	"time"

	"laplaya/internal/config"
)

type phonePost struct {
	path string
	body map[string]any
}

type phoneHarness struct {
	*dialogueHarness
	posts []phonePost
}

func newPhoneHarness(t *testing.T) *phoneHarness {
	t.Helper()
	h := &phoneHarness{dialogueHarness: newDialogueHarness(t)}
	h.rt.phonePoster = func(path string, body map[string]any) {
		h.posts = append(h.posts, phonePost{path, body})
	}
	return h
}

func (h *phoneHarness) postsTo(suffix string) []phonePost {
	var out []phonePost
	for _, p := range h.posts {
		if strings.HasSuffix(p.path, suffix) {
			out = append(out, p)
		}
	}
	return out
}

// liveHash returns the card_hash the relay (and so the
// phone) was shown for id.
func (h *phoneHarness) liveHash(t *testing.T, id string) string {
	t.Helper()
	for _, p := range h.postsTo("/live") {
		if p.path == "/cards/"+id+"/live" {
			hash, _ := p.body["card_hash"].(string)
			if hash == "" {
				t.Fatalf("live post without card_hash: %v", p.body)
			}
			return hash
		}
	}
	t.Fatalf("no live post for %s: %v", id, h.posts)
	return ""
}

func (h *phoneHarness) phoneAnswer(args string) map[string]any {
	_, resp := h.rt.apply(Cmd{Cmd: "__phone_answer",
		Args: []byte(args), Origin: "mcp", ID: "phone-1"})
	return resp
}

func (h *phoneHarness) phonePause(args string) map[string]any {
	_, resp := h.rt.apply(Cmd{Cmd: "__phone_pause",
		Args: []byte(args), Origin: "mcp", ID: "phone-2"})
	return resp
}

func answerArgs(id, hash, decision string) string {
	b, _ := json.Marshal(map[string]any{
		"card_id": id, "card_hash": hash, "decision": decision})
	return string(b)
}

func TestCardHashVectorAndStable(t *testing.T) {
	// vector computed independently: sha256 hex of
	// {"body":"an mcp agent wants to: pause playback",
	// "expires_at":"2026-12-16T23:30:00.000Z","fields":
	// [{"id":"decision","label":"approve?","required":true,
	// "type":"yes-no-other"}],"id":"cmd-1","kind":"approval",
	// "policy":"ask:180","title":"mcp request: pause"}
	p := &pendingDialogue{
		ID: "cmd-1", Kind: "approval",
		Title: "mcp request: pause",
		Body:  "an mcp agent wants to: pause playback",
		Fields: []dialogueField{{ID: "decision",
			Label: "approve?", Type: "yes-no-other",
			Required: true}},
		Policy: "ask:180", ExpiresAt: "2026-12-16T23:30:00.000Z",
	}
	const want = "4eb7402e1f0dcfd5b01ef7cf01003aec543fc72bc2c04a78a2959a79b17eef1f"
	if got := cardHash(p); got != want {
		t.Fatalf("cardHash vector: got %s want %s", got, want)
	}
	if cardHash(p) != want {
		t.Fatal("cardHash not stable across calls")
	}
	// dialogue: policy "" hashes as empty string, not absent
	d := *p
	d.Kind = "dialogue"
	d.Policy = ""
	d.Fields = []dialogueField{{ID: "note", Label: "note?",
		Type: "text"}}
	const wantDialogue = "df9c548c6ba8878fb530a856064484af95f621accdf86da6775f8596789f912d"
	if got := cardHash(&d); got != wantDialogue {
		t.Fatalf("dialogue cardHash: got %s want %s", got, wantDialogue)
	}
	// any rendered-content change changes the hash
	d.Body += "!"
	if cardHash(&d) == wantDialogue {
		t.Fatal("cardHash must bind body content")
	}
}

func TestPhoneLivePostOnHoldAndDialogue(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	live := h.postsTo("/live")
	if len(live) != 1 || live[0].path != "/cards/cmd-1/live" {
		t.Fatalf("live posts: %v", h.posts)
	}
	p := h.rt.st.pendingDialogues[0]
	b := live[0].body
	if b["kind"] != "approval" || b["title"] != p.Title ||
		b["body"] != p.Body || b["expires_at"] != p.ExpiresAt ||
		b["policy"] != p.Policy ||
		b["approval_class"] != p.Class ||
		b["card_hash"] != p.phoneHash ||
		b["card_hash"] != cardHash(p) ||
		b["approve_url"] != config.DefaultPhoneApproveURL {
		t.Fatalf("live body wrong: %v (card %+v)", b, p)
	}
	if fields, ok := b["fields"].([]dialogueField); !ok ||
		len(fields) != 1 || fields[0].ID != "decision" {
		t.Fatalf("live fields wrong: %v", b["fields"])
	}
	if !strings.HasPrefix(p.Policy, "ask:") {
		t.Fatalf("policy wire form: %q", p.Policy)
	}

	h.mcp("__dialogue", "cmd-2", `{"title":"pick","body":"b",`+
		`"fields":[{"id":"note","label":"note?","type":"text"}]}`)
	live = h.postsTo("/live")
	if len(live) != 2 || live[1].path != "/cards/cmd-2/live" ||
		live[1].body["kind"] != "dialogue" ||
		live[1].body["policy"] != "" ||
		live[1].body["approval_class"] != "" {
		t.Fatalf("dialogue live post: %v", live)
	}
	// always/refused commands never become cards, never post
	h.cfg.ApprovalAutoApprove = []string{"volume"}
	h.mcp("volume", "cmd-3", `{"level":0.5}`)
	h.mcp("shutdown", "cmd-4", `{}`)
	if len(h.postsTo("/live")) != 2 {
		t.Fatalf("non-card commands must not post live: %v", h.posts)
	}
}

func TestPhoneResolvedOnDesktopAnswer(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	h.answer(`{"id":"cmd-1","decision":"no","via":"keybind"}`)
	res := h.postsTo("/resolved")
	if len(res) != 1 || res[0].path != "/cards/cmd-1/resolved" ||
		res[0].body["via"] != "keybind" ||
		res[0].body["decision"] != "no" {
		t.Fatalf("resolved post: %v", h.posts)
	}
	// desktop default via is wpf
	h.rt.st.playing = true
	h.mcp("pause", "cmd-2", `{}`)
	h.answer(`{"id":"cmd-2","decision":"yes"}`)
	res = h.postsTo("/resolved")
	if len(res) != 2 || res[1].body["via"] != "wpf" ||
		res[1].body["decision"] != "yes" {
		t.Fatalf("resolved post wpf: %v", res)
	}
}

func TestPhoneResolvedOnVetoLapseAndTimeout(t *testing.T) {
	h := newPhoneHarness(t)
	h.cfg.ApprovalPolicies = map[string]string{"pause": "veto:30"}
	h.mcp("pause", "cmd-1", `{}`)
	p := h.rt.st.pendingDialogues[0]
	p.expires = time.Now().Add(-time.Second)
	h.rt.expireDialogues(time.Now())
	if h.rt.st.playing {
		t.Fatal("veto lapse must execute")
	}
	res := h.postsTo("/resolved")
	if len(res) != 1 || res[0].body["via"] != "veto-window" ||
		res[0].body["decision"] != "auto-approved" {
		t.Fatalf("veto resolved post: %v", h.posts)
	}

	h2 := newPhoneHarness(t)
	h2.mcp("pause", "cmd-2", `{}`)
	h2.rt.st.pendingDialogues[0].expires =
		time.Now().Add(-time.Second)
	h2.rt.expireDialogues(time.Now())
	if !h2.rt.st.playing {
		t.Fatal("ask timeout must not execute")
	}
	res = h2.postsTo("/resolved")
	if len(res) != 1 || res[0].body["via"] != "timeout" ||
		res[0].body["decision"] != "timeout" {
		t.Fatalf("timeout resolved post: %v", h2.posts)
	}
}

func TestPhoneAnswerApprovalExecutesAndReplayRefused(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	hash := h.liveHash(t, "cmd-1")
	resp := h.phoneAnswer(answerArgs("cmd-1", hash, "yes"))
	if resp["ok"] != true || resp["executed"] != true ||
		h.rt.st.playing {
		t.Fatalf("phone yes must execute: %v playing=%v",
			resp, h.rt.st.playing)
	}
	if len(h.results) != 1 ||
		h.results[0]["answered_via"] != "phone" ||
		h.results[0]["decision"] != "yes" {
		t.Fatalf("result via phone: %v", h.results)
	}
	found := false
	for _, e := range h.rt.st.auditTail {
		if e["event"] == "approved" && e["via"] == "phone" {
			found = true
		}
	}
	if !found {
		t.Fatalf("audit must record via=phone: %v", h.rt.st.auditTail)
	}
	res := h.postsTo("/resolved")
	if len(res) != 1 || res[0].body["via"] != "phone" ||
		res[0].body["decision"] != "yes" {
		t.Fatalf("phone resolved post: %v", h.posts)
	}
	// replay: no pending card, refused, nothing re-executes
	resp = h.phoneAnswer(answerArgs("cmd-1", hash, "yes"))
	if resp["ok"] != false || len(h.results) != 1 {
		t.Fatalf("replayed phone answer must refuse: %v", resp)
	}
	// desktop losing the race likewise finds nothing
	if resp := h.answer(
		`{"id":"cmd-1","decision":"no"}`); resp["ok"] != false {
		t.Fatalf("desktop answer after phone must refuse: %v", resp)
	}
}

func TestPhoneAnswerOtherAndDialogueAnswers(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	b, _ := json.Marshal(map[string]any{
		"card_id": "cmd-1", "card_hash": h.liveHash(t, "cmd-1"),
		"decision": "other", "other_kind": "yes-and",
		"text": "then something quiet"})
	resp := h.phoneAnswer(string(b))
	if resp["ok"] != true || resp["executed"] != true ||
		h.results[0]["other_kind"] != "yes-and" ||
		h.results[0]["text"] != "then something quiet" ||
		h.results[0]["answered_via"] != "phone" {
		t.Fatalf("phone other/yes-and: %v %v", resp, h.results)
	}

	h.mcp("__dialogue", "cmd-2", `{"title":"pick","body":"b",`+
		`"fields":[{"id":"note","label":"note?","type":"text"},`+
		`{"id":"mood","label":"mood?","type":"choice",`+
		`"options":["calm","loud"]}]}`)
	b, _ = json.Marshal(map[string]any{
		"card_id": "cmd-2", "card_hash": h.liveHash(t, "cmd-2"),
		"answers": map[string]any{"note": "hi", "mood": "calm"}})
	resp = h.phoneAnswer(string(b))
	if resp["ok"] != true || len(h.results) != 2 {
		t.Fatalf("phone dialogue answer: %v", resp)
	}
	r := h.results[1]
	answers, _ := r["answers"].(map[string]any)
	if r["decision"] != "yes" || r["answered_via"] != "phone" ||
		answers["note"] != "hi" || answers["mood"] != "calm" {
		t.Fatalf("dialogue result: %v", r)
	}
}

func TestPhoneAnswerHashMismatchRefused(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	resp := h.phoneAnswer(answerArgs("cmd-1",
		strings.Repeat("0", 64), "yes"))
	if resp["ok"] != false || !h.rt.st.playing ||
		len(h.rt.st.pendingDialogues) != 1 ||
		len(h.results) != 0 {
		t.Fatalf("hash mismatch must refuse, card pending: %v", resp)
	}
	found := false
	for _, e := range h.rt.st.auditTail {
		if e["event"] == "denied" && e["via"] == "phone" &&
			e["cmd"] == "__phone_answer" {
			found = true
		}
	}
	if !found {
		t.Fatalf("mismatch must audit: %v", h.rt.st.auditTail)
	}
	// the real hash still answers after a refused attempt
	resp = h.phoneAnswer(answerArgs("cmd-1",
		h.liveHash(t, "cmd-1"), "no"))
	if resp["ok"] != true {
		t.Fatalf("correct hash after mismatch: %v", resp)
	}
}

func TestPhoneAnswerExpiredRefused(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	hash := h.liveHash(t, "cmd-1")
	// deadline passed, tick has not resolved it yet
	h.rt.st.pendingDialogues[0].expires =
		time.Now().Add(-time.Second)
	resp := h.phoneAnswer(answerArgs("cmd-1", hash, "yes"))
	if resp["ok"] != false || !h.rt.st.playing ||
		len(h.results) != 0 {
		t.Fatalf("expired card phone answer must refuse: %v", resp)
	}
	// tick still owns the timeout resolution + resolved post
	h.rt.expireDialogues(time.Now())
	if len(h.results) != 1 ||
		h.results[0]["decision"] != "timeout" ||
		len(h.postsTo("/resolved")) != 1 {
		t.Fatalf("timeout after refused phone answer: %v %v",
			h.results, h.posts)
	}
}

func TestPhonePauseAndAnswerAfterResume(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	hash := h.liveHash(t, "cmd-1")
	resp := h.phonePause(`{"card_id":"cmd-1","paused":true}`)
	p := h.rt.st.pendingDialogues[0]
	if resp["ok"] != true || !p.Paused {
		t.Fatalf("phone pause: %v", resp)
	}
	// paused never expires, however far the clock runs
	h.rt.expireDialogues(time.Now().Add(time.Hour))
	if len(h.rt.st.pendingDialogues) != 1 {
		t.Fatal("paused card must not expire")
	}
	resp = h.phonePause(`{"card_id":"cmd-1","paused":false}`)
	if resp["ok"] != true || p.Paused {
		t.Fatalf("phone resume: %v", resp)
	}
	// resume moved expires_at; the hash the phone was shown
	// (pinned at park) must still answer -- the phone's own
	// focus-pause must not invalidate its answer.
	resp = h.phoneAnswer(answerArgs("cmd-1", hash, "yes"))
	if resp["ok"] != true || h.rt.st.playing {
		t.Fatalf("phone answer after pause/resume: %v", resp)
	}

	// dialogue pause is an honest ok:false
	h.mcp("__dialogue", "cmd-2", `{"title":"t","body":"b",`+
		`"fields":[{"id":"note","label":"n?","type":"text"}]}`)
	resp = h.phonePause(`{"card_id":"cmd-2","paused":true}`)
	if resp["ok"] != false {
		t.Fatalf("dialogue phone pause must refuse: %v", resp)
	}
}

func TestPhonePushOffNoPostsAnswerRefused(t *testing.T) {
	h := newPhoneHarness(t)
	h.cfg.ApprovalPhonePush = false
	h.cfg.ApprovalPhonePushSet = true
	h.mcp("pause", "cmd-1", `{}`)
	if len(h.posts) != 0 {
		t.Fatalf("phone_push off must post nothing: %v", h.posts)
	}
	p := h.rt.st.pendingDialogues[0]
	resp := h.phoneAnswer(answerArgs("cmd-1", p.phoneHash, "yes"))
	if resp["ok"] != false || !h.rt.st.playing ||
		len(h.rt.st.pendingDialogues) != 1 {
		t.Fatalf("phone answer with push off must refuse: %v", resp)
	}
	resp = h.phonePause(`{"card_id":"cmd-1","paused":true}`)
	if resp["ok"] != false || p.Paused {
		t.Fatalf("phone pause with push off must refuse: %v", resp)
	}
	// desktop behavior identical, still no posts
	resp = h.answer(`{"id":"cmd-1","decision":"yes","via":"wpf"}`)
	if resp["ok"] != true || h.rt.st.playing || len(h.posts) != 0 {
		t.Fatalf("desktop with push off: %v posts=%v", resp, h.posts)
	}
}

func TestPhoneVerbsOriginRefused(t *testing.T) {
	h := newPhoneHarness(t)
	h.mcp("pause", "cmd-1", `{}`)
	hash := h.liveHash(t, "cmd-1")
	for _, origin := range []string{"", "local", "remote"} {
		_, resp := h.rt.apply(Cmd{Cmd: "__phone_answer",
			Args:   []byte(answerArgs("cmd-1", hash, "yes")),
			Origin: origin})
		if resp["ok"] != false {
			t.Fatalf("origin %q phone answer must refuse: %v",
				origin, resp)
		}
		_, resp = h.rt.apply(Cmd{Cmd: "__phone_pause",
			Args:   []byte(`{"card_id":"cmd-1","paused":true}`),
			Origin: origin})
		if resp["ok"] != false {
			t.Fatalf("origin %q phone pause must refuse: %v",
				origin, resp)
		}
	}
	if !h.rt.st.playing || len(h.rt.st.pendingDialogues) != 1 ||
		h.rt.st.pendingDialogues[0].Paused {
		t.Fatal("refused phone verbs must not touch the card")
	}
}
