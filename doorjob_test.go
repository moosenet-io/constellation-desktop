package main

import "testing"

func TestDoorJob(t *testing.T) {
	cases := map[string]string{"": "", "0 0": "", "0 2": "", "3 0": "door build", "5 1": "door build", "9 3": "door builds x3", "garbage": ""}
	for in, want := range cases {
		if got := doorJob(in); got != want {
			t.Errorf("doorJob(%q)=%q want %q", in, got, want)
		}
	}
}
