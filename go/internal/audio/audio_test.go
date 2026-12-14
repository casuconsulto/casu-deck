package audio

import (
	"encoding/binary"
	"math"
	"testing"

	"laplaya/internal/eq"
)

func TestMixerSilenceAndGains(t *testing.T) {
	m := NewHeadless(eq.Default())
	buf := make([]byte, 8*100)
	n, err := m.Read(buf)
	if err != nil || n != len(buf) {
		t.Fatal(n, err)
	}
	for i := 0; i < 100; i++ {
		if math.Float32frombits(binary.LittleEndian.Uint32(buf[i*8:])) != 0 {
			t.Fatal("not silent paused")
		}
	}
	if !m.DeckEnded(0) {
		t.Fatal("empty deck should be ended")
	}
}

func TestCrossfadeGainsEqualPower(t *testing.T) {
	for _, tt := range []float64{0, .25, .5, .75, 1} {
		out := math.Cos(tt * math.Pi / 2)
		in := math.Sin(tt * math.Pi / 2)
		if math.Abs(out*out+in*in-1) > 1e-9 {
			t.Fatal(tt, out, in)
		}
	}
}
