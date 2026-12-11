//go:build windows

package main

import (
	"syscall"
	"testing"
	"time"
)

func TestSharedReplaceLimits(t *testing.T) {
	for _, code := range []syscall.Errno{5, 32, 2} {
		n := 0
		elapsed := time.Duration(0)
		waits := []time.Duration{}
		err := retrySharedReplace(func() error { n++; return code }, func() time.Duration { return elapsed }, func(d time.Duration) error { waits = append(waits, d); elapsed += d; return nil })
		want := 5
		if code == 2 {
			want = 1
		}
		if err == nil || n != want || elapsed > 75*time.Millisecond {
			t.Fatalf("code %v attempts %d waits %v", code, n, waits)
		}
	}
}
func TestSharedReplaceLateWaitStops(t *testing.T) {
	n := 0
	elapsed := time.Duration(0)
	err := retrySharedReplace(func() error { n++; return syscall.Errno(32) }, func() time.Duration { return elapsed }, func(d time.Duration) error { elapsed = 121 * time.Millisecond; return nil })
	if err == nil || n != 1 {
		t.Fatal("late wait started another attempt")
	}
}
