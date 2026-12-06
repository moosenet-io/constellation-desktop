package main

// Per-game exemptions (operator 2026-11-29): a game on the exemption list does not switch on Game Mode, so builds
// keep running while it plays. The menu lists the games seen recently; "Add a game by its .exe" covers games not
// played yet. A Steam game is keyed by its library folder (steam:<folder>), so its launcher and helper processes
// count as the same game; anything else is keyed by its full program path (exe:<path>).

import (
	"path/filepath"
	"sort"
	"strings"

	"fyne.io/systray"
)

type gameProc struct{ Key, Name string }

const maxRecentGames = 12

// gameFromPath turns a lower-cased program path into its game key and display name.
func gameFromPath(path, sep string) gameProc {
	marker := sep + "steamapps" + sep + "common" + sep
	if i := strings.Index(path, marker); i >= 0 {
		rest := path[i+len(marker):]
		folder := rest
		if j := strings.Index(rest, sep); j >= 0 {
			folder = rest[:j]
		}
		return gameProc{Key: "steam:" + folder, Name: folder}
	}
	base := path
	if j := strings.LastIndex(path, sep); j >= 0 {
		base = path[j+1:]
	}
	return gameProc{Key: "exe:" + path, Name: strings.TrimSuffix(base, filepath.Ext(base))}
}

// Lists are stored with "|" (program paths can hold commas). Names keep their original case for display.
func listSetting(k string) []string {
	var out []string
	for _, v := range strings.Split(getSetting(k, "").s, "|") {
		if v = strings.TrimSpace(v); v != "" {
			out = append(out, v)
		}
	}
	return out
}
func setList(k string, v []string) { setSetting(k, strings.Join(v, "|")) }

func exempt(key string) bool {
	for _, e := range listSetting("game_exempt") {
		if strings.EqualFold(e, key) {
			return true
		}
	}
	return false
}

func setExempt(key string, on bool) {
	var out []string
	for _, e := range listSetting("game_exempt") {
		if !strings.EqualFold(e, key) {
			out = append(out, e)
		}
	}
	if on {
		out = append(out, key)
	}
	sort.Strings(out)
	setList("game_exempt", out)
}

// recent games: "key>Name" entries, newest first.
func recentGames() []gameProc {
	var out []gameProc
	for _, r := range listSetting("recent_games") {
		k, n, ok := strings.Cut(r, ">")
		if !ok {
			n = k
		}
		out = append(out, gameProc{Key: k, Name: n})
	}
	return out
}

func noteRecent(gs []gameProc) {
	cur := recentGames()
	next := []gameProc{}
	seen := map[string]bool{}
	for _, g := range append(append([]gameProc{}, gs...), cur...) {
		if seen[g.Key] {
			continue
		}
		seen[g.Key] = true
		next = append(next, g)
	}
	if len(next) > maxRecentGames {
		next = next[:maxRecentGames]
	}
	// only write when the order or contents changed (the settings file is shared with the controller)
	same := len(next) == len(cur)
	for i := 0; same && i < len(next); i++ {
		same = next[i].Key == cur[i].Key
	}
	if same {
		return
	}
	var v []string
	for _, g := range next {
		v = append(v, g.Key+">"+strings.ReplaceAll(g.Name, "|", "/"))
	}
	setList("recent_games", v)
}

// ---------- menu: Game exemptions submenu with one checkbox slot per recent game
var (
	gameSlots     []*systray.MenuItem
	gameSlotKeys  = make([]string, maxRecentGames)
	gameSlotNames = make([]string, maxRecentGames)
)

func buildGameMenu() {
	m := systray.AddMenuItem("Game exemptions", "Checked games don't pause builds")
	h := m.AddSubMenuItem("Checked games keep builds running", "")
	h.Disable()
	for i := 0; i < maxRecentGames; i++ {
		it := m.AddSubMenuItemCheckbox("-", "", false)
		it.Hide()
		gameSlots = append(gameSlots, it)
		go func(i int, it *systray.MenuItem) {
			for range it.ClickedCh {
				k := gameSlotKeys[i]
				if k == "" {
					continue
				}
				on := !exempt(k)
				setExempt(k, on)
				if on {
					notify("Builds keep running while " + gameSlotNames[i] + " plays")
				}
				refreshGameMenu()
				autoGame()
			}
		}(i, it)
	}
	none := m.AddSubMenuItem("(no games seen yet)", "")
	none.Disable()
	gameSlotNone = none
	add := m.AddSubMenuItem("Add a game by its .exe...", "Pick a game's program file to exempt it")
	go func() {
		for range add.ClickedCh {
			path := p.PickExe("Pick the game's program (.exe) to exempt from Game Mode")
			if path == "" {
				continue
			}
			sep := `\`
			if !strings.Contains(path, `\`) {
				sep = "/"
			}
			g := gameFromPath(strings.ToLower(path), sep)
			if g.Key[:4] == "exe:" { // keep the file's own capitalisation for the menu label
				b := filepath.Base(path)
				g.Name = strings.TrimSuffix(b, filepath.Ext(b))
			}
			setExempt(g.Key, true)
			noteRecent([]gameProc{g})
			refreshGameMenu()
			notify("Exempted " + g.Name + ": builds keep running while it plays")
			autoGame()
		}
	}()
	refreshGameMenu()
}

var gameSlotNone *systray.MenuItem

func refreshGameMenu() {
	rs := recentGames()
	for i, it := range gameSlots {
		if i < len(rs) {
			gameSlotKeys[i], gameSlotNames[i] = rs[i].Key, rs[i].Name
			it.SetTitle(rs[i].Name)
			check(it, exempt(rs[i].Key))
			it.Show()
		} else {
			gameSlotKeys[i] = ""
			it.Hide()
		}
	}
	if gameSlotNone != nil {
		if len(rs) == 0 {
			gameSlotNone.Show()
		} else {
			gameSlotNone.Hide()
		}
	}
}
