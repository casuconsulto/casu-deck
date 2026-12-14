package audio

import (
	"bytes"
	"encoding/binary"
	"io"
	"math"
	"os"
	"sync"
	"testing"
	"time"

	"laplaya/internal/eq"
)

func tone(t *testing.T) []byte {
	t.Helper()
	b, err := os.ReadFile("testdata/tone.mp3") // 4s 440hz 64kbps
	if err != nil {
		t.Fatal(err)
	}
	return b
}

func bytesOpener(b []byte, offsets *[]int64, mu *sync.Mutex) Opener {
	return func(offset int64) (io.ReadCloser, int64, error) {
		if offsets != nil {
			mu.Lock()
			*offsets = append(*offsets, offset)
			mu.Unlock()
		}
		if offset >= int64(len(b)) {
			offset = int64(len(b)) - 1
		}
		// bytes.Reader is a Seeker: audio must hide it or go-mp3
		// scans the whole source before decoding
		return io.NopCloser(bytes.NewReader(b[offset:])), int64(len(b)), nil
	}
}

func nonzero(buf []byte) bool {
	for i := 0; i+8 <= len(buf); i += 8 {
		if math.Float32frombits(binary.LittleEndian.Uint32(buf[i:])) != 0 {
			return true
		}
	}
	return false
}

func waitFor(t *testing.T, what string, cond func() bool) {
	t.Helper()
	deadline := time.Now().Add(20 * time.Second)
	for time.Now().Before(deadline) {
		if cond() {
			return
		}
		time.Sleep(2 * time.Millisecond)
	}
	t.Fatal("timeout waiting for", what)
}

// playback starts from a partial body: open returns after the
// first frame while the rest is still on the wire.
func TestStreamPlaysBeforeBodyComplete(t *testing.T) {
	b := tone(t)
	pr, pw := io.Pipe()
	open := func(offset int64) (io.ReadCloser, int64, error) {
		return pr, int64(len(b)), nil
	}
	go pw.Write(b[:8192])
	s, err := OpenStream(open, 4)
	if err != nil {
		t.Fatal(err)
	}
	m := NewHeadless(eq.Default())
	m.Install(0, s)
	m.SetPlaying(true)
	buf := make([]byte, 8*4800)
	waitFor(t, "audio from partial body", func() bool {
		m.Read(buf)
		return nonzero(buf)
	})
	if m.DeckEnded(0) {
		t.Fatal("ended while body still open")
	}
	go func() { pw.Write(b[8192:]); pw.Close() }()
	waitFor(t, "deck end after body complete", func() bool {
		m.Read(buf)
		return m.DeckEnded(0)
	})
}

// stalled body: underrun = silence + buffering, then resumes.
func TestStreamUnderrunBuffering(t *testing.T) {
	b := tone(t)
	pr, pw := io.Pipe()
	open := func(offset int64) (io.ReadCloser, int64, error) {
		return pr, int64(len(b)), nil
	}
	go pw.Write(b[:669]) // id3 + 3 frames, then stall
	s, err := OpenStream(open, 4)
	if err != nil {
		t.Fatal(err)
	}
	m := NewHeadless(eq.Default())
	m.Install(0, s)
	m.SetPlaying(true)
	buf := make([]byte, 8*4800)
	waitFor(t, "initial audio", func() bool {
		m.Read(buf)
		return nonzero(buf)
	})
	waitFor(t, "buffering underrun", func() bool {
		m.Read(buf)
		return m.Buffering(0)
	})
	m.Read(buf)
	if nonzero(buf) {
		t.Fatal("underrun should be silence, not repeated frame buzz")
	}
	go func() { pw.Write(b[669:]); pw.Close() }()
	waitFor(t, "resume after stall", func() bool {
		m.Read(buf)
		return nonzero(buf) && !m.Buffering(0)
	})
	m.StopDeck(0)
}

// seek = range restart at estimated byte offset.
func TestSeekRangeRestart(t *testing.T) {
	b := tone(t)
	var mu sync.Mutex
	var offsets []int64
	s, err := OpenStream(bytesOpener(b, &offsets, &mu), 4)
	if err != nil {
		t.Fatal(err)
	}
	m := NewHeadless(eq.Default())
	m.Install(0, s)
	m.SetPlaying(true)
	m.Seek(0, 2)
	if !m.Buffering(0) {
		t.Fatal("seek should report buffering until restart lands")
	}
	buf := make([]byte, 8*4800)
	waitFor(t, "audio after seek", func() bool {
		m.Read(buf)
		return nonzero(buf)
	})
	mu.Lock()
	defer mu.Unlock()
	if len(offsets) != 2 || offsets[0] != 0 {
		t.Fatalf("offsets %v", offsets)
	}
	want := int64(len(b)) / 2
	if offsets[1] < want-2000 || offsets[1] > want+2000 {
		t.Fatalf("seek offset %d want ~%d", offsets[1], want)
	}
	if err := m.TakeSeekError(0); err != nil {
		t.Fatal(err)
	}
	m.StopDeck(0)
}

// unknown total/duration: seek restarts at 0, discards PCM.
func TestSeekUnknownLengthDiscards(t *testing.T) {
	b := tone(t)
	open := func(offset int64) (io.ReadCloser, int64, error) {
		return io.NopCloser(bytes.NewReader(b)), -1, nil
	}
	s, err := OpenStream(open, 0)
	if err != nil {
		t.Fatal(err)
	}
	m := NewHeadless(eq.Default())
	m.Install(0, s)
	m.SetPlaying(true)
	m.Seek(0, 3) // 1s of 4s tone remains
	buf := make([]byte, 8*4800)
	frames := 0
	waitFor(t, "deck end after discard seek", func() bool {
		m.Read(buf)
		for i := 0; i+8 <= len(buf); i += 8 {
			if math.Abs(float64(math.Float32frombits(
				binary.LittleEndian.Uint32(buf[i:])))) > 0.001 {
				frames++
			}
		}
		return m.DeckEnded(0)
	})
	if frames > 48000*3/2 {
		t.Fatalf("discard seek played %d frames, want ~1s", frames)
	}
}

// both crossfade decks stream independently.
func TestCrossfadeDecksStream(t *testing.T) {
	b := tone(t)
	m := NewHeadless(eq.Default())
	for i := 0; i < 2; i++ {
		s, err := OpenStream(bytesOpener(b, nil, nil), 4)
		if err != nil {
			t.Fatal(err)
		}
		m.Install(i, s)
	}
	m.SetGains(0.7, 0.7)
	m.SetPlaying(true)
	buf := make([]byte, 8*4800)
	waitFor(t, "both decks audible", func() bool {
		m.Read(buf)
		return nonzero(buf)
	})
	m.StopDeck(0)
	m.StopDeck(1)
}

// hanging opener: bounded open, error not wedge.
func TestStreamOpenTimeout(t *testing.T) {
	old := streamOpenTimeout
	streamOpenTimeout = 200 * time.Millisecond
	defer func() { streamOpenTimeout = old }()
	release := make(chan struct{})
	open := func(offset int64) (io.ReadCloser, int64, error) {
		<-release
		return nil, -1, io.EOF
	}
	start := time.Now()
	if _, err := OpenStream(open, 4); err == nil {
		t.Fatal("hanging open should time out")
	}
	if time.Since(start) > 2*time.Second {
		t.Fatal("open timeout not bounded")
	}
	close(release)
}
