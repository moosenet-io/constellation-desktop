//go:build windows

package main

import (
	"testing"
	"time"
)

func TestInvalidPowerTargetNeverReachesWindowsAPI(t *testing.T) {
	// Invalid inputs return before a DLL is loaded or any power API is called.
	for _, value := range []string{"", "60", "101", "99 & anything", "-1"} {
		if applyPowerPercent(value) == nil {
			t.Fatalf("accepted %q", value)
		}
	}
}
func TestRustPowerProducerLease(t *testing.T) {
	now := time.Unix(1000, 0)
	if powerLeaseExpiredAt(now.Add(-90*time.Second), now) {
		t.Fatal("boundary must remain valid")
	}
	if !powerLeaseExpiredAt(now.Add(-91*time.Second), now) {
		t.Fatal("stale lease accepted")
	}
	if !powerLeaseExpiredAt(now.Add(6*time.Second), now) {
		t.Fatal("future lease accepted")
	}
	if powerLeaseExpiredAt(now, now) {
		t.Fatal("fresh lease rejected")
	}
}
