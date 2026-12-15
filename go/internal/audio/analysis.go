package audio

// analysis tap (oz dec 15 2026): visualizers + the parametric
// eq background. the eq background must show the actual output
// -- post-eq, responsive as nodes move -- not the input, so
// the mixer captures both sides of the eq chain every frame:
// pre (summed decks x master, before biquads) and post (what
// oto actually plays). clients poll the `analysis` verb; the
// fft runs on request, never in the audio callback.
//
// shape: 4096-point hann fft @48k (85ms window, 11.7hz bins --
// low end readable on the eq), folded to log bands 20hz-20khz.
// db is sine-referenced: a full-scale sine reads 0db in its
// band. floor -90db. scope is trigger-stabilized stereo post;
// waveform is min/max peaks over the tap ring.

import (
	"math"
	"sync"
)

const (
	tapFrames       = 16384 // ~341ms @48k
	fftSize         = 4096
	AnalysisDbFloor = -90.0
	AnalysisFreqMin = 20.0
	AnalysisFreqMax = 20000.0
	DefaultBands    = 128
)

// tap is a stereo pre/post ring written from Mixer.Read (audio
// goroutine) and read by Analysis (daemon main loop). own mutex:
// capture is 4 float writes + index, never blocks meaningfully.
type tap struct {
	mu   sync.Mutex
	pre  [tapFrames][2]float32
	post [tapFrames][2]float32
	pos  int   // next write index
	seq  int64 // frames captured, monotonic
}

func (t *tap) capture(preL, preR, postL, postR float64) {
	t.mu.Lock()
	t.pre[t.pos] = [2]float32{float32(preL), float32(preR)}
	t.post[t.pos] = [2]float32{float32(postL), float32(postR)}
	t.pos = (t.pos + 1) % tapFrames
	t.seq++
	t.mu.Unlock()
}

// snapshot returns the last n frames oldest-first from one side.
func (t *tap) snapshot(post bool, n int) [][2]float32 {
	if n > tapFrames {
		n = tapFrames
	}
	out := make([][2]float32, n)
	t.mu.Lock()
	defer t.mu.Unlock()
	src := &t.pre
	if post {
		src = &t.post
	}
	start := (t.pos - n + tapFrames*2) % tapFrames
	for i := 0; i < n; i++ {
		out[i] = src[(start+i)%tapFrames]
	}
	return out
}

func (t *tap) sequence() int64 {
	t.mu.Lock()
	defer t.mu.Unlock()
	return t.seq
}

// Analysis is one visualizer frame, json-ready.
type Analysis struct {
	Seq        int64     `json:"seq"`
	SampleRate int       `json:"sample_rate"`
	Bands      int       `json:"bands"`
	FreqMin    float64   `json:"freq_min"`
	FreqMax    float64   `json:"freq_max"`
	DbFloor    float64   `json:"db_floor"`
	PreDb      []float64 `json:"pre_db"`
	PostDb     []float64 `json:"post_db"`
	ScopeL     []float64 `json:"scope_l"`
	ScopeR     []float64 `json:"scope_r"`
	WaveMin    []float64 `json:"wave_min"`
	WaveMax    []float64 `json:"wave_max"`
	RmsL       float64   `json:"rms_l"`
	RmsR       float64   `json:"rms_r"`
	PeakL      float64   `json:"peak_l"`
	PeakR      float64   `json:"peak_r"`
}

// BandCenterFreq: log-spaced band centers, 20hz..20khz. the wpf
// side mirrors this (Laplaya.Core Analysis.BandCenterFreq) so
// spectrum x positions line up with eq node x positions.
func BandCenterFreq(band, bands int) float64 {
	if bands <= 1 {
		return AnalysisFreqMin
	}
	ratio := float64(band) / float64(bands-1)
	return AnalysisFreqMin * math.Pow(AnalysisFreqMax/AnalysisFreqMin, ratio)
}

func clampBands(bands int) int {
	if bands <= 0 {
		return DefaultBands
	}
	if bands < 16 {
		return 16
	}
	if bands > 256 {
		return 256
	}
	return bands
}

// spectrumDb folds fft magnitudes into log bands (peak per band:
// FL-style background shows where energy hits, averaging would
// bury narrow peaks between wide high bands).
func spectrumDb(frames [][2]float32, bands int) []float64 {
	re := make([]float64, fftSize)
	im := make([]float64, fftSize)
	// last fftSize frames, mono mix, hann window
	start := len(frames) - fftSize
	if start < 0 {
		start = 0
	}
	for i := 0; i < fftSize && start+i < len(frames); i++ {
		f := frames[start+i]
		mono := (float64(f[0]) + float64(f[1])) / 2
		w := 0.5 - 0.5*math.Cos(2*math.Pi*float64(i)/float64(fftSize-1))
		re[i] = mono * w
	}
	fft(re, im)
	out := make([]float64, bands)
	for b := range out {
		out[b] = AnalysisDbFloor
	}
	binHz := float64(SampleRate) / fftSize
	// hann coherent gain 0.5, sine splits into two sidebands:
	// peak magnitude for amplitude A is A*fftSize/4.
	norm := float64(fftSize) / 4
	for bin := 1; bin < fftSize/2; bin++ {
		freq := float64(bin) * binHz
		if freq < AnalysisFreqMin*0.8 || freq > AnalysisFreqMax*1.25 {
			continue
		}
		ratio := math.Log(freq/AnalysisFreqMin) /
			math.Log(AnalysisFreqMax/AnalysisFreqMin)
		band := int(math.Round(ratio * float64(bands-1)))
		if band < 0 {
			band = 0
		}
		if band >= bands {
			band = bands - 1
		}
		mag := math.Hypot(re[bin], im[bin]) / norm
		db := AnalysisDbFloor
		if mag > 0 {
			db = 20 * math.Log10(mag)
		}
		if db > out[band] {
			out[band] = db
		}
	}
	for b := range out {
		out[b] = round1(math.Max(AnalysisDbFloor, math.Min(6, out[b])))
	}
	return out
}

// fft: iterative radix-2 cooley-tukey, in place. len(re) must
// be a power of two (fftSize). no deps for 60 lines.
func fft(re, im []float64) {
	n := len(re)
	for i, j := 1, 0; i < n; i++ {
		bit := n >> 1
		for ; j&bit != 0; bit >>= 1 {
			j &^= bit
		}
		j |= bit
		if i < j {
			re[i], re[j] = re[j], re[i]
			im[i], im[j] = im[j], im[i]
		}
	}
	for size := 2; size <= n; size <<= 1 {
		half := size / 2
		ang := -2 * math.Pi / float64(size)
		wr, wi := math.Cos(ang), math.Sin(ang)
		for base := 0; base < n; base += size {
			cr, ci := 1.0, 0.0
			for k := 0; k < half; k++ {
				ur, ui := re[base+k], im[base+k]
				vr := re[base+k+half]*cr - im[base+k+half]*ci
				vi := re[base+k+half]*ci + im[base+k+half]*cr
				re[base+k], im[base+k] = ur+vr, ui+vi
				re[base+k+half], im[base+k+half] = ur-vr, ui-vi
				cr, ci = cr*wr-ci*wi, cr*wi+ci*wr
			}
		}
	}
}

// scopeTrace: last ~1024 post frames, rising-zero-crossing
// triggered on the mono mix so the trace stands still, decimated
// to points per channel.
func scopeTrace(frames [][2]float32, points int) ([]float64, []float64) {
	if points <= 0 {
		points = 512
	}
	if points > 1024 {
		points = 1024
	}
	window := 1024
	if len(frames) < window {
		window = len(frames)
	}
	seg := frames[len(frames)-window:]
	// trigger: first rising zero crossing in the first half
	trig := 0
	for i := 1; i < window/2; i++ {
		prev := (float64(seg[i-1][0]) + float64(seg[i-1][1])) / 2
		cur := (float64(seg[i][0]) + float64(seg[i][1])) / 2
		if prev < 0 && cur >= 0 {
			trig = i
			break
		}
	}
	seg = seg[trig:]
	l := make([]float64, points)
	r := make([]float64, points)
	for i := 0; i < points; i++ {
		idx := i * len(seg) / points
		if idx >= len(seg) {
			idx = len(seg) - 1
		}
		if idx < 0 {
			break
		}
		l[i] = round3(float64(seg[idx][0]))
		r[i] = round3(float64(seg[idx][1]))
	}
	return l, r
}

// waveformPeaks: min/max of the mono post mix over the whole
// ring (~341ms), columns buckets.
func waveformPeaks(frames [][2]float32, columns int) ([]float64, []float64) {
	if columns <= 0 {
		columns = 256
	}
	if columns > 512 {
		columns = 512
	}
	mins := make([]float64, columns)
	maxs := make([]float64, columns)
	for c := 0; c < columns; c++ {
		lo := c * len(frames) / columns
		hi := (c + 1) * len(frames) / columns
		if hi <= lo {
			hi = lo + 1
		}
		mn, mx := 0.0, 0.0
		for i := lo; i < hi && i < len(frames); i++ {
			v := (float64(frames[i][0]) + float64(frames[i][1])) / 2
			if v < mn {
				mn = v
			}
			if v > mx {
				mx = v
			}
		}
		mins[c] = round3(mn)
		maxs[c] = round3(mx)
	}
	return mins, maxs
}

func levels(frames [][2]float32) (rmsL, rmsR, peakL, peakR float64) {
	// last 2048 frames (~43ms): meter ballistics live client-side
	start := len(frames) - 2048
	if start < 0 {
		start = 0
	}
	var sumL, sumR float64
	n := 0
	for _, f := range frames[start:] {
		l, r := float64(f[0]), float64(f[1])
		sumL += l * l
		sumR += r * r
		if math.Abs(l) > peakL {
			peakL = math.Abs(l)
		}
		if math.Abs(r) > peakR {
			peakR = math.Abs(r)
		}
		n++
	}
	if n > 0 {
		rmsL = math.Sqrt(sumL / float64(n))
		rmsR = math.Sqrt(sumR / float64(n))
	}
	return round3(rmsL), round3(rmsR), round3(peakL), round3(peakR)
}

func round1(v float64) float64 { return math.Round(v*10) / 10 }
func round3(v float64) float64 { return math.Round(v*1000) / 1000 }

// Analysis computes one frame. bands<=0 = DefaultBands.
// scopePoints<=0 = 512. safe from any goroutine.
func (m *Mixer) Analysis(bands, scopePoints int) Analysis {
	bands = clampBands(bands)
	pre := m.tap.snapshot(false, fftSize)
	post := m.tap.snapshot(true, tapFrames)
	scopeL, scopeR := scopeTrace(post, scopePoints)
	waveMin, waveMax := waveformPeaks(post, 256)
	rmsL, rmsR, peakL, peakR := levels(post)
	return Analysis{
		Seq:        m.tap.sequence(),
		SampleRate: SampleRate,
		Bands:      bands,
		FreqMin:    AnalysisFreqMin,
		FreqMax:    AnalysisFreqMax,
		DbFloor:    AnalysisDbFloor,
		PreDb:      spectrumDb(pre, bands),
		PostDb:     spectrumDb(post, bands),
		ScopeL:     scopeL,
		ScopeR:     scopeR,
		WaveMin:    waveMin,
		WaveMax:    waveMax,
		RmsL:       rmsL,
		RmsR:       rmsR,
		PeakL:      peakL,
		PeakR:      peakR,
	}
}

// Gains exposes deck gains for the mixer readout.
func (m *Mixer) Gains() [2]float64 {
	m.mu.Lock()
	defer m.mu.Unlock()
	return m.gains
}
