//go:build !windows

package main

func builderFlagToggle() {
	if has("BUILDER_ON") {
		remove("BUILDER_ON")
	} else {
		touch("BUILDER_ON")
	}
	p.Reconcile()
}
