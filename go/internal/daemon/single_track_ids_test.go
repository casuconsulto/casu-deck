package daemon

// oz dec 18 15:29 cst: library window always sends the
// multi-select shape track_ids[], even for one selected
// track. direct mode handled len==1, stream mode answered
// "track_id required" and cast mode "unknown track" --
// every single play from the library failed outside
// direct mode.

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestStreamSingleTrackIDsPlayAndQueue(t *testing.T) {
	rt := stationRuntime(t)
	rt.st.mode = "stream"
	var actions []string
	rt.stationPoster = func(body map[string]any) (int, map[string]any, error) {
		actions = append(actions, body["action"].(string))
		return 202, map[string]any{"ok": true}, nil
	}
	_, resp := rt.applyExec(Cmd{Cmd: "play-track",
		Args: json.RawMessage(`{"track_ids":["suno:b"]}`)})
	if resp["ok"] != true {
		t.Fatalf("stream single play-track: %v", resp)
	}
	applyNextEvent(t, rt)
	_, resp = rt.applyExec(Cmd{Cmd: "queue",
		Args: json.RawMessage(`{"track_ids":["suno:b"],"next":true}`)})
	if resp["ok"] != true {
		t.Fatalf("stream single queue: %v", resp)
	}
	applyNextEvent(t, rt)
	if len(actions) != 2 || actions[0] != "play-track" ||
		actions[1] != "queue-next" {
		t.Fatalf("intents: %v", actions)
	}
	// genuinely unknown single id: named + resync kicked
	_, resp = rt.applyExec(Cmd{Cmd: "queue",
		Args: json.RawMessage(`{"track_ids":["suno:new"]}`)})
	if resp["ok"] != false ||
		!strings.Contains(resp["error"].(string), "suno:new") ||
		!rt.st.libraryLoading {
		t.Fatalf("unknown queue id: %v loading=%v",
			resp, rt.st.libraryLoading)
	}
}

func TestCastSingleTrackIDsPlay(t *testing.T) {
	rt := stationRuntime(t)
	rt.st.mode = "cast"
	// known single id via track_ids: lands in queue, casts
	// from it (cast itself async-fails offline, fine --
	// the intercept must not refuse as unknown).
	_, resp := rt.applyExec(Cmd{Cmd: "play-track",
		Args: json.RawMessage(`{"track_ids":["suno:b"]}`)})
	if resp["ok"] != true {
		t.Fatalf("cast single play-track: %v", resp)
	}
	if rt.st.index < 0 || rt.st.queue[rt.st.index].ID != "suno:b" {
		t.Fatalf("cast index/queue: %d %+v", rt.st.index, rt.st.queue)
	}
	// unknown: error names the id, library resync kicked
	_, resp = rt.applyExec(Cmd{Cmd: "play-track",
		Args: json.RawMessage(`{"track_ids":["suno:new"]}`)})
	if resp["ok"] != false ||
		!strings.Contains(resp["error"].(string), "suno:new") ||
		!rt.st.libraryLoading {
		t.Fatalf("cast unknown id: %v loading=%v",
			resp, rt.st.libraryLoading)
	}
}
