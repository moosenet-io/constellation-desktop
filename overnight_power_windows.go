//go:build windows

package main

// Overnight low power (operator 2026-12-08 23:44 PT): "when the PC is idle (nothing running or just tdarr) try and drop
// the power use down as low as possible". While Overnight is on and the node is NOT building (idle or transcoding,
// no game), the tray applies a low-power processor profile on the active scheme (powercfg works without elevation):
//   max processor state 60%, boost off, min state 5%, energy preference = max efficiency, PCIe ASPM = max savings,
// and pauses Wallpaper Engine (it keeps rendering on the GPU with the screens off). When a build starts it restores
// the saved values and the service's POWER_TARGET (99/100) at once, so builds keep their normal overnight speed;
// leaving Overnight restores everything. Tdarr still runs, just slower and cooler.

import (
	"os"
	"os/exec"
	"strconv"
	"strings"
)

type pwrSetting struct{ sub, name, low string }

var lowProfile = []pwrSetting{
	{"SUB_PROCESSOR", "PROCTHROTTLEMAX", "60"},
	{"SUB_PROCESSOR", "PROCTHROTTLEMIN", "5"},
	{"SUB_PROCESSOR", "PERFBOOSTMODE", "0"},
	{"SUB_PROCESSOR", "PERFEPP", "100"},
	{"SUB_PCIEXPRESS", "ASPM", "2"},
}

var (
	lowApplied  bool
	lowSaved    = map[string][2]int{}
	wpPaused    bool
)

func readPwr(sub, name string) (ac, dc int, ok bool) {
	out, err := hidden("powercfg", "/qh", "SCHEME_CURRENT", sub, name).Output() // /qh: also hidden settings (PERFEPP, PERFBOOSTMODE)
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

func writePwr(sub, name, ac, dc string) {
	_ = hidden("powercfg", "/setacvalueindex", "SCHEME_CURRENT", sub, name, ac).Run()
	_ = hidden("powercfg", "/setdcvalueindex", "SCHEME_CURRENT", sub, name, dc).Run()
}

func serviceTarget() string {
	b, _ := os.ReadFile(ctl("POWER_TARGET"))
	if t := strings.TrimSpace(string(b)); t == "99" || t == "100" {
		return t
	}
	return "100"
}

// persisted(name): the original values saved when low power was first applied this night (survives tray restarts).
func persisted(name string) (ac, dc int, ok bool) {
	f := strings.Split(getSetting("overnight_prev_"+name, "").s, ",")
	if len(f) != 2 {
		return 0, 0, false
	}
	a, e1 := strconv.Atoi(f[0])
	d, e2 := strconv.Atoi(f[1])
	return a, d, e1 == nil && e2 == nil
}

func applyLowPower() {
	if lowApplied {
		return
	}
	resumed := getSetting("overnight_low_active", "0").is1() // a tray restart while low power was on: keep the old originals
	for _, s := range lowProfile {
		k := s.sub + "/" + s.name
		if _, have := lowSaved[k]; !have {
			if ac, dc, ok := persisted(s.name); resumed && ok {
				lowSaved[k] = [2]int{ac, dc}
			} else if ac, dc, ok := readPwr(s.sub, s.name); ok {
				lowSaved[k] = [2]int{ac, dc}
				setSetting("overnight_prev_"+s.name, strconv.Itoa(ac)+","+strconv.Itoa(dc))
			}
		}
		if _, have := lowSaved[k]; !have && s.name != "PROCTHROTTLEMAX" {
			logLine("overnight: cannot read " + s.name + ", leaving it unchanged")
			continue // never change what we cannot put back
		}
		writePwr(s.sub, s.name, s.low, s.low)
	}
	_ = hidden("powercfg", "/setactive", "SCHEME_CURRENT").Run()
	setSetting("overnight_low_active", "1")
	lowApplied = true
	wallpaperControl("pause")
	logLine("overnight: idle low-power profile on (max 60%, boost off, efficiency, ASPM max savings)")
}

func restoreLowPower(why string) {
	if !lowApplied && !getSetting("overnight_low_active", "0").is1() {
		return
	}
	for _, s := range lowProfile {
		if s.name == "PROCTHROTTLEMAX" { // the service owns this one: hand back its current target
			t := serviceTarget()
			writePwr(s.sub, s.name, t, t)
			continue
		}
		ac, dc, ok := 0, 0, false
		if v, have := lowSaved[s.sub+"/"+s.name]; have {
			ac, dc, ok = v[0], v[1], true
		} else {
			ac, dc, ok = persisted(s.name)
		}
		if ok {
			writePwr(s.sub, s.name, strconv.Itoa(ac), strconv.Itoa(dc))
		}
	}
	_ = hidden("powercfg", "/setactive", "SCHEME_CURRENT").Run()
	setSetting("overnight_low_active", "0")
	lowSaved = map[string][2]int{}
	lowApplied = false
	wallpaperControl("play")
	logLine("overnight: idle low-power profile off (" + why + ")")
}

// overnightPowerTick: low power while idle or only transcoding; normal overnight power while building or gaming.
func overnightPowerTick() {
	st := getLastState()
	busy := st == "building" || has("GAME_MODE")
	if busy {
		restoreLowPower("node " + st)
	} else {
		applyLowPower()
	}
}

// wallpaperControl pauses / resumes Wallpaper Engine if it is running (its own -control CLI).
func wallpaperControl(cmd string) {
	if cmd == "pause" && wpPaused || cmd == "play" && !wpPaused {
		return
	}
	path := strings.TrimSpace(outHidden("powershell", "-NoProfile", "-Command", "(Get-Process wallpaper64,wallpaper32 -ErrorAction SilentlyContinue | Select-Object -First 1).Path"))
	if path == "" {
		if cmd == "play" {
			wpPaused = false
		}
		return
	}
	c := exec.Command(path, "-control", cmd)
	if err := c.Start(); err == nil {
		wpPaused = cmd == "pause"
		logLine("overnight: Wallpaper Engine " + cmd)
	}
}
