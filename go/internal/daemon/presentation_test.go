package daemon

import (
	"encoding/json"
	"testing"
)

// presentation tiers (oz dec 16 22:37 cst): proposer sets,
// daemon floor by class, raise-only below the floor never.

func TestPresentationResolve(t *testing.T) {
	h := newDialogueHarness(t)
	cases := []struct {
		cmd, kind, args, want, source string
	}{
		// default toast for approvals, card for dialogues
		{"pause", "approval", `{}`, presentToast, "default"},
		{"__dialogue", "dialogue", `{}`, presentCard, "dialogue-default"},
		// proposer raises and lowers within the floor
		{"pause", "approval", `{"presentation":"card"}`, presentCard, "proposer"},
		{"pause", "approval", `{"presentation":"queue"}`, presentQueue, "proposer"},
		// lifecycle floor toast: queue talked up, card honored
		{"hub-update", "approval", `{"presentation":"queue"}`, presentToast, "floor:toast"},
		{"hub-update", "approval", `{}`, presentToast, "default"},
		{"hub-reload", "approval", `{"presentation":"card"}`, presentCard, "proposer"},
		// destructive floor card
		{"queue-clear", "approval", `{"presentation":"toast"}`, presentCard, "floor:card"},
		{"playlist-save", "approval", `{}`, presentCard, "floor:card"},
		// invalid proposer value ignored, default stands
		{"pause", "approval", `{"presentation":"scream"}`, presentToast, "default"},
		{"pause", "approval", `{"presentation":3}`, presentToast, "default"},
		// case/space tolerant
		{"pause", "approval", `{"presentation":" Card "}`, presentCard, "proposer"},
	}
	for _, c := range cases {
		tier, source := h.rt.resolvePresentation(
			Cmd{Cmd: c.cmd, Args: json.RawMessage(c.args)}, c.kind)
		if tier != c.want || source != c.source {
			t.Errorf("%s %s %s = %s/%s want %s/%s",
				c.cmd, c.kind, c.args, tier, source, c.want, c.source)
		}
	}
}

func TestPresentationFloorClasses(t *testing.T) {
	cases := []struct {
		classes []string
		want    string
	}{
		{[]string{"hub.update", "hub.lifecycle", "hub"}, presentToast},
		{[]string{"exec.shell", "exec"}, presentToast},
		{[]string{"grant.filesystem", "grant"}, presentToast},
		{[]string{"module.install", "module"}, presentToast},
		{[]string{"send.irc", "send"}, presentCard},
		{[]string{"destructive.delete", "destructive"}, presentCard},
		{[]string{"player.transport", "player"}, presentQueue},
		{nil, presentQueue},
	}
	for _, c := range cases {
		if got := presentationFloor("whatever", c.classes); got != c.want {
			t.Errorf("floor(%v) = %s want %s", c.classes, got, c.want)
		}
	}
}

func TestPresentationConfigDefault(t *testing.T) {
	h := newDialogueHarness(t)
	h.rt.cfg.ApprovalPresentationDefault = "queue"
	tier, _ := h.rt.resolvePresentation(Cmd{Cmd: "pause"}, "approval")
	if tier != presentQueue {
		t.Fatalf("config default queue: got %s", tier)
	}
	// floor still beats a queue default
	tier, source := h.rt.resolvePresentation(
		Cmd{Cmd: "hub-update"}, "approval")
	if tier != presentToast || source != "floor:toast" {
		t.Fatalf("floor over config default: %s/%s", tier, source)
	}
	h.rt.cfg.ApprovalPresentationDefault = "bogus"
	tier, _ = h.rt.resolvePresentation(Cmd{Cmd: "pause"}, "approval")
	if tier != presentToast {
		t.Fatalf("invalid config default falls to toast: got %s", tier)
	}
}
