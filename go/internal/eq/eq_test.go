package eq

import (
	"encoding/json"
	"math"
	"testing"
)

func TestGraphicBandsMatchWeb(t *testing.T) {
	f3 := BandFreqs(3)
	if math.Abs(f3[0]-63.2) > 1 || math.Abs(f3[2]-6324) > 10 {
		t.Fatal(f3)
	}
	f31 := BandFreqs(31)
	if f31[0] < 20 || f31[0] > 25 || f31[30] < 17000 || f31[30] > 18500 {
		t.Fatal(f31[0], f31[30])
	}
	if math.Abs(BandQ(10)-1.42) > 0.05 {
		t.Fatal(BandQ(10))
	}
}

func TestEqV2RoundtripBypass(t *testing.T) {
	raw := `{"v":2,"on":true,"mode":"parametric","gain":-3,"graphic":{"count":10,"gains":[0,0,0,0,0,0,0,0,0,0]},"parametric":{"filters":[{"type":"peaking","freq":1000,"q":1,"gain":6}]}}`
	var s State
	if err := json.Unmarshal([]byte(raw), &s); err != nil {
		t.Fatal(err)
	}
	if len(s.Specs()) != 1 {
		t.Fatal(s.Specs())
	}
	s.On = false
	if len(s.Specs()) != 0 {
		t.Fatal("bypass")
	}
}

func TestPeakingBoosts(t *testing.T) {
	b := NewBiquad(FilterSpec{Kind: "peaking", Freq: 1000, Q: 1, Gain: 12}, 44100)
	peak := 0.0
	for i := 0; i < 4410; i++ {
		x := math.Sin(2 * math.Pi * 1000 * float64(i) / 44100)
		peak = math.Max(peak, math.Abs(b.Process(x, 0)))
	}
	if peak <= 2 {
		t.Fatal(peak)
	}
}

func TestParametricOffAndBogusType(t *testing.T) {
	raw := `{"v":2,"on":true,"mode":"parametric","parametric":{"filters":[
		{"type":"peaking","freq":1000,"q":1,"gain":6,"off":true},
		{"type":"bogus","freq":500,"q":1,"gain":3},
		{"type":"lowpass","freq":8000,"q":0.707,"gain":0}]}}`
	var s State
	if err := json.Unmarshal([]byte(raw), &s); err != nil {
		t.Fatal(err)
	}
	s = s.Sanitized()
	specs := s.Specs()
	if len(specs) != 2 {
		t.Fatal("off band must be skipped", specs)
	}
	if specs[0].Kind != "peaking" {
		t.Fatal("bogus type must sanitize to peaking", specs[0])
	}
	// off round-trips, absent stays absent
	out, _ := json.Marshal(s)
	var back State
	if err := json.Unmarshal(out, &back); err != nil {
		t.Fatal(err)
	}
	if !back.Parametric.Filters[0].Off || back.Parametric.Filters[1].Off {
		t.Fatal("off roundtrip", string(out))
	}
}
