// Package audio: two-deck mixer, oto/v3 output + go-mp3 decode.
// choice rationale (vs malgo/miniaudio cgo): oto v3 windows via
// purego (no cgo, cross-compiles CGO_ENABLED=0), linux pulse/alsa;
// go-mp3 pure go. library is all mp3; flac/ogg unsupported here
// (rust/symphonia played more formats -- documented limit).
//
// streaming (oz dec 14 2026: "it downloads the mp3 files locally
// to play them instead of streaming"): decks decode progressive
// http bodies, never a downloaded file. a producer goroutine per
// deck decodes ahead into a bounded PCM buffer (~4s); the oto
// callback only consumes, so network stalls become silence +
// buffering state, never a blocked audio thread. seek restarts
// the stream with an http range request at the estimated byte
// offset (content-length/duration; exact for cbr, approximate
// vbr), decoder resyncs on the next frame header. local files
// stream through the same deck shape.
//
// go-mp3 trap: if the source implements io.Seeker, NewDecoder
// scans every frame header first -- i.e. downloads the whole
// file before playing. sources are always wrapped non-seeker.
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

// decode-ahead buffer: 8192 PCM bytes = 2048 stereo frames
// (~46ms at 44.1k); 96 chunks ~ 4.4s / 768KB per deck. producer
// blocks when full, which back-pressures the http body read.
const (
	chunkBytes   = 8192
	bufferChunks = 96
)

// streamOpenTimeout bounds opener + first-frame decode; a server
// that sends headers then hangs must not wedge a deck forever.
var streamOpenTimeout = 20 * time.Second

// Opener opens a media source at a compressed byte offset
// (0 = start). http openers send Range: bytes=<offset>-;
// local openers seek the file. returns total compressed length
// (-1 unknown) for seek offset estimation.
type Opener func(byteOffset int64) (io.ReadCloser, int64, error)

// nonSeeker hides io.Seeker so go-mp3 decodes progressively
// instead of scanning the whole source for frame starts.
type nonSeeker struct {
	io.Reader
	io.Closer
}

type deck struct {
	open     Opener
	total    int64 // compressed bytes, -1 unknown
	duration float64
	rate     int

	chunks    chan []byte
	stop      chan struct{}
	closeOnce sync.Once
	buffering atomic.Bool
	buffered  atomic.Int64 // PCM bytes queued, approx
	ended     atomic.Bool
	prodErr   atomic.Value // error

	srcMu sync.Mutex
	src   io.ReadCloser

	// consumer state: oto callback thread only
	buf       []byte
	pos       int
	frac      float64
	cur, next [2]float64
	haveCur   bool
	nextValid bool
	srcEOF    bool
	frames    int64 // output frames produced
}

func (d *deck) setErr(err error) {
	select {
	case <-d.stop:
		// closed on purpose (stop/next/seek): not an error
	default:
		d.prodErr.Store(err)
	}
}

func (d *deck) err() error {
	if v := d.prodErr.Load(); v != nil {
		return v.(error)
	}
	return nil
}

func (d *deck) close() {
	d.closeOnce.Do(func() {
		close(d.stop)
		d.srcMu.Lock()
		if d.src != nil {
			d.src.Close() // unblocks producer decode/read
		}
		d.srcMu.Unlock()
	})
}

// produce decodes ahead into the bounded chunk buffer. skipBytes
// of PCM are discarded first (seek fallback when byte offset
// cannot be estimated). network stalls block here, never in the
// audio callback.
func (d *deck) produce(dec *mp3.Decoder, skipBytes int64) {
	defer close(d.chunks)
	for {
		b := make([]byte, chunkBytes)
		n, err := dec.Read(b)
		if n > 0 {
			chunk := b[:n]
			if skipBytes > 0 {
				if int64(len(chunk)) <= skipBytes {
					skipBytes -= int64(len(chunk))
					chunk = nil
				} else {
					chunk = chunk[skipBytes:]
					skipBytes = 0
				}
			}
			if len(chunk) > 0 {
				d.buffered.Add(int64(len(chunk)))
				select {
				case d.chunks <- chunk:
				case <-d.stop:
					return
				}
			}
		}
		if err != nil {
			if err != io.EOF {
				d.setErr(err)
			}
			return
		}
		if n == 0 {
			return
		}
	}
}

type frameState int

const (
	frameOK frameState = iota
	frameUnderrun
	frameEOF
)

// readFrame: one stereo int16 frame, non-blocking. underrun =
// producer has not delivered yet (network slow), eof = drained.
func (d *deck) readFrame() ([2]float64, frameState) {
	for d.pos+4 > len(d.buf) {
		select {
		case chunk, ok := <-d.chunks:
			if !ok {
				return [2]float64{}, frameEOF
			}
			d.buffered.Add(-int64(len(chunk)))
			d.buf = append(d.buf[d.pos:], chunk...)
			d.pos = 0
		default:
			return [2]float64{}, frameUnderrun
		}
	}
	l := float64(int16(binary.LittleEndian.Uint16(d.buf[d.pos:]))) / 32768
	r := float64(int16(binary.LittleEndian.Uint16(d.buf[d.pos+2:]))) / 32768
	d.pos += 4
	return [2]float64{l, r}, frameOK
}

// nextFrame resampled to SampleRate. false = silence this tick
// (buffering underrun, or ended; DeckEnded distinguishes).
func (d *deck) nextFrame() ([2]float64, bool) {
	if d.ended.Load() {
		return [2]float64{}, false
	}
	if !d.haveCur {
		c, st := d.readFrame()
		switch st {
		case frameUnderrun:
			d.buffering.Store(true)
			return [2]float64{}, false
		case frameEOF:
			d.ended.Store(true)
			d.buffering.Store(false)
			return [2]float64{}, false
		}
		d.cur, d.haveCur, d.frac, d.nextValid = c, true, 0, false
	}
	if !d.nextValid && !d.srcEOF {
		n, st := d.readFrame()
		switch st {
		case frameOK:
			d.next, d.nextValid = n, true
		case frameEOF:
			d.srcEOF = true
		case frameUnderrun:
			d.buffering.Store(true)
			return [2]float64{}, false
		}
	}
	next := d.cur
	if d.nextValid {
		next = d.next
	}
	out := [2]float64{
		d.cur[0] + (next[0]-d.cur[0])*d.frac,
		d.cur[1] + (next[1]-d.cur[1])*d.frac,
	}
	d.frac += float64(d.rate) / SampleRate
	for d.frac >= 1 {
		d.frac--
		if d.nextValid {
			d.cur, d.nextValid = d.next, false
		} else if d.srcEOF {
			d.haveCur = false
			d.ended.Store(true)
			break
		}
		n, st := d.readFrame()
		switch st {
		case frameOK:
			d.next, d.nextValid = n, true
		case frameEOF:
			d.srcEOF = true
		case frameUnderrun:
			if d.frac >= 1 {
				d.frac = 0.999 // refill next tick, no extrapolation
			}
			goto done
		}
	}
done:
	d.buffering.Store(false)
	d.frames++
	return out, true
}

// openDeck opens source at byteOffset and starts the producer.
// bounded by streamOpenTimeout (opener + first frame).
func openDeck(open Opener, duration float64, byteOffset int64, skipSecs float64) (*deck, error) {
	type result struct {
		d   *deck
		err error
	}
	ch := make(chan result, 1)
	go func() {
		rc, total, err := open(byteOffset)
		if err != nil {
			ch <- result{nil, err}
			return
		}
		dec, err := mp3.NewDecoder(nonSeeker{rc, rc})
		if err != nil {
			rc.Close()
			ch <- result{nil, err}
			return
		}
		d := &deck{
			open: open, total: total, duration: duration,
			rate: dec.SampleRate(), chunks: make(chan []byte, bufferChunks),
			stop: make(chan struct{}), src: rc,
		}
		d.buffering.Store(true)
		skip := int64(skipSecs * float64(d.rate) * 4)
		go d.produce(dec, skip)
		ch <- result{d, nil}
	}()
	select {
	case r := <-ch:
		return r.d, r.err
	case <-time.After(streamOpenTimeout):
		go func() {
			if r := <-ch; r.d != nil {
				r.d.close()
			}
		}()
		return nil, fmt.Errorf("stream open timed out after %s", streamOpenTimeout)
	}
}

// Stream is a prepared (opened, buffering) deck not yet installed.
type Stream struct{ d *deck }

// Duration seconds as known at open (0 unknown).
func (s *Stream) Duration() float64 { return s.d.duration }

// Close abandons a prepared stream never installed.
func (s *Stream) Close() { s.d.close() }

// OpenStream opens a streaming deck at the start. playback can
// begin as soon as the first frame decoded; the producer buffers
// ahead from there. duration (seconds, 0 unknown) enables
// range-restart seek offset estimation.
func OpenStream(open Opener, duration float64) (*Stream, error) {
	d, err := openDeck(open, duration, 0, 0)
	if err != nil {
		return nil, err
	}
	return &Stream{d}, nil
}

// FileOpener streams a local file from a byte offset.
func FileOpener(path string) Opener {
	return func(byteOffset int64) (io.ReadCloser, int64, error) {
		f, err := os.Open(path)
		if err != nil {
			return nil, -1, err
		}
		fi, err := f.Stat()
		if err != nil {
			f.Close()
			return nil, -1, err
		}
		if byteOffset > 0 {
			if _, err := f.Seek(byteOffset, io.SeekStart); err != nil {
				f.Close()
				return nil, -1, err
			}
		}
		return nonSeeker{f, f}, fi.Size(), nil
	}
}

// PrepareFile: local file deck. duration probed by frame scan
// (local disk, headers only) so seek offsets estimate well;
// playback itself streams through the same producer buffer.
func PrepareFile(path string) (*Stream, float64, error) {
	dur := 0.0
	if f, err := os.Open(path); err == nil {
		if dec, err := mp3.NewDecoder(f); err == nil && dec.Length() > 0 {
			dur = float64(dec.Length()) / 4 / float64(dec.SampleRate())
		}
		f.Close()
	}
	s, err := OpenStream(FileOpener(path), dur)
	return s, dur, err
}

type Mixer struct {
	mu      sync.Mutex
	decks   [2]*deck
	gains   [2]float64
	seeking [2]bool
	seekGen [2]int
	seekErr [2]error
	playing bool
	volume  float64
	muted   bool
	eq      *eq.Chain
	tap     tap // analysis ring: pre/post-eq frames (analysis.go)
	ctx     *oto.Context
	player  *oto.Player
}

func New(eqState eq.State) (*Mixer, error) {
	m := &Mixer{volume: 0.8, gains: [2]float64{1, 0}, eq: eq.NewChain(SampleRate, eqState)}
	// small buffers (oz dec 14 2026: volume change felt delayed):
	// oto defaults queue ~0.5s of already-mixed audio in the
	// player plus the device default, so gain/eq changes sat
	// behind stale samples. 60ms device + ~42ms player keeps
	// control latency near-instant; Read never blocks (silence
	// on underrun), so small buffers can't stall the device.
	ctx, ready, err := oto.NewContext(&oto.NewContextOptions{
		SampleRate: SampleRate, ChannelCount: 2, Format: oto.FormatFloat32LE,
		BufferSize: 60 * time.Millisecond,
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
	m.player.SetBufferSize(16384) // ~42ms stereo f32 @48k
	m.player.Play()
	return m, nil
}

// Headless mixer for tests (no oto context).
func NewHeadless(eqState eq.State) *Mixer {
	return &Mixer{volume: 0.8, gains: [2]float64{1, 0}, eq: eq.NewChain(SampleRate, eqState)}
}

func (m *Mixer) EQ() *eq.Chain { return m.eq }

// Install prepared stream as deck i, closing the previous deck.
func (m *Mixer) Install(i int, s *Stream) {
	m.mu.Lock()
	old := m.decks[i]
	m.decks[i] = s.d
	m.seeking[i] = false
	m.seekGen[i]++
	m.mu.Unlock()
	if old != nil {
		old.close()
	}
}

// Load deck i from local file. returns duration seconds.
func (m *Mixer) Load(i int, path string) (float64, error) {
	s, dur, err := PrepareFile(path)
	if err != nil {
		return 0, err
	}
	m.Install(i, s)
	return dur, nil
}

func (m *Mixer) StopDeck(i int) {
	m.mu.Lock()
	old := m.decks[i]
	m.decks[i] = nil
	m.gains[i] = 0
	m.seeking[i] = false
	m.seekGen[i]++
	m.mu.Unlock()
	if old != nil {
		old.close()
	}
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

// Seek restarts deck i's stream at seconds via range request
// (async: network never blocks the caller or audio callback).
// old deck keeps its place until the new stream's first frame is
// ready; output is silence + Buffering meanwhile. on failure the
// old deck resumes and TakeSeekError reports why.
func (m *Mixer) Seek(i int, seconds float64) {
	if seconds < 0 {
		seconds = 0
	}
	m.mu.Lock()
	d := m.decks[i]
	if d == nil {
		m.mu.Unlock()
		return
	}
	m.seekGen[i]++
	gen := m.seekGen[i]
	m.seeking[i] = true
	m.mu.Unlock()

	var offset int64
	skip := 0.0
	if d.total > 0 && d.duration > 0 {
		offset = int64(seconds / d.duration * float64(d.total))
		if offset >= d.total {
			offset = d.total - 1
		}
	} else {
		// no length/duration to estimate from: restart at 0 and
		// discard decoded PCM up to the target (correct, slower)
		skip = seconds
	}
	go func() {
		nd, err := openDeck(d.open, d.duration, offset, skip)
		m.mu.Lock()
		if gen != m.seekGen[i] {
			m.mu.Unlock()
			if nd != nil {
				nd.close()
			}
			return
		}
		m.seeking[i] = false
		if err != nil {
			m.seekErr[i] = err
			m.mu.Unlock()
			return
		}
		old := m.decks[i]
		m.decks[i] = nd
		m.mu.Unlock()
		if old != nil && old != nd {
			old.close()
		}
	}()
}

// TakeSeekError returns and clears the last async seek failure.
func (m *Mixer) TakeSeekError(i int) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	err := m.seekErr[i]
	m.seekErr[i] = nil
	return err
}

// Buffering: deck i is waiting on the network (initial buffer,
// underrun, or seek restart). daemon freezes position meanwhile.
func (m *Mixer) Buffering(i int) bool {
	m.mu.Lock()
	d, seeking := m.decks[i], m.seeking[i]
	m.mu.Unlock()
	if seeking {
		return true
	}
	return d != nil && !d.ended.Load() && d.buffering.Load()
}

// BufferedSecs: decoded PCM buffered ahead on deck i.
func (m *Mixer) BufferedSecs(i int) float64 {
	m.mu.Lock()
	d := m.decks[i]
	m.mu.Unlock()
	if d == nil || d.rate == 0 {
		return 0
	}
	return float64(d.buffered.Load()) / 4 / float64(d.rate)
}

func (m *Mixer) DeckEnded(i int) bool {
	m.mu.Lock()
	defer m.mu.Unlock()
	d := m.decks[i]
	return d == nil || d.ended.Load()
}

// DeckError: producer failure (network drop, decode error) once
// the deck has drained/ended. nil on clean EOF.
func (m *Mixer) DeckError(i int) error {
	m.mu.Lock()
	d := m.decks[i]
	m.mu.Unlock()
	if d == nil {
		return nil
	}
	return d.err()
}

// Read implements io.Reader for oto: float32 LE stereo.
// never blocks on network: underrun decks contribute silence.
func (m *Mixer) Read(p []byte) (int, error) {
	frames := len(p) / 8
	m.mu.Lock()
	playing, vol, muted, gains := m.playing, m.volume, m.muted, m.gains
	decks, seeking := m.decks, m.seeking
	m.mu.Unlock()
	master := vol
	if muted || !playing {
		master = 0
	}
	for i := 0; i < frames; i++ {
		var l, r float64
		if playing {
			for di, d := range decks {
				if d == nil || gains[di] == 0 || seeking[di] {
					continue
				}
				f, ok := d.nextFrame()
				if ok {
					l += f[0] * gains[di]
					r += f[1] * gains[di]
				}
			}
			preL, preR := l*master, r*master
			l, r = m.eq.ProcessFrame(preL, preR)
			// analysis tap: eq background reads post (actual
			// output, moves as nodes move), visualizers may
			// compare pre. capture outside playing too via
			// the zero frames below so meters decay.
			m.tap.capture(preL, preR, l, r)
		} else {
			m.tap.capture(0, 0, 0, 0)
		}
		binary.LittleEndian.PutUint32(p[i*8:], math.Float32bits(float32(l)))
		binary.LittleEndian.PutUint32(p[i*8+4:], math.Float32bits(float32(r)))
	}
	return frames * 8, nil
}
