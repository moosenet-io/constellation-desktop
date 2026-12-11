//go:build !windows

package main

// Keep non-Windows source builds behavior-compatible; this owner migration is
// Windows-only. No new process detector or IPC is installed on other systems.
func lockTraySettings() (func(), error) { return func() {}, nil }
func claimGameAuto() (func(), bool)     { return func() {}, true }
func gameManualToggle()                 { toggle("GAME_MODE"); autoSet = false }
func gameAutoToggle()                   { setSetting("auto_game", boolStr(!getSetting("auto_game", "1").is1())) }
func gameExemption(key, name string, on, fromPicker bool) {
	setExempt(key, on)
	if fromPicker {
		noteRecent([]gameProc{{Key: key, Name: name}})
	}
	refreshGameMenu()
	autoGame()
}
