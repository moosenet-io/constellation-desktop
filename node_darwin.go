//go:build darwin

package main

// macOS has no ops runner, node service or legacy scheduled task; the tray already reconciles on its own ticker.
func handleArgs() bool                   { return false }
func startBackground()                   {}
func nodeServiceState() string           { return "" }
func installNodeServiceElevated() string { return "" }

func setLastState(string) {}
func tooltipWithFans(t string) string { return t }
