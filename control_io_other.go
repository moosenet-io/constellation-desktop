//go:build !windows

package main

import "os"

func readSharedNodeFile(path string) ([]byte, error)  { return os.ReadFile(path) }
func writeSharedNodeFile(path string, b []byte) error { return os.WriteFile(path, b, 0o644) }
