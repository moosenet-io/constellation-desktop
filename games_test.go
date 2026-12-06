package main

import "testing"

func TestGameFromPath(t *testing.T) {
	cases := []struct{ path, sep, key, name string }{
		{`c:\program files (x86)\steam\steamapps\common\deep rock galactic\fsd\binaries\win64\fsd-win64-shipping.exe`, `\`, "steam:deep rock galactic", "deep rock galactic"},
		{`d:\games\steamlibrary\steamapps\common\rimworld\rimworldwin64.exe`, `\`, "steam:rimworld", "rimworld"},
		{`c:\riot games\league of legends\leagueclient.exe`, `\`, `exe:c:\riot games\league of legends\leagueclient.exe`, "leagueclient"},
		{`/users/x/library/application support/steam/steamapps/common/balatro/balatro.app/contents/macos/love`, "/", "steam:balatro", "balatro"},
	}
	for _, c := range cases {
		g := gameFromPath(c.path, c.sep)
		if g.Key != c.key || g.Name != c.name {
			t.Errorf("%s -> %+v, want %s / %s", c.path, g, c.key, c.name)
		}
	}
}
