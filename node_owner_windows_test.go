//go:build windows

package main

import "testing"

func TestApertureOwnerContract(t *testing.T) {
	for _, input := range []string{"", "owner.ops=go", "owner.ops=Rust", "owner.ops=other", "owner.ops=rust\nowner.ops=go", "owner.ops=rust\nowner.ops=rust"} {
		if parseNodeOwner([]byte(input), "ops") {
			t.Fatalf("must remain Go owned: %q", input)
		}
	}
	if !parseNodeOwner([]byte("; comment\n owner.ops = rust \nowner.game=go"), "ops") {
		t.Fatal("exact single Rust owner should be recognized")
	}
	if parseNodeOwner([]byte("owner.game=rust"), "ops") {
		t.Fatal("module ownership leaked")
	}
}
