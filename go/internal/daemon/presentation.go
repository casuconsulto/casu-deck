package daemon

// approval presentation tiers (oz dec 16 2026 22:37 cst:
// approval cards never pop, the queue gets forgotten, the
// bar status line is not notable). every parked card carries
// presentation metadata: queue | toast | card.
//
//   queue  approvals queue + persistent badge only
//   toast  + windows system toast, click opens the queue
//          with this card selected
//   card   + modal card window pops (desktop surface
//          honors focus/fullscreen config), click on the
//          toast opens the card
//
// the proposer sets the tier (args.presentation on a gated
// command, presentation on __dialogue/__hub args); the
// daemon assigns a floor by class and the proposer may
// raise the tier, never lower it below the floor. floors:
// hub.lifecycle / exec / grant-adjacent at least toast,
// destructive / send-as-oz card. no proposer value =
// [approval] presentation_default (toast), dialogues
// default card (they always popped). an invalid proposer
// value is ignored and logged, never silently honored --
// and it can never talk a floored class down.

import (
	"encoding/json"
	"strings"
)

const (
	presentQueue = "queue"
	presentToast = "toast"
	presentCard  = "card"
)

func presentRank(tier string) int {
	switch tier {
	case presentQueue:
		return 0
	case presentToast:
		return 1
	case presentCard:
		return 2
	}
	return -1
}

func validTier(tier string) bool { return presentRank(tier) >= 0 }

// presentationFloor: daemon-assigned minimum tier from the
// held command + its classes alone. class prefixes cover
// future module namespaces (exec.*, grant.*, send.*,
// destructive.*) before those commands exist here.
func presentationFloor(cmd string, classes []string) string {
	switch cmd {
	case "queue-clear", "playlist-save":
		// destructive-ish: clears/overwrites oz state
		return presentCard
	}
	floor := presentQueue
	for _, class := range classes {
		switch {
		case class == "hub.lifecycle" ||
			strings.HasPrefix(class, "exec") ||
			strings.HasPrefix(class, "grant") ||
			strings.HasPrefix(class, "module"):
			if presentRank(floor) < presentRank(presentToast) {
				floor = presentToast
			}
		case strings.HasPrefix(class, "destructive") ||
			strings.HasPrefix(class, "send"):
			return presentCard
		}
	}
	return floor
}

// proposerTier reads args.presentation off the held
// command args. ok=false when absent or not a tier.
func proposerTier(args json.RawMessage) (string, bool) {
	var a struct {
		Presentation string `json:"presentation"`
	}
	if len(args) == 0 || json.Unmarshal(args, &a) != nil {
		return "", false
	}
	tier := strings.ToLower(strings.TrimSpace(a.Presentation))
	if !validTier(tier) {
		return "", false
	}
	return tier, true
}

// resolvePresentation: max(proposer or default, floor).
// source names where the winning value came from, for
// audit/log honesty.
func (rt *runtime) resolvePresentation(c Cmd, kind string) (tier, source string) {
	classes := approvalClasses(c.Cmd)
	floor := presentationFloor(c.Cmd, classes)
	tier, source = rt.cfg.ApprovalPresentationDefaultEffective(), "default"
	if kind == "dialogue" {
		tier, source = presentCard, "dialogue-default"
	}
	if proposed, ok := proposerTier(c.Args); ok {
		tier, source = proposed, "proposer"
	}
	if presentRank(tier) < presentRank(floor) {
		return floor, "floor:" + floor
	}
	return tier, source
}
