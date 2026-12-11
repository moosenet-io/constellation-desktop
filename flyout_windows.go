//go:build windows

package main

// MooseNet flyout: left/right click on the tray icon opens the rich panel (FanApp.exe --flyout) instead of the
// native menu. Shift + right click still opens the classic menu. The panel talks back through two files in the
// node control folder: tray-state.ini (written here every second: checkbox states) and TRAY_CMD (read here: one
// command per line, e.g. "game", "full", "overnight", "normal", "fanmax", "fanauto", "tdarr", "build", "auto",
// "classic-menu"), which are executed as if the matching menu item was clicked.

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"fyne.io/systray"
)

var (
	flyoutMu   sync.Mutex
	flyoutLast time.Time
)

func trayChecked(m *systray.MenuItem) string {
	if m != nil && m.Checked() {
		return "1"
	}
	return "0"
}

func startFlyout() {
	systray.OnTrayClick = func(right bool) bool {
		if right {
			if r, _, _ := procGetAsyncKey.Call(0x10); r&0x8000 != 0 { // Shift held: classic menu
				return false
			}
		}
		flyoutMu.Lock()
		defer flyoutMu.Unlock()
		if time.Since(flyoutLast) < 400*time.Millisecond {
			return true
		}
		flyoutLast = time.Now()
		exe := filepath.Join(fanRoot, "bin", "FanApp.exe")
		if _, err := os.Stat(exe); err != nil {
			return false
		}
		side := "left"
		if right {
			side = "right"
		}
		go func() { _ = exec.Command(exe, "--flyout", side).Start() }()
		return true
	}
	startPanelState()
}

// startPanelState publishes control\tray-state.ini every second and takes control\TRAY_CMD words (Stream Deck, the
// dock's Night/Game chips, FanApp flyout). Runs in tray AND headless mode (operator 2026-12-11 01:20 PT: under Aperture
// the Deck's Overnight did nothing because only the tray's flyout start ran this loop).
var panelOnce sync.Once

func startPanelState() {
	panelOnce.Do(func() { go panelStateLoop() })
}

func panelStateLoop() {
	{
		for {
			body := fmt.Sprintf("game=%s\r\nauto_game=%s\r\nbuilder=%s\r\nfull_power=%s\r\ntdarr=%s\r\novernight=%s\r\nfan_max=%s\r\nupdated=%s\r\n",
				trayChecked(mGame), trayChecked(mAuto), trayChecked(mBuild), trayChecked(mFull), trayChecked(mTdarr),
				trayChecked(mModeOvernight), trayChecked(mFanMax), time.Now().UTC().Format(time.RFC3339))
			_ = os.WriteFile(ctl("tray-state.ini"), []byte(body), 0o644)
			// commands from the panel
			if b, err := os.ReadFile(ctl("TRAY_CMD")); err == nil {
				_ = os.Remove(ctl("TRAY_CMD"))
				for _, line := range strings.Split(strings.ReplaceAll(string(b), "\r", ""), "\n") {
					trayCommand(strings.TrimSpace(line))
				}
			}
			time.Sleep(time.Second)
		}
	}
}

func click(m *systray.MenuItem) {
	if m == nil {
		return
	}
	go func() {
		select {
		case m.ClickedCh <- struct{}{}:
		case <-time.After(3 * time.Second):
		}
	}()
}

func trayCommand(c string) {
	switch c {
	case "":
		return
	case "game":
		click(mGame)
	case "auto":
		click(mAuto)
	case "build":
		click(mBuild)
	case "full":
		click(mFull)
	case "tdarr":
		click(mTdarr)
	case "overnight":
		click(mModeOvernight)
	case "normal":
		click(mModeNormal)
	case "fanmax":
		click(mFanMax)
	case "fanauto":
		click(mFanAuto)
	case "classic-menu":
		systray.ShowNativeMenu()
	}
	logLine("flyout command: " + c)
}
