//go:build windows

package supervisor

// Native win32 process identity/kill/enumeration, same
// shape as the daemon shell watchdog windows code: a pid
// is only killed when its image path identity matches.

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

const (
	processQueryLimitedInformation = 0x1000
	processTerminate               = 0x0001
	createNewProcessGroup          = 0x00000200
	createNoWindow                 = 0x08000000
	th32csSnapProcess              = 0x00000002
	errorAlreadyExists             = 183
)

var (
	kernel32                  = syscall.NewLazyDLL("kernel32.dll")
	openProcessFn             = kernel32.NewProc("OpenProcess")
	terminateProcessFn        = kernel32.NewProc("TerminateProcess")
	closeHandleFn             = kernel32.NewProc("CloseHandle")
	queryFullProcessImageName = kernel32.NewProc("QueryFullProcessImageNameW")
	createToolhelpSnapshot    = kernel32.NewProc("CreateToolhelp32Snapshot")
	process32First            = kernel32.NewProc("Process32FirstW")
	process32Next             = kernel32.NewProc("Process32NextW")
	createMutexFn             = kernel32.NewProc("CreateMutexW")
	getLastErrorFn            = kernel32.NewProc("GetLastError")
)

func processExe(pid int) (string, bool) {
	h, _, _ := openProcessFn.Call(
		processQueryLimitedInformation, 0, uintptr(pid))
	if h == 0 {
		return "", false
	}
	defer closeHandleFn.Call(h)
	buf := make([]uint16, 1024)
	size := uint32(len(buf))
	ok, _, _ := queryFullProcessImageName.Call(h, 0,
		uintptr(unsafe.Pointer(&buf[0])),
		uintptr(unsafe.Pointer(&size)))
	if ok == 0 {
		return "", true // alive, path unknown: never kill
	}
	return syscall.UTF16ToString(buf[:size]), true
}

func killProcess(pid int) {
	h, _, _ := openProcessFn.Call(
		processTerminate, 0, uintptr(pid))
	if h == 0 {
		return
	}
	defer closeHandleFn.Call(h)
	terminateProcessFn.Call(h, 1)
}

// detachCmd: CREATE_NO_WINDOW, not DETACHED_PROCESS
// (oz dec 28 2026: daemon start popped a persistent
// terminal). The daemon exe is console-subsystem; a
// console child of this no-console supervisor gets a
// new terminal unless CREATE_NO_WINDOW says no
// console at all. CREATE_NO_WINDOW is ignored when
// combined with DETACHED_PROCESS, so the explicit
// flag stands alone with the process group. GUI
// children (shell/bootstrapper) ignore it.
func detachCmd(cmd *exec.Cmd) {
	cmd.SysProcAttr = &syscall.SysProcAttr{
		CreationFlags: createNewProcessGroup | createNoWindow,
		HideWindow:    true,
	}
}

type processEntry32 struct {
	size          uint32
	usage         uint32
	pid           uint32
	defaultHeapID uintptr
	moduleID      uint32
	threads       uint32
	parentPid     uint32
	priClassBase  int32
	flags         uint32
	exeFile       [260]uint16
}

// daemonProcesses: every pid running the daemon exe, its
// .bak, or a .old-<build> rename-aside (wedged holder) in
// the install dir. Name filter first (cheap), full path
// identity second (never kill on name alone).
func daemonProcesses(dir string) []int {
	snap, _, _ := createToolhelpSnapshot.Call(
		th32csSnapProcess, 0)
	if snap == 0 || snap == ^uintptr(0) {
		return nil
	}
	defer closeHandleFn.Call(snap)
	var entry processEntry32
	entry.size = uint32(unsafe.Sizeof(entry))
	ok, _, _ := process32First.Call(snap,
		uintptr(unsafe.Pointer(&entry)))
	var pids []int
	for ok != 0 {
		name := syscall.UTF16ToString(entry.exeFile[:])
		if isDaemonExeBaseName(name) &&
			int(entry.pid) != os.Getpid() {
			if path, alive := processExe(int(entry.pid)); alive &&
				IsDaemonExePath(path, dir) {
				pids = append(pids, int(entry.pid))
			}
		}
		entry.size = uint32(unsafe.Sizeof(entry))
		ok, _, _ = process32Next.Call(snap,
			uintptr(unsafe.Pointer(&entry)))
	}
	return pids
}

func isDaemonExeBaseName(name string) bool {
	base := strings.ToLower(filepath.Base(name))
	for _, n := range []string{"casu-daemon.exe",
		"laplaya.exe"} {
		if base == n || base == n+".bak" ||
			strings.HasPrefix(base, n+".old-") {
			return true
		}
	}
	return false
}

var singleInstanceHandle uintptr

func acquireSingleInstance(cacheDir string) bool {
	name, _ := syscall.UTF16PtrFromString(
		`Local\casu-supervisor-single-instance`)
	h, _, _ := createMutexFn.Call(0, 1,
		uintptr(unsafe.Pointer(name)))
	if h == 0 {
		return false
	}
	errCode, _, _ := getLastErrorFn.Call()
	if errCode == errorAlreadyExists {
		closeHandleFn.Call(h)
		return false
	}
	singleInstanceHandle = h
	return true
}

func releaseSingleInstance(cacheDir string) {
	if singleInstanceHandle != 0 {
		closeHandleFn.Call(singleInstanceHandle)
		singleInstanceHandle = 0
	}
}

// supervisorRunning: is a supervisor already holding
// the single-instance mutex? probe by creating the
// mutex without taking ownership intent: already-exists
// means a supervisor holds it; created-new means none
// does, and closing our handle releases the name again.
// the race window is covered by the supervisor's own
// acquire check on start.
func supervisorRunning(cacheDir string) bool {
	if singleInstanceHandle != 0 {
		return true // we are the supervisor
	}
	name, _ := syscall.UTF16PtrFromString(
		`Local\casu-supervisor-single-instance`)
	h, _, _ := createMutexFn.Call(0, 0,
		uintptr(unsafe.Pointer(name)))
	if h == 0 {
		return false
	}
	errCode, _, _ := getLastErrorFn.Call()
	closeHandleFn.Call(h)
	return errCode == errorAlreadyExists
}

// sendShellIntent writes one intent line to the shell's
// single-instance named pipe (laplaya-wpf-<user>, legacy
// internal name). "quit" is the supervisor stop path;
// "toggle" is tray left-click. Bounded: a wedged shell
// pipe must not wedge the supervisor.
func sendShellIntent(intent string) bool {
	user := os.Getenv("USERNAME")
	if user == "" {
		user = "user"
	}
	var sb strings.Builder
	sb.WriteString(`\\.\pipe\laplaya-wpf-`)
	for _, c := range user {
		if (c >= 'a' && c <= 'z') ||
			(c >= 'A' && c <= 'Z') ||
			(c >= '0' && c <= '9') {
			sb.WriteRune(c)
		} else {
			sb.WriteRune('_')
		}
	}
	done := make(chan bool, 1)
	go func() {
		f, err := os.OpenFile(sb.String(),
			os.O_WRONLY, 0)
		if err != nil {
			done <- false
			return
		}
		defer f.Close()
		_, err = f.WriteString(intent + "\n")
		done <- err == nil
	}()
	select {
	case ok := <-done:
		return ok
	case <-time.After(1500 * time.Millisecond):
		return false
	}
}
