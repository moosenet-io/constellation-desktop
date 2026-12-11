//go:build windows

package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"golang.org/x/sys/windows"
	"os"
	"path/filepath"
	"strconv"
	"syscall"
	"time"
	"unsafe"
)

func powerRPC(command map[string]any) error {
	h, err := windows.CreateFile(syscall.StringToUTF16Ptr(`\\.\pipe\AperturePowerV1`), windows.GENERIC_READ|windows.GENERIC_WRITE, 0, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OVERLAPPED|windows.SECURITY_SQOS_PRESENT|windows.SECURITY_IDENTIFICATION, 0)
	if err != nil {
		return errors.New("Rust power owner unavailable; refresh state, no Go fallback")
	}
	defer windows.CloseHandle(h)
	mode := uint32(windows.PIPE_READMODE_MESSAGE)
	if err = windows.SetNamedPipeHandleState(h, &mode, nil, nil); err != nil {
		return err
	}
	raw, err := json.Marshal(command)
	if err != nil {
		return err
	}
	if _, err = gameRPCIO(h, raw, true); err != nil {
		return err
	}
	b := make([]byte, 4096)
	n, err := gameRPCIO(h, b, false)
	if err != nil {
		return err
	}
	var reply map[string]json.RawMessage
	if err = json.Unmarshal(b[:n], &reply); err != nil {
		return err
	}
	if _, err = gameRPCIO(h, []byte("!"), true); err != nil {
		return err
	}
	if value, ok := reply["Err"]; ok {
		var text string
		_ = json.Unmarshal(value, &text)
		return errors.New(text)
	}
	if _, ok := reply["Ok"]; !ok {
		return errors.New("invalid power owner reply")
	}
	return nil
}
func powerModeRequest(mode string) {
	release, err := gameLease(`Local\MooseNetPowerOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("power") {
		release()
		if err = powerRPC(map[string]any{"command": "power_mode", "mode": mode}); err != nil {
			notify(err.Error())
		}
		return
	}
	defer release()
	setSetting("power_mode", mode)
}
func powerFanRequest(max bool) {
	release, err := gameLease(`Local\MooseNetPowerOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("power") {
		release()
		command := "fan_auto"
		if max {
			command = "fan_max"
		}
		if err = powerRPC(map[string]any{"command": command}); err != nil {
			notify(err.Error())
		}
		return
	}
	defer release()
	if max {
		err = os.WriteFile(filepath.Join(fanRoot, "state", "override.txt"), []byte("mode=max\r\nuntil="+time.Now().UTC().Add(30*time.Minute).Format(time.RFC3339)+"\r\n"), 0o644)
	} else {
		err = os.Remove(filepath.Join(fanRoot, "state", "override.txt"))
		if os.IsNotExist(err) {
			err = nil
		}
	}
	if err != nil {
		notify("fan override failed: " + err.Error())
	}
}
func claimPowerTick() (func(), bool) {
	release, err := gameLease(`Local\MooseNetPowerOwnerV1`)
	if err != nil {
		logLine(err.Error())
		return nil, false
	}
	if nodeOwnerRust("power") {
		consumeRustPowerState()
		release()
		return nil, false
	}
	return release, true
}
func consumeRustPowerState() {
	if mPower != nil {
		mPower.SetTitle("Target: unavailable (Rust power owner)")
	}
	b, err := readSharedNodeFile(ctl("power-state.json"))
	if err != nil || len(b) > 65536 {
		return
	}
	var state struct {
		Updated string  `json:"updated"`
		Version int     `json:"version"`
		Owner   string  `json:"owner"`
		Target  int     `json:"target_percent"`
		Queue   *int    `json:"queue"`
		On      float64 `json:"pressure_on"`
	}
	if json.Unmarshal(b, &state) != nil || state.Version != 1 || state.Owner != "rust" || (state.Target != 99 && state.Target != 100) {
		return
	}
	stamp, err := time.Parse(time.RFC3339Nano, state.Updated)
	if err != nil || powerLeaseExpiredAt(stamp, time.Now()) {
		return
	}
	if mPower != nil {
		q := "unknown"
		if state.Queue != nil {
			q = strconv.Itoa(*state.Queue)
		}
		label := "Full boost"
		if state.Target == 99 {
			label = "Quiet builds (boost off)"
		}
		mPower.SetTitle(fmt.Sprintf("Target: %s | door queue %s (boost avg >= %.1f)", label, q, state.On))
		mode := getSetting("power_mode", "auto").s
		setCheck(mPwrAuto, mode == "auto")
		setCheck(mPwrQuiet, mode == "quiet")
		setCheck(mPwrPerf, mode == "performance")
	}
}

// Existing service remains the privileged actuator, constrained to two fixed
// values. No new elevated process/task or generic script command is added.
// Use fixed Win32 Power APIs from the system DLL instead of launching powercfg.
var powerDLL = windows.NewLazySystemDLL("powrprof.dll")

func applyPowerPercent(text string) error {
	if text != "99" && text != "100" {
		return errors.New("invalid processor target")
	}
	value, err := strconv.Atoi(text)
	if err != nil {
		return err
	}
	subgroup, err := windows.GUIDFromString("{54533251-82be-4824-96c1-47b60b740d00}")
	if err != nil {
		return err
	}
	setting, err := windows.GUIDFromString("{bc5038f7-23e0-4960-96da-33abaf5935ec}")
	if err != nil {
		return err
	}
	var scheme *windows.GUID
	get := powerDLL.NewProc("PowerGetActiveScheme")
	if err = get.Find(); err != nil {
		return err
	}
	result, _, _ := get.Call(0, uintptr(unsafe.Pointer(&scheme)))
	if result != 0 {
		return syscall.Errno(result)
	}
	if scheme == nil {
		return errors.New("active power scheme unavailable")
	}
	defer windows.LocalFree(windows.Handle(uintptr(unsafe.Pointer(scheme))))
	for _, name := range []string{"PowerWriteACValueIndex", "PowerWriteDCValueIndex"} {
		proc := powerDLL.NewProc(name)
		if err = proc.Find(); err != nil {
			return err
		}
		result, _, _ := proc.Call(0, uintptr(unsafe.Pointer(scheme)), uintptr(unsafe.Pointer(&subgroup)), uintptr(unsafe.Pointer(&setting)), uintptr(value))
		if result != 0 {
			return syscall.Errno(result)
		}
	}
	active := powerDLL.NewProc("PowerSetActiveScheme")
	if err = active.Find(); err != nil {
		return err
	}
	result, _, _ = active.Call(0, uintptr(unsafe.Pointer(scheme)))
	if result != 0 {
		return syscall.Errno(result)
	}
	return nil
}
func rustPowerLeaseExpired() bool {
	control := filepath.Join(serviceRoot(), "ops", "control")
	raw, err := readSharedNodeFile(filepath.Join(control, "aperture.ini"))
	if err != nil || !parseNodeOwner(raw, "power") {
		return false
	}
	stat, err := os.Stat(filepath.Join(control, "POWER_TARGET"))
	if err != nil {
		return true
	}
	return powerLeaseExpiredAt(stat.ModTime(), time.Now())
}
func powerLeaseExpiredAt(stamp, now time.Time) bool {
	age := now.Sub(stamp)
	return age > 90*time.Second || age < -5*time.Second
}
