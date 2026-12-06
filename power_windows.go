//go:build windows

package main

// Power mode + fan integration (operator 2026-12-06 01:45 PT):
//   - Quiet builds: while the node builds and no game runs, cap the CPU at 99% max processor state (turns boost off:
//     ~160 W -> ~100 W, all threads still used) so the fans can stay near their floor. Games always get full boost:
//     Game Mode pauses builds and the mode returns to Performance at once.
//   - Pressure valve: when the build door's queue is deep, builds get full boost (more home headroom, fewer AWS bursts).
//   - Manual: Auto / Quiet builds / Performance from the tray.
// The tray decides; the MooseNetNode service (LocalSystem) applies it with powercfg, so it works with UAC on.
// The fan controller (MooseNetFan service, B:\MooseNet\fan) is shown and steered from this tray too.

import (
	"encoding/json"
	"fmt"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"time"

	"fyne.io/systray"
)

var (
	lastState   string // set by refresh(): building / idle / game / off / starting
	lastStateMu sync.Mutex
	queueDepth  = -1 // build-door queue (offloadable jobs), -1 = unknown
	queueMu     sync.Mutex
)

func setLastState(st string) { lastStateMu.Lock(); lastState = st; lastStateMu.Unlock() }
func getLastState() string  { lastStateMu.Lock(); defer lastStateMu.Unlock(); return lastState }

const fanRoot = `B:\MooseNet\fan`

func powerTarget(st string, game bool, q int) (pct int, why string) {
	mode := getSetting("power_mode", "auto").s
	switch mode {
	case "performance":
		return 100, "manual: Performance"
	case "quiet":
		if game {
			return 100, "game running (Quiet builds never touches games)"
		}
		return 99, "manual: Quiet builds"
	}
	if game || st != "building" {
		return 100, "not building"
	}
	hi, _ := strconv.Atoi(getSetting("power_queue_high", "10").s)
	if q >= hi {
		return 100, fmt.Sprintf("door queue %d >= %d: full boost (pressure valve)", q, hi)
	}
	return 99, "building, door queue low: quiet builds (boost off)"
}

// ---- tray side ----

var (
	mPower                            *systray.MenuItem
	mPwrAuto, mPwrQuiet, mPwrPerf     *systray.MenuItem
	mFanStat, mFanMax, mFanAuto, mFanWin *systray.MenuItem
)

func startPowerAndFans() {
	mPowerRoot := systray.AddMenuItem("Power mode", "")
	mPower = mPowerRoot.AddSubMenuItem("Now: ...", "")
	mPower.Disable()
	mPwrAuto = mPowerRoot.AddSubMenuItemCheckbox("Auto (quiet builds, full boost when the queue is deep or a game runs)", "", false)
	mPwrQuiet = mPowerRoot.AddSubMenuItemCheckbox("Quiet builds (boost off while building)", "", false)
	mPwrPerf = mPowerRoot.AddSubMenuItemCheckbox("Performance (always full boost)", "", false)
	mFans := systray.AddMenuItem("Fans", "")
	mFanStat = mFans.AddSubMenuItem("Fans: ...", "")
	mFanStat.Disable()
	mFanAuto = mFans.AddSubMenuItemCheckbox("Automatic (water temperature)", "", true)
	mFanMax = mFans.AddSubMenuItemCheckbox("Max cooling for 30 minutes", "", false)
	mFanWin = mFans.AddSubMenuItem("Open fan settings", "")
	go func() {
		for {
			select {
			case <-mPwrAuto.ClickedCh:
				setSetting("power_mode", "auto")
			case <-mPwrQuiet.ClickedCh:
				setSetting("power_mode", "quiet")
			case <-mPwrPerf.ClickedCh:
				setSetting("power_mode", "performance")
			case <-mFanAuto.ClickedCh:
				_ = os.Remove(filepath.Join(fanRoot, "state", "override.txt"))
			case <-mFanMax.ClickedCh:
				_ = os.WriteFile(filepath.Join(fanRoot, "state", "override.txt"), []byte("mode=max\r\nuntil="+time.Now().UTC().Add(30*time.Minute).Format(time.RFC3339)+"\r\n"), 0o644)
			case <-mFanWin.ClickedCh:
				p.Open(filepath.Join(fanRoot, "config", "fanctl.ini"))
			}
			powerTick()
		}
	}()
	go func() {
		for {
			pollQueue()
			time.Sleep(60 * time.Second)
		}
	}()
	go func() {
		for {
			powerTick()
			time.Sleep(10 * time.Second)
		}
	}()
}

// pollQueue reads the build door's queue depth. The door publishes queue.json next to the job server's ready list
// (job_server .../ready/ -> .../queue.json: {"queued":n,"offloadable":n,"ts":...}); unknown until that exists.
func pollQueue() {
	js := getSetting("job_server", getSetting("job_server_default", "").s).s
	q := -1
	if js != "" {
		u := strings.TrimSuffix(strings.TrimSuffix(js, "/"), "/ready") + "/queue.json"
		c := http.Client{Timeout: 5 * time.Second}
		if r, err := c.Get(u); err == nil {
			var v struct {
				Queued      int `json:"queued"`
				Offloadable int `json:"offloadable"`
			}
			if r.StatusCode == 200 && json.NewDecoder(r.Body).Decode(&v) == nil {
				q = v.Offloadable
				if q == 0 {
					q = v.Queued
				}
			}
			r.Body.Close()
		}
	}
	queueMu.Lock()
	queueDepth = q
	queueMu.Unlock()
}

func powerTick() {
	queueMu.Lock()
	q := queueDepth
	queueMu.Unlock()
	game := has("GAME_MODE")
	pct, why := powerTarget(getLastState(), game, q)
	want := fmt.Sprintf("%d", pct)
	if b, _ := os.ReadFile(ctl("POWER_TARGET")); strings.TrimSpace(string(b)) != want {
		_ = os.WriteFile(ctl("POWER_TARGET"), []byte(want), 0o644)
		logLine(fmt.Sprintf("power: max processor state %d%% (%s)", pct, why))
	}
	qs := "unknown"
	if q >= 0 {
		qs = fmt.Sprint(q)
	}
	label := "Full boost"
	if pct < 100 {
		label = "Quiet builds (boost off)"
	}
	if mPower != nil {
		mPower.SetTitle(fmt.Sprintf("Now: %s | door queue %s", label, qs))
		mode := getSetting("power_mode", "auto").s
		setCheck(mPwrAuto, mode == "auto")
		setCheck(mPwrQuiet, mode == "quiet")
		setCheck(mPwrPerf, mode == "performance")
	}
	fanMenuRefresh()
}

func setCheck(m *systray.MenuItem, on bool) {
	if on {
		m.Check()
	} else {
		m.Uncheck()
	}
}

func fanMenuRefresh() {
	if mFanStat == nil {
		return
	}
	b, err := os.ReadFile(filepath.Join(fanRoot, "state", "status.txt"))
	if err != nil {
		mFanStat.SetTitle("Fans: fan service not reporting")
		return
	}
	kv := map[string]string{}
	for _, l := range strings.Split(string(b), "\n") {
		if i := strings.Index(l, "="); i > 0 {
			kv[strings.TrimSpace(l[:i])] = strings.TrimSpace(l[i+1:])
		}
	}
	if t, err := time.Parse(time.RFC3339Nano, kv["updated"]); err != nil || time.Since(t) > 20*time.Second {
		mFanStat.SetTitle("Fans: fan service not reporting (BIOS control)")
		return
	}
	mFanStat.SetTitle(fmt.Sprintf("Fans: %s | water ~%s C | rad %s%% | pump %s%%", kv["mode"], kv["water_est_c"], kv["radiator_pct"], kv["pump_pct"]))
	setCheck(mFanMax, kv["mode"] == "max")
	setCheck(mFanAuto, kv["mode"] != "max")
}

// ---- service side (LocalSystem): apply POWER_TARGET with powercfg ----

var appliedPower string

func applyPowerTarget() {
	b, err := os.ReadFile(filepath.Join(serviceRoot(), "ops", "control", "POWER_TARGET"))
	want := strings.TrimSpace(string(b))
	if err != nil || (want != "99" && want != "100") {
		want = "100" // no instruction (tray not running) -> never leave the CPU capped
	}
	if st, err := os.Stat(filepath.Join(serviceRoot(), "ops", "control", "POWER_TARGET")); err == nil && time.Since(st.ModTime()) > 10*time.Minute {
		want = "100" // stale instruction (tray gone) -> full boost
	}
	if want == appliedPower {
		return
	}
	for _, k := range []string{"/setacvalueindex", "/setdcvalueindex"} {
		_ = hidden("powercfg", k, "SCHEME_CURRENT", "SUB_PROCESSOR", "PROCTHROTTLEMAX", want).Run()
	}
	_ = hidden("powercfg", "/setactive", "SCHEME_CURRENT").Run()
	appliedPower = want
	f, err := os.OpenFile(filepath.Join(serviceRoot(), "ops", "logs", "power.log"), os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
	if err == nil {
		fmt.Fprintf(f, "%s max processor state -> %s%%\r\n", time.Now().Format(time.RFC3339), want)
		f.Close()
	}
}
