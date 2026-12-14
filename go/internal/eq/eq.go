// Package eq: biquads realizing player eqV2 state
// {v:2,on,mode,gain,graphic:{count,gains},parametric:{filters}}.
// graphic bands log-spaced around 632hz, span widening with count,
// end shelves / inner peaking, q from spacing -- same math as web
// audio-engine.js and rust eq.rs. defaults off.
package eq

import (
	"math"
	"sync"
)

type FilterSpec struct {
	Kind string  `json:"type"`
	Freq float64 `json:"freq"`
	Q    float64 `json:"q"`
	Gain float64 `json:"gain"`
	// Off: per-band bypass (parametric editor). additive --
	// absent means enabled, web eqV2 states keep working.
	Off bool `json:"off,omitempty"`
}

type State struct {
	V       int     `json:"v"`
	On      bool    `json:"on"`
	Mode    string  `json:"mode"`
	Gain    float64 `json:"gain"`
	Graphic struct {
		Count int       `json:"count"`
		Gains []float64 `json:"gains"`
	} `json:"graphic"`
	Parametric struct {
		Filters []FilterSpec `json:"filters"`
	} `json:"parametric"`
}

func Default() State {
	var s State
	s.V, s.Mode = 2, "graphic"
	s.Graphic.Count = 10
	s.Graphic.Gains = make([]float64, 10)
	s.Parametric.Filters = []FilterSpec{
		{"highpass", 30, 0.707, 0, false},
		{"lowshelf", 120, 0.707, 0, false},
		{"peaking", 400, 1, 0, false},
		{"peaking", 1000, 1, 0, false},
		{"peaking", 3000, 1, 0, false},
		{"highshelf", 8000, 0.707, 0, false},
		{"lowpass", 18000, 0.707, 0, false},
	}
	return s
}

func clamp(v, lo, hi float64) float64 { return math.Min(hi, math.Max(lo, v)) }

func BandFreqs(n int) []float64 {
	if n < 1 {
		n = 1
	}
	if n > 64 {
		n = 64
	}
	if n == 1 {
		return []float64{1000}
	}
	center := math.Sqrt(20 * 20000)
	decades := 3 * (1 - 1/float64(n))
	lo := center / math.Pow(10, decades/2)
	out := make([]float64, n)
	for i := range out {
		out[i] = lo * math.Pow(10, decades*float64(i)/float64(n-1))
	}
	return out
}

func BandQ(n int) float64 {
	if n < 2 {
		return 0.9
	}
	bw := (3 * (1 - 1/float64(n)) / float64(n-1)) * math.Log2(10)
	p := math.Pow(2, bw)
	return clamp(math.Sqrt(p)/(p-1), 0.3, 12)
}

func (s State) Sanitized() State {
	if s.Mode != "parametric" {
		s.Mode = "graphic"
	}
	s.Gain = clamp(s.Gain, -12, 12)
	if s.Graphic.Count < 1 {
		s.Graphic.Count = 1
	}
	if s.Graphic.Count > 64 {
		s.Graphic.Count = 64
	}
	for len(s.Graphic.Gains) < s.Graphic.Count {
		s.Graphic.Gains = append(s.Graphic.Gains, 0)
	}
	s.Graphic.Gains = s.Graphic.Gains[:s.Graphic.Count]
	for i := range s.Graphic.Gains {
		s.Graphic.Gains[i] = clamp(s.Graphic.Gains[i], -12, 12)
	}
	if len(s.Parametric.Filters) > 32 {
		s.Parametric.Filters = s.Parametric.Filters[:32]
	}
	for i := range s.Parametric.Filters {
		f := &s.Parametric.Filters[i]
		switch f.Kind {
		case "peaking", "lowshelf", "highshelf", "lowpass",
			"highpass", "bandpass", "notch":
		default:
			f.Kind = "peaking"
		}
		f.Freq = clamp(f.Freq, 20, 20000)
		f.Q = clamp(f.Q, 0.1, 18)
		f.Gain = clamp(f.Gain, -18, 18)
	}
	return s
}

func (s State) Specs() []FilterSpec {
	if !s.On {
		return nil
	}
	if s.Mode == "parametric" {
		out := make([]FilterSpec, 0, len(s.Parametric.Filters))
		for _, f := range s.Parametric.Filters {
			if !f.Off {
				out = append(out, f)
			}
		}
		return out
	}
	freqs := BandFreqs(s.Graphic.Count)
	q := BandQ(s.Graphic.Count)
	out := make([]FilterSpec, len(freqs))
	for i, f := range freqs {
		kind := "peaking"
		switch {
		case s.Graphic.Count == 1:
		case i == 0:
			kind = "lowshelf"
		case i == len(freqs)-1:
			kind = "highshelf"
		}
		qq := q
		if kind != "peaking" {
			qq = 0.707
		}
		g := 0.0
		if i < len(s.Graphic.Gains) {
			g = s.Graphic.Gains[i]
		}
		out[i] = FilterSpec{Kind: kind, Freq: f, Q: qq, Gain: g}
	}
	return out
}

// Biquad: rbj, direct form i, per-channel state.
type Biquad struct {
	b0, b1, b2, a1, a2 float64
	x1, x2, y1, y2     [2]float64
}

func NewBiquad(spec FilterSpec, sampleRate float64) Biquad {
	a := math.Pow(10, spec.Gain/40)
	w := 2 * math.Pi * spec.Freq / sampleRate
	sin, cos := math.Sin(w), math.Cos(w)
	alpha := sin / (2 * spec.Q)
	var b0, b1, b2, a0, a1, a2 float64
	switch spec.Kind {
	case "lowshelf":
		t := 2 * math.Sqrt(a) * alpha
		b0 = a * ((a + 1) - (a-1)*cos + t)
		b1 = 2 * a * ((a - 1) - (a+1)*cos)
		b2 = a * ((a + 1) - (a-1)*cos - t)
		a0 = (a + 1) + (a-1)*cos + t
		a1 = -2 * ((a - 1) + (a+1)*cos)
		a2 = (a + 1) + (a-1)*cos - t
	case "highshelf":
		t := 2 * math.Sqrt(a) * alpha
		b0 = a * ((a + 1) + (a-1)*cos + t)
		b1 = -2 * a * ((a - 1) + (a+1)*cos)
		b2 = a * ((a + 1) + (a-1)*cos - t)
		a0 = (a + 1) - (a-1)*cos + t
		a1 = 2 * ((a - 1) - (a+1)*cos)
		a2 = (a + 1) - (a-1)*cos - t
	case "lowpass":
		b0, b1, b2 = (1-cos)/2, 1-cos, (1-cos)/2
		a0, a1, a2 = 1+alpha, -2*cos, 1-alpha
	case "highpass":
		b0, b1, b2 = (1+cos)/2, -(1 + cos), (1+cos)/2
		a0, a1, a2 = 1+alpha, -2*cos, 1-alpha
	case "bandpass":
		b0, b1, b2 = alpha, 0, -alpha
		a0, a1, a2 = 1+alpha, -2*cos, 1-alpha
	case "notch":
		b0, b1, b2 = 1, -2*cos, 1
		a0, a1, a2 = 1+alpha, -2*cos, 1-alpha
	default: // peaking
		b0, b1, b2 = 1+alpha*a, -2*cos, 1-alpha*a
		a0, a1, a2 = 1+alpha/a, -2*cos, 1-alpha/a
	}
	return Biquad{b0: b0 / a0, b1: b1 / a0, b2: b2 / a0, a1: a1 / a0, a2: a2 / a0}
}

func (b *Biquad) Process(x float64, ch int) float64 {
	y := b.b0*x + b.b1*b.x1[ch] + b.b2*b.x2[ch] - b.a1*b.y1[ch] - b.a2*b.y2[ch]
	b.x2[ch], b.x1[ch] = b.x1[ch], x
	b.y2[ch], b.y1[ch] = b.y1[ch], y
	return y
}

// Chain applies live state to stereo frames; rebuilds on change.
type Chain struct {
	mu      sync.Mutex
	state   State
	version int
	built   int
	chain   []Biquad
	preamp  float64
	rate    float64
}

func NewChain(rate float64, initial State) *Chain {
	return &Chain{state: initial.Sanitized(), rate: rate, preamp: 1}
}

func (c *Chain) Set(s State) {
	c.mu.Lock()
	c.state = s.Sanitized()
	c.version++
	c.mu.Unlock()
}

func (c *Chain) State() State {
	c.mu.Lock()
	defer c.mu.Unlock()
	return c.state
}

// ProcessFrame in place; called from audio pull goroutine only
// for chain state, Set may race via mutex snapshot.
func (c *Chain) ProcessFrame(l, r float64) (float64, float64) {
	c.mu.Lock()
	if c.built != c.version {
		c.built = c.version
		specs := c.state.Specs()
		c.chain = make([]Biquad, len(specs))
		for i, s := range specs {
			c.chain[i] = NewBiquad(s, c.rate)
		}
		c.preamp = math.Pow(10, c.state.Gain/20)
		if !c.state.On {
			c.chain = nil
			c.preamp = 1
		}
	}
	chain, pre := c.chain, c.preamp
	c.mu.Unlock()
	l, r = l*pre, r*pre
	for i := range chain {
		l = chain[i].Process(l, 0)
		r = chain[i].Process(r, 1)
	}
	// write back filter state
	c.mu.Lock()
	if c.built == c.version {
		c.chain = chain
	}
	c.mu.Unlock()
	return clamp(l, -1, 1), clamp(r, -1, 1)
}
