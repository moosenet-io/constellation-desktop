//go:build windows

package main

// System modes (operator 2026-12-06 02:08 PT): "Overnight" leaves the PC working quietly: quiet builds (boost off),
// fans in Quiet mode, monitors off. Mouse movement does not wake the screens (they are switched off again); any
// keyboard key ends Overnight and restores the previous power and fan modes. "Normal" restores them by hand.

import (
	"os"
	"path/filepath"
	"time"

	"fyne.io/systray"
	"golang.org/x/sys/windows"
)

var (
	user32           = windows.NewLazySystemDLL("user32.dll")
	procSendMessage  = user32.NewProc("SendMessageTimeoutW")
	procGetAsyncKey  = user32.NewProc("GetAsyncKeyState")
	procGetLastInput = user32.NewProc("GetLastInputInfo")
	mModeNormal      *systray.MenuItem
	mModeOvernight   *systray.MenuItem
	overnightOn      bool
)

func monitorsOff() {
	const hwndBroadcast, wmSyscommand, scMonitorpower, smtoAbortIfHung = 0xFFFF, 0x0112, 0xF170, 0x0002
	var res uintptr
	procSendMessage.Call(hwndBroadcast, wmSyscommand, scMonitorpower, 2, smtoAbortIfHung, 1000, unsafePtr(&res))
}

type lastInputInfo struct{ cbSize, dwTime uint32 }

func lastInputTick() uint32 {
	li := lastInputInfo{cbSize: 8}
	procGetLastInput.Call(unsafePtr(&li))
	return li.dwTime
}

// keyboardPressed reports whether any keyboard key was pressed since the previous call (GetAsyncKeyState low bit).
func keyboardPressed() bool {
	hit := false
	for vk := 0x08; vk <= 0xFE; vk++ {
		if vk >= 0x01 && vk <= 0x06 { // mouse buttons
			continue
		}
		r, _, _ := procGetAsyncKey.Call(uintptr(vk))
		if r&0x0001 != 0 {
			hit = true
		}
	}
	return hit
}

func startSystemModes() {
	mModes := systray.AddMenuItem("System mode", "")
	mModeNormal = mModes.AddSubMenuItemCheckbox("Normal", "", true)
	mModeOvernight = mModes.AddSubMenuItemCheckbox("Overnight (quiet builds, quiet fans, screens off until a key is pressed)", "", false)
	if _, err := os.Stat(ctl("OVERNIGHT")); err == nil {
		go enterOvernightMode(true)
	}
	go func() {
		for {
			select {
			case <-mModeOvernight.ClickedCh:
				enterOvernight()
			case <-mModeNormal.ClickedCh:
				leaveOvernight("menu")
			}
		}
	}()
}

func enterOvernight() { enterOvernightMode(false) }

// enterOvernightMode: resume=true re-enters Overnight after a tray restart (control\OVERNIGHT present) without
// re-saving the "previous" power/fan state, which was saved when Overnight was first switched on.
func enterOvernightMode(resume bool) {
	if overnightOn {
		return
	}
	fanOv := filepath.Join(fanRoot, "state", "override.txt")
	if !resume {
		setSetting("overnight_prev_power", getSetting("power_mode", "auto").s)
		if b, err := os.ReadFile(fanOv); err == nil {
			_ = os.WriteFile(fanOv+".pre-overnight", b, 0o644)
		}
		// Marker for the other MooseNet apps (lighting engine: all off; widget: Overnight badge).
		_ = os.WriteFile(ctl("OVERNIGHT"), []byte("since="+time.Now().UTC().Format(time.RFC3339)+"\r\n"), 0o644)
	}
	setSetting("power_mode", "quiet")
	_ = os.WriteFile(fanOv, []byte("mode=quiet\r\n"), 0o644)
	overnightOn = true
	mModeOvernight.Check()
	mModeNormal.Uncheck()
	if resume {
		logLine("system mode: Overnight resumed after tray restart")
	} else {
		logLine("system mode: Overnight on")
	}
	powerTick()
	time.Sleep(1500 * time.Millisecond) // let the menu close before the screens go dark
	keyboardPressed()                   // clear the press history
	monitorsOff()
	go func() {
		last := lastInputTick()
		for overnightOn {
			time.Sleep(700 * time.Millisecond)
			if keyboardPressed() {
				leaveOvernight("keyboard")
				return
			}
			if t := lastInputTick(); t != last { // mouse moved: keep the screens dark
				last = t
				monitorsOff()
			}
		}
	}()
}

func leaveOvernight(why string) {
	if !overnightOn {
		mModeNormal.Check()
		return
	}
	overnightOn = false
	_ = os.Remove(ctl("OVERNIGHT"))
	setSetting("power_mode", getSetting("overnight_prev_power", "auto").s)
	fanOv := filepath.Join(fanRoot, "state", "override.txt")
	if b, err := os.ReadFile(fanOv + ".pre-overnight"); err == nil {
		_ = os.WriteFile(fanOv, b, 0o644)
		_ = os.Remove(fanOv + ".pre-overnight")
	} else {
		_ = os.Remove(fanOv)
	}
	mModeOvernight.Uncheck()
	mModeNormal.Check()
	logLine("system mode: Overnight off (" + why + ")")
	powerTick()
}

func unsafePtr[T any](p *T) uintptr { return uintptrOf(p) }
