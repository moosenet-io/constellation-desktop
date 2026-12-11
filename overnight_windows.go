//go:build windows

package main

// Overnight mode, v2 (operator 2026-12-08 23:26 PT: the v1 mode blocked desktop apps, could not be escaped remotely,
// and must let builds, Tdarr, Claude (desktop bridge) and Codex keep working all night without losing connection).
//
// What Overnight does now:
//   - Keeps the PC awake: a PowerSetRequest(SystemRequired + AwayModeRequired) held by this tray, so Windows never
//     sleeps while Overnight is on (builds, Tdarr, the Claude bridge and Codex stay connected). Released on exit.
//   - Screens: off on entry, and Windows' own "turn off display" timer is set to 60 s (previous AC/DC values saved and
//     restored). Operator 2026-12-08 23:43 PT (the cat walks across the desk): MOUSE input must not wake the screens,
//     KEYBOARD input must. Windows wakes on any input, so the tray tells them apart without hooks or key polling:
//     input with the cursor moved or a mouse button down = mouse -> screens straight back off (unless a key was pressed
//     in the last 60 s); input with the cursor still and no button = keyboard -> screens stay on. Screens are switched
//     off by posting SC_MONITORPOWER to this tray's OWN hidden window (v1 broadcast to every window and stalled apps).
//   - Power: "auto" power mode (quiet builds, boost off) but the door-queue pressure valve still boosts when the
//     build queue backs up; fans in Quiet mode; lighting off via the control\OVERNIGHT marker (lighting engine).
//   - Ends by: tray "Normal", Stream Deck / flyout (TRAY_CMD "normal"), deleting control\OVERNIGHT from anywhere
//     (remote: ops runner, Terminus, phone), the morning time (setting overnight_end, default 07:00), or real use at
//     the desk (KEYBOARD input in 4 consecutive 30-second windows = 2 minutes; setting overnight_wake_on_use, default 1).
//   - Stream Deck: MooseNet DeckHost holds it at brightness 0 while control\OVERNIGHT exists.
//   - Idle low power (overnight_power_windows.go): when not building, a low-power processor profile + Wallpaper Engine paused.

import (
	"os"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
	"time"
	"unsafe"

	"fyne.io/systray"
	"golang.org/x/sys/windows"
)

var (
	user32           = windows.NewLazySystemDLL("user32.dll")
	kernel32         = windows.NewLazySystemDLL("kernel32.dll")
	procGetAsyncKey  = user32.NewProc("GetAsyncKeyState") // flyout: Shift+click opens the classic menu
	procGetLastInput = user32.NewProc("GetLastInputInfo")
	procGetCursorPos = user32.NewProc("GetCursorPos")
	procPostMessage  = user32.NewProc("PostMessageW")
	procPwrCreate    = kernel32.NewProc("PowerCreateRequest")
	procPwrSet       = kernel32.NewProc("PowerSetRequest")
	procPwrClear     = kernel32.NewProc("PowerClearRequest")
	mModeNormal      *systray.MenuItem
	mModeOvernight   *systray.MenuItem
	overnightOn      bool
	overnightGen     int
	pwrReq           windows.Handle
)

type lastInputInfo struct{ cbSize, dwTime uint32 }

func lastInputTick() uint32 {
	li := lastInputInfo{cbSize: 8}
	procGetLastInput.Call(unsafePtr(&li))
	return li.dwTime
}

type point struct{ X, Y int32 }

func cursorPos() point {
	var p point
	procGetCursorPos.Call(uintptr(unsafe.Pointer(&p)))
	return p
}

// mouseButtonDown: one GetAsyncKeyState read per mouse button (no keyboard scanning).
// keyboardPressed reports whether any keyboard key went down since the previous call (GetAsyncKeyState low bit) or is held now.
// Mouse buttons (1-6) are excluded; controller/HID input never sets these.
func keyboardPressed() bool {
	hit := false
	for vk := uintptr(8); vk <= 254; vk++ {
		if r, _, _ := procGetAsyncKey.Call(vk); r&0x8001 != 0 {
			hit = true // keep looping so every key's "pressed since last call" bit is drained
		}
	}
	return hit
}

func mouseButtonDown() bool {
	for _, vk := range []uintptr{0x01, 0x02, 0x04, 0x05, 0x06} {
		if r, _, _ := procGetAsyncKey.Call(vk); r&0x8000 != 0 {
			return true
		}
	}
	return false
}

// screensOff posts SC_MONITORPOWER(2 = off) to this tray's own hidden window; DefWindowProc turns the displays off.
// PostMessage returns at once, so no other application is involved or blocked.
func screensOff() {
	const wmSyscommand, scMonitorpower = 0x0112, 0xF170
	if h := systray.WindowHandle(); h != 0 {
		procPostMessage.Call(h, wmSyscommand, scMonitorpower, 2)
	}
}

// ---- keep-awake (power request: system + away mode; displays are allowed to sleep) ----

type reasonContext struct {
	Version uint32
	Flags   uint32
	Reason  *uint16
}

const (
	powerRequestSystemRequired   = 1
	powerRequestAwayModeRequired = 2
)

func holdAwake() {
	if pwrReq == 0 {
		s, _ := windows.UTF16PtrFromString("MooseNet Overnight: builds, Tdarr and remote agents keep running")
		rc := reasonContext{Version: 0, Flags: 0x1, Reason: s} // POWER_REQUEST_CONTEXT_SIMPLE_STRING
		h, _, err := procPwrCreate.Call(uintptr(unsafe.Pointer(&rc)))
		if h == 0 || h == uintptr(windows.InvalidHandle) {
			logLine("overnight: PowerCreateRequest failed: " + err.Error())
			return
		}
		pwrReq = windows.Handle(h)
	}
	r1, _, _ := procPwrSet.Call(uintptr(pwrReq), powerRequestSystemRequired)
	r2, _, _ := procPwrSet.Call(uintptr(pwrReq), powerRequestAwayModeRequired) // may be refused if away mode is off; system-required still holds
	logLine("overnight: keep-awake held (system=" + strconv.Itoa(int(r1)) + " away=" + strconv.Itoa(int(r2)) + ")")
}

func releaseAwake() {
	if pwrReq == 0 {
		return
	}
	procPwrClear.Call(uintptr(pwrReq), powerRequestAwayModeRequired)
	procPwrClear.Call(uintptr(pwrReq), powerRequestSystemRequired)
	_ = windows.CloseHandle(pwrReq)
	pwrReq = 0
	logLine("overnight: keep-awake released")
}

// ---- display timeout (Windows' own timer; any input wakes the screens) ----

var reIdx = regexp.MustCompile(`Current (AC|DC) Power Setting Index:\s+0x([0-9a-fA-F]+)`)

func displayTimeout() (ac, dc int, ok bool) {
	out, err := hidden("powercfg", "/q", "SCHEME_CURRENT", "SUB_VIDEO", "VIDEOIDLE").Output()
	if err != nil {
		return 0, 0, false
	}
	ac, dc = -1, -1
	for _, m := range reIdx.FindAllStringSubmatch(string(out), -1) {
		v, err := strconv.ParseInt(m[2], 16, 64)
		if err != nil {
			continue
		}
		if m[1] == "AC" {
			ac = int(v)
		} else {
			dc = int(v)
		}
	}
	return ac, dc, ac >= 0 && dc >= 0
}

func setDisplayTimeout(ac, dc int) {
	_ = hidden("powercfg", "/setacvalueindex", "SCHEME_CURRENT", "SUB_VIDEO", "VIDEOIDLE", strconv.Itoa(ac)).Run()
	_ = hidden("powercfg", "/setdcvalueindex", "SCHEME_CURRENT", "SUB_VIDEO", "VIDEOIDLE", strconv.Itoa(dc)).Run()
	_ = hidden("powercfg", "/setactive", "SCHEME_CURRENT").Run()
}

// ---- menu ----

func startSystemModes() {
	mModes := systray.AddMenuItem("System mode", "")
	mModeNormal = mModes.AddSubMenuItemCheckbox("Normal", "", true)
	mModeOvernight = mModes.AddSubMenuItemCheckbox("Overnight (PC stays awake for builds and remote agents; quiet; screens sleep after 1 min)", "", false)
	if _, err := os.Stat(ctl("OVERNIGHT")); err == nil {
		go enterOvernightMode(true)
	} else if getSetting("overnight_low_active", "0").is1() {
		restoreLowPower("tray start: Overnight had ended while the tray was down")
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

// nextMorning: the next local occurrence of overnight_end (HH:MM, default 07:00) after now.
func nextMorning(now time.Time) time.Time {
	hh, mm := 7, 0
	if f := strings.Split(getSetting("overnight_end", "07:00").s, ":"); len(f) == 2 {
		if h, err := strconv.Atoi(f[0]); err == nil && h >= 0 && h < 24 {
			hh = h
		}
		if m, err := strconv.Atoi(f[1]); err == nil && m >= 0 && m < 60 {
			mm = m
		}
	}
	t := time.Date(now.Year(), now.Month(), now.Day(), hh, mm, 0, 0, now.Location())
	if !t.After(now) {
		t = t.Add(24 * time.Hour)
	}
	return t
}

// enterOvernightMode: resume=true re-enters Overnight after a tray restart (control\OVERNIGHT present) without
// re-saving the "previous" power/fan/display state, which was saved when Overnight was first switched on.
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
		if ac, dc, ok := displayTimeout(); ok {
			setSetting("overnight_prev_video", strconv.Itoa(ac)+","+strconv.Itoa(dc))
		}
		// Marker for the other MooseNet apps (lighting engine: all off; widget: Overnight badge). Deleting it from
		// anywhere (remote) ends Overnight.
		_ = os.WriteFile(ctl("OVERNIGHT"), []byte("since="+time.Now().UTC().Format(time.RFC3339)+"\r\n"), 0o644)
	}
	setSetting("power_mode", "auto") // quiet builds, but the door-queue pressure valve may still boost
	_ = os.WriteFile(fanOv, []byte("mode=quiet\r\n"), 0o644)
	holdAwake()
	setDisplayTimeout(60, 60)
	overnightOn = true
	overnightGen++
	gen := overnightGen
	mModeOvernight.Check()
	mModeNormal.Uncheck()
	morning := nextMorning(time.Now())
	if resume {
		logLine("system mode: Overnight resumed after tray restart (ends " + morning.Format("Mon 15:04") + ")")
	} else {
		logLine("system mode: Overnight on (ends " + morning.Format("Mon 15:04") + ")")
	}
	powerTick()
	go func() {
		time.Sleep(2 * time.Second) // let the menu / Stream Deck press settle, then go dark
		screensOff()
		keyboardPressed() // drain stale key bits (the menu/Deck press)
		last := lastInputTick()
		lastPos := cursorPos()
		var kbAt time.Time      // last keyboard input
		activeKb := 0           // consecutive 30-second windows that saw keyboard input
		windowStart := time.Now()
		sawKb := false
		lastPwr := time.Time{}
		lastDark := time.Now()
		for overnightOn && gen == overnightGen {
			time.Sleep(400 * time.Millisecond)
			if !overnightOn || gen != overnightGen {
				return
			}
			if time.Since(lastPwr) >= 5*time.Second {
				lastPwr = time.Now()
				overnightPowerTick()
			}
			if _, err := os.Stat(ctl("OVERNIGHT")); os.IsNotExist(err) {
				leaveOvernight("marker removed (remote)")
				return
			}
			if time.Now().After(morning) {
				leaveOvernight("morning " + morning.Format("15:04"))
				return
			}
			if t := lastInputTick(); t != last && !getSetting("overnight_wake_on_input", "0").is1() {
				// operator 2026-12-11 10:01 PT: "For overnight I want no input to wake only the deck key." Any input
				// (keyboard, mouse, controller) goes straight back to dark; only the Deck/menu Normal command leaves Overnight.
				last = t
				lastPos = cursorPos()
				keyboardPressed()
				screensOff()
			} else if t != last {
				last = t
				pos := cursorPos()
				mouse := pos != lastPos || mouseButtonDown()
				lastPos = pos
				if mouse {
					if time.Since(kbAt) > 60*time.Second {
						screensOff() // the cat (or a bumped mouse): back to dark
					}
				} else if !keyboardPressed() {
					// operator 2026-12-11 09:22: screens came straight back on. Diagnosis: a game controller (rudder pedals /
					// HID game controller jitter) bumps the system last-input tick every ~280 ms with no keyboard or mouse
					// event at all. That is not someone at the desk: ignore it (controllers are never blocked, only ignored).
				} else {
					kbAt = time.Now() // keyboard: Windows already woke the screens; leave them on
					sawKb = true
				}
			}
			// operator 2026-12-11 01:28 PT: the screens went dark, then came straight back and stayed on. Something other than
			// input woke them (an app's display power request), which the input check above never sees. Without keyboard use
			// in the last 90 s, re-darken every 45 s; SC_MONITORPOWER on screens that are already off does nothing.
			if time.Since(kbAt) > 90*time.Second && time.Since(lastDark) >= 45*time.Second {
				lastDark = time.Now()
				screensOff()
			}
			if time.Since(windowStart) >= 30*time.Second {
				if sawKb {
					activeKb++
				} else {
					activeKb = 0
				}
				sawKb = false
				windowStart = time.Now()
				if activeKb >= 4 && getSetting("overnight_wake_on_input", "0").is1() && getSetting("overnight_wake_on_use", "1").is1() {
					leaveOvernight("at the desk (2 min of typing)")
					return
				}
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
	if v := strings.Split(getSetting("overnight_prev_video", "").s, ","); len(v) == 2 {
		ac, e1 := strconv.Atoi(v[0])
		dc, e2 := strconv.Atoi(v[1])
		if e1 == nil && e2 == nil {
			setDisplayTimeout(ac, dc)
		}
	}
	restoreLowPower("overnight off")
	releaseAwake()
	mModeOvernight.Uncheck()
	mModeNormal.Check()
	logLine("system mode: Overnight off (" + why + ")")
	powerTick()
}

func unsafePtr[T any](p *T) uintptr { return uintptrOf(p) }
