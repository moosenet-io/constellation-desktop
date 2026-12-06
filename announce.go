package main

// Broadcast mode (operator 2026-11-29 21:58 PT: "broadcast mode, not a special key"): by default the status goes out
// as a UDP broadcast on the home LAN (port 47474, every private-range interface except Tailscale/WSL), so no address
// and no key are needed. A Terminus address (HTTP POST) is optional on top of that.
//
// Announce mode (operator 2026-11-29): the tray posts this node's live status to Terminus -- online, building,
// transcoding, idle, Game Mode, builder off, offline -- every 15 s and the moment it changes, so the build door can
// stop sending work to a node that is gaming or switched off instead of finding out by timing out.
//
// The message carries no secret and grants nothing: Terminus may use it only to send LESS work here (a node that
// says "game-mode" or "offline" is skipped); whether work is sent at all still rests on the door's own checks.
// The last message is also written to ops\control\.presence.json so it can be checked locally.

import (
	"bytes"
	"encoding/json"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"time"

	"fyne.io/systray"
)

const presenceSchema = "moosenet.node-presence.v1"
const announceEvery = 15 * time.Second

type presence struct {
	Schema      string    `json:"schema"`
	Node        string    `json:"node"`
	Online      bool      `json:"online"`
	State       string    `json:"state"` // offline | game-mode | building | transcoding | idle | starting | builder-off
	Label       string    `json:"label"`
	GameMode    bool      `json:"game_mode"`
	GameModeBy  string    `json:"game_mode_by,omitempty"` // auto | manual
	Games       []string  `json:"games_running,omitempty"`
	ExemptGames []string  `json:"exempt_games_running,omitempty"`
	BuilderOn   bool      `json:"builder_on"`
	AcceptsWork bool      `json:"accepts_work"`
	Job         string    `json:"job,omitempty"`
	Tdarr       bool      `json:"tdarr_running"`
	FullPower   bool      `json:"full_power"`
	StorageDir  string    `json:"storage_dir,omitempty"`
	StorageCap  string    `json:"storage_cap_gb,omitempty"`
	Tray        string    `json:"tray_version"`
	SentAt      time.Time `json:"sent_at"`
	TTLSecs     int       `json:"ttl_secs"` // treat as unknown after this
}

var (
	presMu       sync.Mutex
	lastPres     presence
	lastSentKey  string
	lastErr      string
	lastOK       time.Time
	announceKick = make(chan struct{}, 1)
	mAnnounce    *systray.MenuItem
	mAnnStat     *systray.MenuItem
)

func nodeName() string {
	if n := getSetting("node_name", "").s; n != "" {
		return n
	}
	h, _ := os.Hostname()
	return strings.ToLower(h)
}

// recordState is called by refresh() with the computed status; it returns the label shown in the menu.
func recordState(st, label string, s state) string {
	gamesMu.Lock()
	running, blocking := curGames, curBlocking
	gamesMu.Unlock()
	var names, ex []string
	isBlock := map[string]bool{}
	for _, g := range blocking {
		isBlock[g.Key] = true
	}
	for _, g := range running {
		names = append(names, g.Name)
		if !isBlock[g.Key] {
			ex = append(ex, g.Name)
		}
	}
	if !s.Game && len(ex) > 0 {
		label += "  (playing " + strings.Join(ex, ", ") + ": exempt)"
	}
	ps := map[string]string{"off": "builder-off", "game": "game-mode", "idle": "idle", "starting": "starting"}[st]
	if st == "building" {
		ps = "building"
		if s.Job == "" && s.TdarrRunning {
			ps = "transcoding"
		}
	}
	by := ""
	if s.Game {
		by = "manual"
		if autoSet {
			by = "auto"
		}
	}
	pr := presence{
		Schema: presenceSchema, Node: nodeName(), Online: true, State: ps, Label: label,
		GameMode: s.Game, GameModeBy: by, Games: names, ExemptGames: ex,
		BuilderOn: s.Builder, AcceptsWork: s.Builder && !s.Game, Job: s.Job, Tdarr: s.TdarrRunning,
		FullPower: has("FULL_MODE"), StorageDir: p.StorageDir(), StorageCap: getSetting("build_cap_gb", "300").s,
		Tray: version, TTLSecs: 45,
	}
	presMu.Lock()
	changed := pr.State != lastPres.State || pr.GameMode != lastPres.GameMode || pr.Job != lastPres.Job ||
		strings.Join(pr.Games, ",") != strings.Join(lastPres.Games, ",")
	lastPres = pr
	presMu.Unlock()
	if changed {
		announceNow()
	}
	return label
}

func announceNow() {
	select {
	case announceKick <- struct{}{}:
	default:
	}
}

func announceOn() bool { return getSetting("announce", "1").is1() }

func buildAnnounceMenu() {
	m := systray.AddMenuItem("Announce to Terminus", "")
	mAnnounce = m.AddSubMenuItemCheckbox("Announce this node's status", "", announceOn())
	mAnnStat = m.AddSubMenuItem("Announce: ...", "")
	mAnnStat.Disable()
	mAddr := m.AddSubMenuItem("Set Terminus address...", "Where status messages are sent")
	go func() {
		for {
			select {
			case <-mAnnounce.ClickedCh:
				setSetting("announce", boolStr(!announceOn()))
				if !announceOn() {
					announceOffline("announce switched off") // last word, so Terminus does not wait for the TTL
				}
				announceNow()
				refreshAnnounceMenu()
			case <-mAddr.ClickedCh:
				cur := getSetting("announce_url", "").s
				v, ok := p.Prompt("Terminus status address", "Address that receives this node's status (http://host:port/path):", cur)
				if ok {
					v = strings.TrimSpace(v)
					if v != "" && !strings.HasPrefix(v, "http://") && !strings.HasPrefix(v, "https://") {
						notify("The address must start with http:// or https://")
						continue
					}
					setSetting("announce_url", v)
					announceNow()
					refreshAnnounceMenu()
				}
			}
		}
	}()
	go announceLoop()
	refreshAnnounceMenu()
}

func refreshAnnounceMenu() {
	if mAnnounce == nil {
		return
	}
	check(mAnnounce, announceOn())
	presMu.Lock()
	e, ok := lastErr, lastOK
	presMu.Unlock()
	url := getSetting("announce_url", "").s
	switch {
	case !announceOn():
		mAnnStat.SetTitle("Announce: off")
	case url == "":
		mAnnStat.SetTitle("Announce: " + bcastStatus())
	case e != "":
		mAnnStat.SetTitle("Announce: last send failed (" + e + ")")
	case !ok.IsZero():
		mAnnStat.SetTitle("Announce: " + bcastStatus() + " + sent to Terminus " + ok.Format("15:04:05"))
	default:
		mAnnStat.SetTitle("Announce: starting")
	}
}

func announceLoop() {
	t := time.NewTicker(announceEvery)
	for {
		select {
		case <-t.C:
		case <-announceKick:
		}
		presMu.Lock()
		pr := lastPres
		presMu.Unlock()
		if pr.Schema == "" || !announceOn() {
			continue
		}
		sendPresence(pr)
		refreshAnnounceMenu()
	}
}

var httpc = &http.Client{Timeout: 5 * time.Second}

func sendPresence(pr presence) {
	pr.SentAt = time.Now().UTC()
	b, _ := json.Marshal(pr)
	_ = os.WriteFile(filepath.Join(p.ControlDir(), ".presence.json"), append(b, '\n'), 0o644)
	broadcastPresence(b)
	url := getSetting("announce_url", "").s
	if url == "" {
		return
	}
	resp, err := httpc.Post(url, "application/json", bytes.NewReader(b))
	msg := ""
	if err != nil {
		msg = "unreachable"
	} else {
		resp.Body.Close()
		if resp.StatusCode/100 != 2 {
			msg = "HTTP " + resp.Status
		}
	}
	presMu.Lock()
	prev := lastErr
	lastErr = msg
	if msg == "" {
		lastOK = time.Now()
	}
	presMu.Unlock()
	if msg != prev {
		if msg != "" {
			logLine("announce: " + msg + " (" + url + ")")
		} else {
			logLine("announce: sending to " + url)
		}
	}
}

// announceOffline sends one final "offline" message (tray exit, announce switched off).
func announceOffline(why string) {
	presMu.Lock()
	pr := lastPres
	presMu.Unlock()
	if pr.Schema == "" {
		pr = presence{Schema: presenceSchema, Node: nodeName(), Tray: version, TTLSecs: 45}
	}
	pr.Online, pr.State, pr.Label, pr.AcceptsWork, pr.Job = false, "offline", "Offline: "+why, false, ""
	sendPresence(pr)
}

// ---------- LAN broadcast
var (
	bcastConn net.PacketConn
	bcastLast string // human status for the menu
)

func bcastPort() int {
	if n, err := strconv.Atoi(getSetting("announce_port", "47474").s); err == nil && n > 0 && n < 65536 {
		return n
	}
	return 47474
}

// lanBroadcastAddrs: the broadcast address of every up, private-range IPv4 interface (skips loopback, Tailscale, WSL).
func lanBroadcastAddrs() []net.IP {
	var out []net.IP
	ifs, _ := net.Interfaces()
	for _, in := range ifs {
		n := strings.ToLower(in.Name)
		if in.Flags&net.FlagUp == 0 || in.Flags&net.FlagLoopback != 0 || in.Flags&net.FlagBroadcast == 0 ||
			strings.Contains(n, "tailscale") || strings.Contains(n, "wsl") || strings.Contains(n, "vethernet") {
			continue
		}
		addrs, _ := in.Addrs()
		for _, a := range addrs {
			ipn, ok := a.(*net.IPNet)
			if !ok {
				continue
			}
			ip := ipn.IP.To4()
			if ip == nil || !ip.IsPrivate() || len(ipn.Mask) != 4 {
				continue
			}
			b := make(net.IP, 4)
			for i := range ip {
				b[i] = ip[i] | ^ipn.Mask[i]
			}
			out = append(out, b)
		}
	}
	return out
}

func broadcastPresence(b []byte) {
	if !getSetting("announce_broadcast", "1").is1() {
		bcastLast = "LAN broadcast off"
		return
	}
	if bcastConn == nil {
		c, err := net.ListenPacket("udp4", ":0")
		if err != nil {
			bcastLast = "LAN broadcast unavailable"
			return
		}
		bcastConn = c
	}
	port := bcastPort()
	sent := 0
	for _, ip := range lanBroadcastAddrs() {
		if _, err := bcastConn.WriteTo(b, &net.UDPAddr{IP: ip, Port: port}); err == nil {
			sent++
		}
	}
	if sent == 0 {
		bcastLast = "no LAN to broadcast on"
	} else {
		bcastLast = "broadcasting on LAN :" + strconv.Itoa(port) + " as " + nodeName()
	}
}

func bcastStatus() string {
	if bcastLast == "" {
		return "starting"
	}
	return bcastLast
}
