// Constellation Desktop -- system-tray control for a MooseNet build/transcode node (Windows + macOS).
//
// The tray is a thin UI over "switch files" in a control directory. A reconciler (the Windows scheduled
// task Controller.ps1, or the tray's own loop on macOS) makes reality match them:
//
//	BUILDER_ON   build watcher should run          GAME_MODE   stop builds + transcodes now
//	TDARR_ON     Tdarr node should run             RUNNER_OFF  Claude ops runner stopped (Windows)
//	APPLY_VMCONFIG  apply new CPU/RAM caps when idle  CANCEL      cancel the running ops script
//	FULL_MODE    Full Power: every CPU thread and all RAM but 6 GB for the build VM (applied when idle)
//
// Claude/Chord flip the same files remotely, so the tray, the operator and the fleet never disagree.
package main

import (
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"fyne.io/systray"
)

var version = "dev" // set by -ldflags at release time

type state struct {
	Game, Builder, Tdarr, RunnerOff, AutoGame bool
	VMRunning, WatcherRunning, TdarrRunning   bool
	Job, Caps, Net, Pending                   string
}

var (
	p        Platform
	mStatus  *systray.MenuItem
	mJob     *systray.MenuItem
	mGame    *systray.MenuItem
	mAuto    *systray.MenuItem
	mBuild   *systray.MenuItem
	mFull    *systray.MenuItem
	mTdarr   *systray.MenuItem
	mRunner  *systray.MenuItem
	mCaps    = map[string]*systray.MenuItem{}
	mNetStat *systray.MenuItem
	mUpdate  *systray.MenuItem
	mAutoSt  *systray.MenuItem
	mStorLoc *systray.MenuItem
	mStorCap *systray.MenuItem
	lastIcon string
	autoSet  bool
)

func main() {
	p = newPlatform()
	if handleArgs() { // --service / --install-service / --uninstall-service (Windows)
		return
	}
	headless = len(os.Args) > 1 && os.Args[1] == "--headless"
	systray.Headless = headless
	if !p.SingleInstance() {
		return // another tray is already running (login autostart + a manual start)
	}
	if err := os.MkdirAll(p.ControlDir(), 0o755); err != nil {
		fmt.Fprintln(os.Stderr, err)
	}
	// Operator 2026-11-29: the tray starts with Windows by default. Only the first run turns it on; after that the
	// "Start with Windows" menu switch is the operator's choice.
	if headless { // Aperture Desktop owns startup and draws the tray; drop our own login entry once
		if p.Autostart() {
			if msg := p.SetAutostart(false); msg != "" {
				logLine("headless autostart off: " + msg)
			}
		}
	} else if getSetting("autostart", "").s == "" {
		if msg := p.SetAutostart(true); msg != "" {
			logLine("autostart: " + msg)
		}
		setSetting("autostart", "1")
	}
	systray.Run(onReady, func() {})
}

func onReady() {
	systray.SetTooltip("MooseNet Constellation Desktop")
	setIcon("starting")
	mStatus = systray.AddMenuItem("Status: ...", "")
	mStatus.Disable()
	mJob = systray.AddMenuItem("Job: none", "")
	mJob.Disable()
	systray.AddSeparator()

	mGame = systray.AddMenuItemCheckbox("Game Mode (pause builds + transcodes)", "", false)
	mAuto = systray.AddMenuItemCheckbox("Auto Game Mode when a game is running", "", true)
	mBuild = systray.AddMenuItemCheckbox("Builder enabled", "", false)
	mFull = systray.AddMenuItemCheckbox("Full Power while away (all CPU + RAM)", "", false)
	mTdarr = systray.AddMenuItemCheckbox("Tdarr transcoding enabled", "", false)
	if p.HasOpsRunner() {
		mRunner = systray.AddMenuItemCheckbox("Claude ops runner enabled", "", true)
	}
	mCancel := systray.AddMenuItem("Cancel the running ops script", "")
	if !p.HasOpsRunner() {
		mCancel.Hide()
	}
	systray.AddSeparator()

	mRes := systray.AddMenuItem("Build resources", "")
	for _, c := range p.CapChoices() {
		mCaps[c] = mRes.AddSubMenuItemCheckbox(capLabel(c), "", false)
	}
	buildGameMenu()
	buildAnnounceMenu()
	mStor := systray.AddMenuItem("Build storage", "")
	mStorLoc = mStor.AddSubMenuItem("Location: ...", "")
	mStorLoc.Disable()
	mStorCap = mStor.AddSubMenuItem("Size cap: ...", "")
	mStorCap.Disable()
	mStorPick := mStor.AddSubMenuItem("Choose build storage folder...", "Move the build VM's disk (applied when no build runs and Game Mode is off)")
	mStorPrune := mStor.AddSubMenuItem("Prune build files now", "")
	if !p.StorageSupported() {
		mStorPick.Disable()
	}
	mNet := systray.AddMenuItem("Network", "")
	mNetStat = mNet.AddSubMenuItem("Tailscale: ...", "")
	mNetStat.Disable()
	mTsUp := mNet.AddSubMenuItem("Tailscale: connect", "")
	mTsDown := mNet.AddSubMenuItem("Tailscale: disconnect", "")
	mTsGet := mNet.AddSubMenuItem("Get Tailscale...", "")
	mWg := mNet.AddSubMenuItem("Open WireGuard", "")
	mJobLan := mNet.AddSubMenuItem("Job server: reset to install default", "")
	mJobTest := mNet.AddSubMenuItem("Test job server connection", "")
	systray.AddSeparator()

	mSvc := systray.AddMenuItem("Node service: ...", "Keeps the build door's SSH path working (Windows service, runs without the tray)")
	mSvcInstall := systray.AddMenuItem("Install node service (one admin prompt)", "")
	if !p.HasOpsRunner() {
		mSvc.Hide()
		mSvcInstall.Hide()
	} else {
		mSvc.Disable()
		go func() {
			for {
				st := nodeServiceState()
				mSvc.SetTitle("Node service: " + st)
				if st == "not installed" {
					mSvcInstall.Show()
				} else {
					mSvcInstall.Hide()
				}
				time.Sleep(30 * time.Second)
			}
		}()
		go func() {
			for range mSvcInstall.ClickedCh {
				notify(installNodeServiceElevated())
			}
		}()
	}
	mAutoSt = systray.AddMenuItemCheckbox("Start with Windows", "", p.Autostart())
	if headless {
		mAutoSt.Hide() // Aperture Desktop starts the node with Windows
	}
	mLogs := systray.AddMenuItem("Open logs folder", "")
	mFolder := systray.AddMenuItem("Open node folder", "")
	mUpdate = systray.AddMenuItem("Check for updates (v"+version+")", "")
	mQuit := systray.AddMenuItem("Exit tray (node keeps its state)", "")

	go func() {
		for {
			select {
			case <-mGame.ClickedCh:
				gameManualToggle()
			case <-mAuto.ClickedCh:
				gameAutoToggle()
			case <-mBuild.ClickedCh:
				toggle("BUILDER_ON")
			case <-mFull.ClickedCh:
				toggle("FULL_MODE")
				p.FullModeChanged()
				if has("FULL_MODE") {
					notify("Full Power on: the build VM gets all CPU and RAM once no build is running")
				} else {
					notify("Full Power off: normal caps return once no build is running")
				}
			case <-mTdarr.ClickedCh:
				toggle("TDARR_ON")
			case <-runnerCh():
				toggle("RUNNER_OFF")
			case <-mCancel.ClickedCh:
				touch("CANCEL")
				notify("Cancel requested")
			case <-mTsUp.ClickedCh:
				notify(p.Tailscale("up"))
			case <-mTsDown.ClickedCh:
				notify(p.Tailscale("down"))
			case <-mTsGet.ClickedCh:
				p.Open("https://tailscale.com/download")
			case <-mWg.ClickedCh:
				p.OpenWireGuard()
			case <-mJobLan.ClickedCh:
				if d := getSetting("job_server_default", "").s; d != "" {
					notify(p.SetJobServer(d))
				} else {
					notify("No install default job server is set")
				}
			case <-mJobTest.ClickedCh:
				notify(testURL(getSetting("job_server", getSetting("job_server_default", "").s).s))
			case <-mAutoSt.ClickedCh:
				on := !p.Autostart()
				if msg := p.SetAutostart(on); msg != "" {
					notify(msg)
				}
				setSetting("autostart", boolStr(on))
			case <-mStorPick.ClickedCh:
				go pickStorage()
			case <-mStorPrune.ClickedCh:
				touch("PRUNE_NOW")
				p.Reconcile()
				notify("Pruning build files (keeps anything a running build uses)")
			case <-mLogs.ClickedCh:
				p.Open(p.LogDir())
			case <-mFolder.ClickedCh:
				p.Open(p.Root())
			case <-mUpdate.ClickedCh:
				go func() { notify(checkUpdate(true)) }()
			case <-mQuit.ClickedCh:
				announceOffline("tray exited")
				systray.Quit()
				return
			}
			refresh()
		}
	}()
	for c, mi := range mCaps {
		c, mi := c, mi
		go func() {
			for range mi.ClickedCh {
				notify(p.SetCaps(c))
				touch("APPLY_VMCONFIG")
				p.Reconcile()
				refresh()
			}
		}()
	}
	go func() {
		t := time.NewTicker(10 * time.Second)
		for ; ; <-t.C {
			autoGame()
			if !p.HasOpsRunner() { // macOS: the tray is the reconciler; Windows has the per-minute controller task
				p.Reconcile()
			}
			refresh()
		}
	}()
	if headless {
		go headlessBridge()
	}
	startBackground() // Windows: hidden ops runner + minute reconciler (no script windows, no scheduled task)
	go func() {
		for {
			if getSetting("auto_update", "1").is1() {
				if msg := checkUpdate(false); msg != "" {
					notify(msg)
				}
			}
			time.Sleep(6 * time.Hour)
		}
	}()
}

func runnerCh() <-chan struct{} {
	if mRunner == nil {
		return nil
	}
	return mRunner.ClickedCh
}

// current game picture, read by the status line and the announcer
var (
	curGames    []gameProc // games running now (exempt or not)
	curBlocking []gameProc // the ones that switch Game Mode on
	gamesMu     sync.Mutex
)

func autoGame() {
	release, ok := claimGameAuto()
	if !ok {
		return
	}
	defer release()
	gs := p.RunningGames(splitList(getSetting("game_names", "").s), splitList(getSetting("game_ignore", defaultIgnore).s))
	var blocking []gameProc
	uniq := map[string]bool{}
	var running []gameProc
	for _, g := range gs {
		if uniq[g.Key] {
			continue
		}
		uniq[g.Key] = true
		running = append(running, g)
		if !exempt(g.Key) {
			blocking = append(blocking, g)
		}
	}
	gamesMu.Lock()
	changed := len(running) != len(curGames)
	curGames, curBlocking = running, blocking
	gamesMu.Unlock()
	if len(running) > 0 {
		noteRecent(running)
		if changed {
			refreshGameMenu()
		}
	}
	if !getSetting("auto_game", "1").is1() {
		return
	}
	playing := len(blocking) > 0
	game := has("GAME_MODE")
	if playing && !game {
		touch("GAME_MODE")
		autoSet = true
		p.Reconcile()
		notify(blocking[0].Name + " started: builds and transcodes paused")
		announceNow()
	} else if !playing && game && autoSet {
		remove("GAME_MODE")
		autoSet = false
		p.Reconcile()
		if len(running) > 0 {
			notify(running[0].Name + " is exempt: work may resume")
		} else {
			notify("Game closed: work may resume")
		}
		announceNow()
	}
}

const defaultIgnore = "wallpaper_engine,wallpaper32.exe,wallpaper64.exe,webwallpaper32.exe,steamwebhelper.exe,steamvr"

func refresh() {
	s := p.Status()
	s.Game, s.Builder, s.Tdarr, s.RunnerOff = has("GAME_MODE"), has("BUILDER_ON"), has("TDARR_ON"), has("RUNNER_OFF")
	st, label := "off", "Builder off"
	switch {
	case s.Game:
		st, label = "game", "Game Mode (paused)"
	case s.Job != "":
		st, label = "building", "Building"
	case s.TdarrRunning:
		st, label = "building", "Transcoding"
	case s.Builder && s.WatcherRunning:
		st, label = "idle", "Idle, waiting for jobs"
	case s.Builder || s.Tdarr:
		st, label = "starting", "Starting..."
	}
	if has("FULL_MODE") && !s.Game {
		label += " (Full Power)"
	}
	setLastState(st)
	label = recordState(st, label, s)
	mStatus.SetTitle("Status: " + label)
	job := s.Job
	if job == "" {
		job = "none"
	}
	extra := ""
	if p.HasOpsRunner() {
		extra = "   |   Runner: " + onOff(!s.RunnerOff)
	}
	mJob.SetTitle("Job: " + job + "   |   Tdarr: " + onOff(s.TdarrRunning) + extra)
	check(mGame, s.Game)
	check(mAuto, getSetting("auto_game", "1").is1())
	check(mBuild, s.Builder)
	check(mFull, has("FULL_MODE"))
	check(mTdarr, s.Tdarr)
	if mRunner != nil {
		check(mRunner, !s.RunnerOff)
	}
	for c, mi := range mCaps {
		check(mi, c == s.Caps)
	}
	mNetStat.SetTitle("Tailscale: " + s.Net)
	loc := p.StorageDir()
	if want := getSetting("build_dir", "").s; want != "" && has("APPLY_STORAGE") && !strings.EqualFold(strings.TrimRight(want, `\/`), strings.TrimRight(loc, `\/`)) {
		loc += "  ->  " + want + " (pending)"
	}
	mStorLoc.SetTitle("Location: " + loc)
	mStorCap.SetTitle("Size cap: " + getSetting("build_cap_gb", "300").s + " GB, auto-pruned after builds")
	check(mAutoSt, p.Autostart())
	if st != lastIcon {
		setIcon(st)
		lastIcon = st
	}
	nodeTip = tooltipWithFans("MooseNet node: " + label)
	systray.SetTooltip(nodeTip)
}

// ---------- control files
func ctl(f string) string { return filepath.Join(p.ControlDir(), f) }
func has(f string) bool   { _, err := os.Stat(ctl(f)); return err == nil }
func touch(f string)      { _ = os.WriteFile(ctl(f), []byte(time.Now().Format(time.RFC3339)), 0o644) }
func remove(f string)     { _ = os.Remove(ctl(f)) }
func toggle(f string) {
	if f == "BUILDER_ON" {
		builderFlagToggle()
		return
	}
	if has(f) {
		remove(f)
	} else {
		touch(f)
	}
	p.Reconcile()
}

type setting struct{ s string }

func (v setting) is1() bool { return v.s == "1" }

func settingsPath() string { return ctl("tray-settings.ini") }
func getSetting(k, d string) setting {
	release, err := lockTraySettings()
	if err != nil {
		logLine("settings read refused: " + err.Error())
		return setting{d}
	}
	defer release()
	b, err := readSharedNodeFile(settingsPath())
	if err != nil {
		return setting{d}
	}
	for _, l := range strings.Split(string(b), "\n") {
		l = strings.TrimRight(l, "\r")
		if strings.HasPrefix(l, k+"=") {
			return setting{strings.TrimPrefix(l, k+"=")}
		}
	}
	return setting{d}
}
func setSetting(k, v string) {
	release, err := lockTraySettings()
	if err != nil {
		logLine("settings write refused: " + err.Error())
		return
	}
	defer release()
	b, readErr := readSharedNodeFile(settingsPath())
	if readErr != nil && !os.IsNotExist(readErr) {
		logLine("settings write read failed: " + readErr.Error())
		return
	}
	var out []string
	for _, l := range strings.Split(string(b), "\n") {
		l = strings.TrimRight(l, "\r")
		if l != "" && !strings.HasPrefix(l, k+"=") {
			out = append(out, l)
		}
	}
	out = append(out, k+"="+v)
	if err := writeSharedNodeFile(settingsPath(), []byte(strings.Join(out, "\n")+"\n")); err != nil {
		logLine("settings replace failed: " + err.Error())
	}
}

// ---------- small helpers
func check(m *systray.MenuItem, on bool) {
	if on {
		m.Check()
	} else {
		m.Uncheck()
	}
}
func onOff(b bool) string {
	if b {
		return "on"
	}
	return "off"
}
func boolStr(b bool) string {
	if b {
		return "1"
	}
	return "0"
}
func capLabel(c string) string {
	parts := strings.SplitN(c, "/", 2)
	return parts[0] + " threads / " + parts[1] + " GB"
}
func splitList(s string) []string {
	var out []string
	for _, x := range strings.Split(s, ",") {
		if x = strings.ToLower(strings.TrimSpace(x)); x != "" {
			out = append(out, x)
		}
	}
	return out
}
func notify(msg string) {
	if msg == "" {
		return
	}
	logLine("notify: " + msg)
	p.Notify("MooseNet node", msg)
}
func logLine(s string) {
	_ = os.MkdirAll(p.LogDir(), 0o755)
	f, err := os.OpenFile(filepath.Join(p.LogDir(), "tray.log"), os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
	if err == nil {
		fmt.Fprintf(f, "%s %s\n", time.Now().Format(time.RFC3339), s)
		f.Close()
	}
}

// pickStorage: folder picker -> build_dir setting + APPLY_STORAGE; the reconciler moves the VM disk when it is safe.
func pickStorage() {
	start := getSetting("build_dir", p.StorageDir()).s
	dir := p.PickFolder("Choose where the build VM keeps its disk (fastest drive; capped at "+getSetting("build_cap_gb", "300").s+" GB)", start)
	if dir == "" {
		return
	}
	setSetting("build_dir", dir)
	if getSetting("build_cap_gb", "").s == "" {
		setSetting("build_cap_gb", "300")
	}
	touch("APPLY_STORAGE")
	p.Reconcile()
	notify("Build storage will move to " + dir + " once no build is running and Game Mode is off")
	refresh()
}
