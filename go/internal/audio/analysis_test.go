package audio

import (
	"math"
	"testing"

	"laplaya/internal/eq"
)

func feedSine(m *Mixer, freq, preAmp, postAmp float64, frames int) {
	for i := 0; i < frames; i++ {
		s := math.Sin(2 * math.Pi * freq * float64(i) / SampleRate)
		m.tap.capture(s*preAmp, s*preAmp, s*postAmp, s*postAmp)
	}
}

func peakBand(db []float64) int {
	best := 0
	for i, v := range db {
		if v > db[best] {
			best = i
		}
	}
	return best
}

func TestAnalysisSinePeakBand(t *testing.T) {
	m := NewHeadless(eq.State{})
	feedSine(m, 1000, 0.5, 0.5, tapFrames)
	a := m.Analysis(128, 512)
	if len(a.PostDb) != 128 || len(a.PreDb) != 128 {
		t.Fatalf("bands: pre %d post %d", len(a.PreDb), len(a.PostDb))
	}
	peak := peakBand(a.PostDb)
	center := BandCenterFreq(peak, 128)
	if center < 800 || center > 1250 {
		t.Fatalf("1khz sine peaked at band %d (%.0fhz)", peak, center)
	}
	// 0.5 amplitude sine = -6db sine-referenced
	if a.PostDb[peak] < -9 || a.PostDb[peak] > -3 {
		t.Fatalf("peak db %.1f, want about -6", a.PostDb[peak])
	}
	if len(a.ScopeL) != 512 || len(a.WaveMin) != 256 {
		t.Fatalf("scope %d wave %d", len(a.ScopeL), len(a.WaveMin))
	}
	if a.RmsL < 0.3 || a.RmsL > 0.4 || a.PeakL < 0.45 {
		t.Fatalf("levels rms %.3f peak %.3f", a.RmsL, a.PeakL)
	}
}

func TestAnalysisSilenceFloor(t *testing.T) {
	m := NewHeadless(eq.State{})
	a := m.Analysis(0, 0)
	for i, v := range a.PostDb {
		if v != AnalysisDbFloor {
			t.Fatalf("band %d = %.1f, want floor", i, v)
		}
	}
	if a.Bands != DefaultBands {
		t.Fatalf("default bands %d", a.Bands)
	}
}

// the eq background contract (oz dec 15): post-eq is the actual
// output. a boost must read hotter post than pre at that band.
func TestAnalysisPostHotterThanPreUnderBoost(t *testing.T) {
	m := NewHeadless(eq.State{})
	feedSine(m, 1000, 0.25, 1.0, tapFrames) // +12db post
	a := m.Analysis(128, 0)
	peak := peakBand(a.PostDb)
	if a.PostDb[peak]-a.PreDb[peak] < 9 {
		t.Fatalf("post %.1f pre %.1f, want ~12db apart",
			a.PostDb[peak], a.PreDb[peak])
	}
}

func TestAnalysisBandClampAndCenters(t *testing.T) {
	if clampBands(0) != DefaultBands || clampBands(4) != 16 ||
		clampBands(9999) != 256 {
		t.Fatal("clamp")
	}
	if BandCenterFreq(0, 128) != 20 ||
		math.Abs(BandCenterFreq(127, 128)-20000) > 1 {
		t.Fatal("centers endpoints")
	}
	prev := 0.0
	for b := 0; b < 128; b++ {
		f := BandCenterFreq(b, 128)
		if f <= prev {
			t.Fatalf("centers not increasing at %d", b)
		}
		prev = f
	}
}

func TestScopeTriggerStartsNearZeroRising(t *testing.T) {
	m := NewHeadless(eq.State{})
	feedSine(m, 440, 0.8, 0.8, tapFrames)
	a := m.Analysis(16, 512)
	if math.Abs(a.ScopeL[0]) > 0.15 {
		t.Fatalf("scope starts at %.3f, trigger failed", a.ScopeL[0])
	}
	// rising: early samples trend up
	if a.ScopeL[8] <= a.ScopeL[0] {
		t.Fatalf("scope not rising: %.3f -> %.3f", a.ScopeL[0], a.ScopeL[8])
	}
}
