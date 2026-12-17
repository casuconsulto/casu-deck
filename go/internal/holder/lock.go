package holder

// Holder-owned listener + single-writer lock. The lock file
// format is byte-compatible with the daemon's existing
// laplaya-daemon.lock (pid/boot_id/exe/engine/started_at):
// the retired ps1 daemon checks it, so the seam must not
// change the shape it reads.

import (
	"encoding/json"
	"net"
	"os"
	"time"
)

// TCPListenerOwner is a ListenerOwner over a bound socket.
type TCPListenerOwner struct {
	ln net.Listener
}

// ListenTCP binds addr now: bind failure is the
// single-instance signal (a daemon already holds the
// control port), exactly as the inline daemon treats it.
func ListenTCP(addr string) (*TCPListenerOwner, error) {
	ln, err := net.Listen("tcp", addr)
	if err != nil {
		return nil, err
	}
	return &TCPListenerOwner{ln: ln}, nil
}

func (o *TCPListenerOwner) Listener() net.Listener { return o.ln }
func (o *TCPListenerOwner) Addr() net.Addr         { return o.ln.Addr() }
func (o *TCPListenerOwner) Close() error           { return o.ln.Close() }

// LockInfo is the daemon lock marker content.
type LockInfo struct {
	PID       int    `json:"pid"`
	BootID    string `json:"boot_id"`
	Exe       string `json:"exe"`
	Engine    string `json:"engine"`
	StartedAt string `json:"started_at"`
}

// FileLock is a LockOwner over the lock marker file.
type FileLock struct {
	Path string
	Info LockInfo
}

// Write atomically replaces the marker (tmp + rename,
// retried: windows rename over a file a poller holds open
// fails sharing-violation). Never truncate-in-place.
func (l *FileLock) Write() error {
	b, err := json.Marshal(l.Info)
	if err != nil {
		return err
	}
	tmp := l.Path + ".tmp"
	if err := os.WriteFile(tmp, b, 0o644); err != nil {
		return err
	}
	for i := 0; i < 10; i++ {
		if err = os.Rename(tmp, l.Path); err == nil {
			return nil
		}
		time.Sleep(15 * time.Millisecond)
	}
	return err
}

// RemoveIfOwned removes the marker only if it still names
// this boot -- a successor's lock is never deleted by the
// generation it replaced.
func (l *FileLock) RemoveIfOwned() error {
	b, err := os.ReadFile(l.Path)
	if err != nil {
		return nil
	}
	var cur LockInfo
	if json.Unmarshal(b, &cur) == nil && cur.BootID == l.Info.BootID {
		return os.Remove(l.Path)
	}
	return nil
}
