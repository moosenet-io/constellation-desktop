//go:build windows

package main

// Shared with aperture-node. Ship this alongside node_windows.go BEFORE
// owner.ops=rust is enabled. An unpatched Go executable ignores the switch.
import (
	"encoding/json"
	"fyne.io/systray"
	"golang.org/x/sys/windows"
	"os"
	"runtime"
	"strings"
	"syscall"
)

func nodeOwnerRust(module string) bool {
	b, err := readSharedNodeFile(ctl("aperture.ini"))
	if err != nil {
		return false
	}
	return parseNodeOwner(b, module)
}

func parseNodeOwner(b []byte, module string) bool {
	count, value := 0, ""
	for _, line := range strings.Split(string(b), "\n") {
		line = strings.TrimSpace(line)
		if strings.HasPrefix(line, "#") || strings.HasPrefix(line, ";") {
			continue
		}
		parts := strings.SplitN(line, "=", 2)
		if len(parts) == 2 && strings.TrimSpace(parts[0]) == "owner."+module {
			count++
			value = strings.TrimSpace(parts[1])
		}
	}
	return count == 1 && value == "rust"
}

// Snapshot and bindings are atomic as one envelope; no title matching or ID guesses.
func publishApertureMenu(raw []byte) {
	if mRunner == nil {
		return
	}
	bindings := map[string]any{"version": 2, "ops": systray.MenuID(mRunner), "game": systray.MenuID(mGame), "auto": systray.MenuID(mAuto), "builder_guard": 1, "builder": systray.MenuID(mBuild), "power_guard": 1, "power_auto": systray.MenuID(mPwrAuto), "power_quiet": systray.MenuID(mPwrQuiet), "power_performance": systray.MenuID(mPwrPerf), "fan_max": systray.MenuID(mFanMax), "fan_auto": systray.MenuID(mFanAuto)}
	b, err := json.Marshal(map[string]any{"menu": json.RawMessage(raw), "bindings": bindings})
	if err != nil {
		return
	}
	tmp := ctl("node-menu-envelope.json.tmp")
	if os.WriteFile(tmp, b, 0o644) == nil {
		_ = os.Rename(tmp, ctl("node-menu-envelope.json"))
	}
}

func claimOpsJob() (func(), bool) {
	// Win32 mutex ownership is thread-affine, not goroutine-affine.
	// Keep the acquiring OS thread until ReleaseMutex, including process waits.
	runtime.LockOSThread()
	h, err := windows.CreateMutex(nil, false, syscall.StringToUTF16Ptr(`Local\MooseNetOpsOwnerV1`))
	if err == windows.ERROR_ALREADY_EXISTS && h != 0 {
		err = nil // existing named mutex: valid handle, not a failure
	}
	if err != nil {
		runtime.UnlockOSThread()
		return nil, false
	}
	result, err := windows.WaitForSingleObject(h, windows.INFINITE)
	if err != nil || (result != windows.WAIT_OBJECT_0 && result != windows.WAIT_ABANDONED) {
		windows.CloseHandle(h)
		runtime.UnlockOSThread()
		return nil, false
	}
	release := func() { windows.ReleaseMutex(h); windows.CloseHandle(h); runtime.UnlockOSThread() }
	if nodeOwnerRust("ops") || has("RUNNER_OFF") || has(".busy") {
		release()
		return nil, false
	}
	return release, true
}

// Read lease: wait for uploaders to close and prevent hash/run substitution.
func openOpsScript(path string) (*os.File, error) {
	h, err := windows.CreateFile(syscall.StringToUTF16Ptr(path), windows.GENERIC_READ,
		windows.FILE_SHARE_READ, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OPEN_REPARSE_POINT, 0)
	if err != nil {
		return nil, err
	}
	var info windows.ByHandleFileInformation
	if err = windows.GetFileInformationByHandle(h, &info); err != nil {
		windows.CloseHandle(h)
		return nil, err
	}
	if info.FileAttributes&windows.FILE_ATTRIBUTE_REPARSE_POINT != 0 {
		windows.CloseHandle(h)
		return nil, syscall.EINVAL
	}
	return os.NewFile(uintptr(h), path), nil
}
