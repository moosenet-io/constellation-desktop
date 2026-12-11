//go:build windows

package main

// Headless mode (operator 2026-12-11 00:15 PT: move Terminus Desktop into Aperture Desktop, strangler fig).
// "constellation-desktop --headless" runs every tray function (game mode, builder, Tdarr, ops runner, announce,
// overnight, power, fans, storage, updates) without its own notification-area icon. Aperture Desktop draws the
// tray and the panel from ops\control\node-menu.json (written every second) and sends clicks through
// ops\control\NODE_CMD ("click <id>" or a flyout word such as "game"), one per line.

import (
	"encoding/json"
	"os"
	"strconv"
	"strings"
	"time"

	"fyne.io/systray"
)

var (
	headless bool
	nodeTip  string
)

type nodeMenu struct {
	Version string             `json:"version"`
	Updated string             `json:"updated"`
	State   string             `json:"state"`
	Tooltip string             `json:"tooltip"`
	Items   []systray.SnapItem `json:"items"`
}

func headlessBridge() {
	startPanelState() // preserve upstream 4febc96: tray-state.ini and TRAY_CMD under headless
	logLine("headless: Aperture Desktop draws the tray; menu model at node-menu.json, commands via NODE_CMD")
	last := ""
	for {
		if b, err := os.ReadFile(ctl("NODE_CMD")); err == nil {
			_ = os.Remove(ctl("NODE_CMD"))
			for _, line := range strings.Split(strings.ReplaceAll(string(b), "\r", ""), "\n") {
				line = strings.TrimSpace(line)
				if strings.HasPrefix(line, "click ") {
					if id, err := strconv.ParseUint(strings.TrimSpace(line[6:]), 10, 32); err == nil {
						if !systray.ClickID(uint32(id)) {
							logLine("headless: click refused for item " + line[6:])
						}
					}
				} else if line != "" {
					trayCommand(line)
				}
			}
		}
		m := nodeMenu{Version: version, Updated: time.Now().UTC().Format(time.RFC3339), State: lastIcon, Tooltip: nodeTip, Items: systray.Snapshot()}
		if b, err := json.Marshal(m); err == nil {
			key := string(b[strings.Index(string(b), `"state"`):]) // skip the timestamp when deciding to rewrite
			if key != last || time.Now().Second()%10 == 0 {
				last = key
				publishApertureMenu(b)
				tmp := ctl("node-menu.json.tmp")
				if os.WriteFile(tmp, b, 0o644) == nil {
					_ = os.Rename(tmp, ctl("node-menu.json"))
				}
			}
		}
		time.Sleep(500 * time.Millisecond)
	}
}
