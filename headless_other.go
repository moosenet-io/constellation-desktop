//go:build !windows

package main

// Headless mode is Windows-only for now (Aperture Desktop is Windows-first).
var (
	headless bool
	nodeTip  string
)

func headlessBridge() {}
