// Package audio: two-deck mixer, oto/v3 output + go-mp3 decode.
// choice rationale (vs malgo/miniaudio cgo): oto v3 windows via
// purego (no cgo, cross-compiles CGO_ENABLED=0), linux pulse/alsa;
// go-mp3 pure go. library is all mp3; flac/ogg unsupported here
// (rust/symphonia played more formats -- documented limit).
// decks decode cached files (seek reliable), linear-resampled to
// 48k, equal-power crossfade gains, master volume/mute, eq chain
// post-mix (web order: decks -> master -> eq -> destination).
package audio

import (
	"encoding/binary"
	"fmt"
	"io"
	"math"
	"os"
	"sync"
	"sync/atomic"
	"time"

	"github.com/ebitengine/oto/v3"
	"github.com/hajimehoshi/go-mp3"
	"laplaya/internal/eq"
)

const SampleRate = 48000

type deck struct {
	file    *os.File
	dec     *mp3.Decoder
	rate    int
	buf     []byte
	pos     int // byte pos in buf
	frac    float64
	cur     [2]float64
	next    [2]float64
	haveCur bool
	ended   bool
	frames  int64 // output frames consumed
}

func (d *deck) readFrame() ([2]float64, bool) {
	// one stereo int16 frame from decoder
	for d.pos+4 > len(d.buf) {
		if d.ended {
			return [2]float64{}, false
		}
		b := make([]byte, 8192)
		n, err := d.dec.Read(b)
		if n == 0 {
			d.ended = true
			return [2]float64{}, false
		}
		d.buf = append(d.buf[d.pos:], b[:n]...)
		d.pos = 0
		if err == io.EOF {
			// remaining bytes still valid; mark after drain via n==0 next
		}
	}
	l := float64(int16(binary.LittleEndian.Uint16(d.buf[d.pos:]))) / 32768
	r := float64(int16(binary.LittleEndian.Uint16(d.buf[d.pos+2:]))) / 32768
	d.pos += 4
	return [2]float64{l, r}, true
}

// nextFrame resampled to SampleRate.
func (d *deck) nextFrame() ([2]float64, bool) {
	if d.dec == nil {
		return [2]float64{}, false
	}
	if !d.haveCur {
		c, ok := d.readFrame()
		if !ok {
			return c, false
		}
		d.cur = c
		n, ok := d.readFrame()
		if !ok {
			d.next = c
		} else {
			d.next = n
		}
		d.haveCur = true
		d.frac = 0
	}
	out := [2]float64{
		d.cur[0] + (d.next[0]-d.cur[0])*d.frac,
		d.cur[1] + (d.next[1]-d.cur[1])*d.frac,
	}
	d.frac += float64(d.rate) / SampleRate
	for d.frac >= 1 {
		d.frac--
		d.cur = d.next
		n, ok := d.readFrame()
		if !ok {
			d.haveCur = false
			d.ended = true
			break
		}
		d.next = n
	}
	d.frames++
	return out, true
}

func (d *deck) seek(seconds float64) {
	if d.dec == nil {
		return
	}
	// go-mp3 Seek offset is PCM bytes; stereo int16 = 4/frame
	off := int64(seconds*float64(d.rate)) * 4
	_, _ = d.dec.Seek(off, io.SeekStart)
	d.buf, d.pos, d.haveCur, d.ended = nil, 0, false, false
	d.frames = int64(seconds * SampleRate)
}

type Mixer struct {
	mu      sync.Mutex
	decks   [2]*deck
	gains   [2]float64
	playing bool
	volume  float64
	muted   bool
	eq      *eq.Chain
	ctx     *oto.Context
	player  *oto.Player
}

func New(eqState eq.State) (*Mixer, error) {
	m := &Mixer{volume: 0.8, gains: [2]float64{1, 0}, eq: eq.NewChain(SampleRate, eqState)}
	ctx, ready, err := oto.NewContext(&oto.NewContextOptions{
		SampleRate: SampleRate, ChannelCount: 2, Format: oto.FormatFloat32LE,
	})
	if err != nil {
		return nil, err
	}
	// bounded: a hung audio device must not wedge daemon startup
	// (oz dec 13 2026 freezing). daemon degrades to headless.
	select {
	case <-ready:
	case <-time.After(10 * time.Second):
		return nil, fmt.Errorf("audio device not ready in 10s")
	}
	m.ctx = ctx
	m.player = ctx.NewPlayer(m)
	m.player.Play()
	return m, nil
}

// Headless mixer for tests (no oto context).
func NewHeadless(eqState eq.State) *Mixer {
	return &Mixer{volume: 0.8, gains: [2]float64{1, 0}, eq: eq.NewChain(SampleRate, eqState)}
}

func (m *Mixer) EQ() *eq.Chain { return m.eq }

// Load deck i from cached file. returns duration seconds.
func (m *Mixer) Load(i int, path string) (float64, error) {
	f, err := os.Open(path)
	if err != nil {
		return 0, err
	}
	dec, err := mp3.NewDecoder(f)
	if err != nil {
		f.Close()
		return 0, err
	}
	m.mu.Lock()
	defer m.mu.Unlock()
	if old := m.decks[i]; old != nil && old.file != nil {
		old.file.Close()
	}
	m.decks[i] = &deck{file: f, dec: dec, rate: dec.SampleRate()}
	dur := 0.0
	if dec.Length() > 0 {
		dur = float64(dec.Length()) / 4 / float64(dec.SampleRate())
	}
	return dur, nil
}

func (m *Mixer) StopDeck(i int) {
	m.mu.Lock()
	defer m.mu.Unlock()
	if d := m.decks[i]; d != nil {
		if d.file != nil {
			d.file.Close()
		}
		m.decks[i] = nil
	}
	m.gains[i] = 0
}

func (m *Mixer) SetPlaying(p bool) {
	m.mu.Lock()
	m.playing = p
	m.mu.Unlock()
}

func (m *Mixer) SetVolume(v float64, muted bool) {
	m.mu.Lock()
	m.volume, m.muted = v, muted
	m.mu.Unlock()
}

func (m *Mixer) SetGains(g0, g1 float64) {
	m.mu.Lock()
	m.gains = [2]float64{g0, g1}
	m.mu.Unlock()
}

func (m *Mixer) Seek(i int, seconds float64) {
	m.mu.Lock()
	defer m.mu.Unlock()
	if d := m.decks[i]; d != nil {
		d.seek(seconds)
	}
}

func (m *Mixer) DeckEnded(i int) bool {
	m.mu.Lock()
	defer m.mu.Unlock()
	d := m.decks[i]
	return d == nil || d.ended
}

var _ = atomic.Bool{}

// Read implements io.Reader for oto: float32 LE stereo.
func (m *Mixer) Read(p []byte) (int, error) {
	frames := len(p) / 8
	m.mu.Lock()
	playing, vol, muted, gains := m.playing, m.volume, m.muted, m.gains
	decks := m.decks
	m.mu.Unlock()
	master := vol
	if muted || !playing {
		master = 0
	}
	for i := 0; i < frames; i++ {
		var l, r float64
		if playing {
			for di, d := range decks {
				if d == nil || gains[di] == 0 {
					continue
				}
				f, ok := d.nextFrame()
				if ok {
					l += f[0] * gains[di]
					r += f[1] * gains[di]
				}
			}
			l, r = m.eq.ProcessFrame(l*master, r*master)
		}
		binary.LittleEndian.PutUint32(p[i*8:], math.Float32bits(float32(l)))
		binary.LittleEndian.PutUint32(p[i*8+4:], math.Float32bits(float32(r)))
	}
	return frames * 8, nil
}
