//go:build windows

package holder

// Brain spawn window policy (oz dec 28 2026: starting
// the daemon popped a persistent terminal). The brain
// is the same console-subsystem exe as the daemon
// (casu-daemon.exe carries CLI verbs, so it cannot be
// windowsgui). The holder itself is spawned with no
// console (shell CreateNoWindow / supervisor detach),
// and a console child of a no-console parent gets a
// brand-new terminal window from Windows unless told
// otherwise -- that window then persists for the
// brain's whole life. CREATE_NO_WINDOW: no console is
// allocated or inherited; brain stdout/stderr already
// ride the holder's log pipe, stdin is null.

import (
	"os/exec"
	"syscall"
)

const createNoWindow = 0x08000000

func hideBrainCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{
		CreationFlags: createNoWindow,
		HideWindow:    true,
	}
}
