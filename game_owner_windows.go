//go:build windows

package main

// A2 sits on top of A1 + A1.1 and upstream0754865. Never enable the owner
// until this matching Go guard and the Rust actor have both been installed.
import (
	"encoding/json"
	"errors"
	"fmt"
	"golang.org/x/sys/windows"
	"os"
	"runtime"
	"syscall"
)

func gameLease(name string) (func(), error) {
	runtime.LockOSThread()
	h, err := windows.CreateMutex(nil, false, syscall.StringToUTF16Ptr(name))
	if err == windows.ERROR_ALREADY_EXISTS && h != 0 {
		err = nil // existing named mutex: valid handle, not a failure
	}
	if err != nil {
		runtime.UnlockOSThread()
		return nil, err
	}
	result, err := windows.WaitForSingleObject(h, 5000)
	if err != nil || (result != windows.WAIT_OBJECT_0 && result != windows.WAIT_ABANDONED) {
		windows.CloseHandle(h)
		runtime.UnlockOSThread()
		return nil, errors.New("game/settings lease unavailable")
	}
	return func() { windows.ReleaseMutex(h); windows.CloseHandle(h); runtime.UnlockOSThread() }, nil
}
func lockTraySettings() (func(), error) { return gameLease(`Local\MooseNetTraySettingsV1`) }

type gameRPC struct {
	Command  string `json:"command"`
	Key      string `json:"key,omitempty"`
	Name     string `json:"name,omitempty"`
	On       bool   `json:"on,omitempty"`
	Remember bool   `json:"remember,omitempty"`
}

// Overlapped bounded I/O, no permanent elevated helper, no pipe wait polling.
// Never retry a command automatically: a reply can be lost after its commit.
func gameRPCIO(h windows.Handle, b []byte, write bool) (uint32, error) {
	event, err := windows.CreateEvent(nil, 1, 0, nil)
	if err != nil {
		return 0, err
	}
	defer windows.CloseHandle(event)
	ov := windows.Overlapped{HEvent: event}
	var n uint32
	if write {
		err = windows.WriteFile(h, b, &n, &ov)
	} else {
		err = windows.ReadFile(h, b, &n, &ov)
	}
	if err == windows.ERROR_IO_PENDING {
		status, e := windows.WaitForSingleObject(event, 2000)
		if e != nil || status != windows.WAIT_OBJECT_0 {
			windows.CancelIoEx(h, &ov)
			windows.WaitForSingleObject(event, windows.INFINITE)
			runtime.KeepAlive(b)
			return 0, errors.New("game RPC timed out; refresh state before retrying")
		}
		err = windows.GetOverlappedResult(h, &ov, &n, false)
	}
	runtime.KeepAlive(b)
	return n, err
}
func sendGameRPC(command gameRPC) error {
	// SECURITY_IDENTIFICATION prevents a same-user pipe imposter from using
	// this client to impersonate a more privileged token.
	h, err := windows.CreateFile(syscall.StringToUTF16Ptr(`\\.\pipe\ApertureGameV1`), windows.GENERIC_READ|windows.GENERIC_WRITE, 0, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OVERLAPPED|windows.SECURITY_SQOS_PRESENT|windows.SECURITY_IDENTIFICATION, 0)
	if err != nil {
		return fmt.Errorf("Rust game owner unavailable: %w", err)
	}
	defer windows.CloseHandle(h)
	mode := uint32(windows.PIPE_READMODE_MESSAGE)
	if err = windows.SetNamedPipeHandleState(h, &mode, nil, nil); err != nil {
		return err
	}
	// Go's omitempty would discard on=false, but Rust requires the explicit
	// boolean for an exemption mutation, so use a separate exact object.
	var raw []byte
	if command.Command == "exempt" {
		raw, err = json.Marshal(map[string]any{"command": "exempt", "key": command.Key, "name": command.Name, "on": command.On, "remember": command.Remember})
	} else {
		raw, err = json.Marshal(map[string]any{"command": command.Command})
	}
	if err != nil {
		return err
	}
	if len(raw) > 4096 {
		return errors.New("game request too large")
	}
	if _, err = gameRPCIO(h, raw, true); err != nil {
		return err
	}
	reply := make([]byte, 4096)
	n, err := gameRPCIO(h, reply, false)
	if err != nil {
		return err
	}
	var result map[string]json.RawMessage
	if err = json.Unmarshal(reply[:n], &result); err != nil {
		return err
	}
	if _, err = gameRPCIO(h, []byte("!"), true); err != nil {
		return err
	}
	if e, ok := result["Err"]; ok {
		var text string
		_ = json.Unmarshal(e, &text)
		return errors.New(text)
	}
	if _, ok := result["Ok"]; !ok {
		return errors.New("invalid game owner reply")
	}
	return nil
}
func gameForward(command gameRPC) bool {
	if err := sendGameRPC(command); err != nil {
		notify(err.Error() + "; refresh state, no automatic retry")
		return false
	}
	return true
}
func gameManualToggle() {
	release, err := gameLease(`Local\MooseNetGameOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("game") {
		release()
		gameForward(gameRPC{Command: "toggle"})
		return
	}
	defer release()
	toggle("GAME_MODE")
	autoSet = false
}
func gameAutoToggle() {
	release, err := gameLease(`Local\MooseNetGameOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("game") {
		release()
		gameForward(gameRPC{Command: "auto_toggle"})
		return
	}
	defer release()
	setSetting("auto_game", boolStr(!getSetting("auto_game", "1").is1()))
}
func gameExemption(key, name string, on, fromPicker bool) {
	release, err := gameLease(`Local\MooseNetGameOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("game") {
		release()
		if gameForward(gameRPC{Command: "exempt", Key: key, Name: name, On: on, Remember: fromPicker}) {
			if fromPicker {
				notify("Exempted " + name + ": builds keep running while it plays")
			} else if on {
				notify("Builds keep running while " + name + " plays")
			}
		}
		refreshGameMenu()
		return
	}
	setExempt(key, on)
	if fromPicker {
		noteRecent([]gameProc{{Key: key, Name: name}})
		notify("Exempted " + name + ": builds keep running while it plays")
	} else if on {
		notify("Builds keep running while " + name + " plays")
	}
	refreshGameMenu()
	release()
	autoGame()
}
func claimGameAuto() (func(), bool) {
	release, err := gameLease(`Local\MooseNetGameOwnerV1`)
	if err != nil {
		logLine(err.Error())
		return nil, false
	}
	if nodeOwnerRust("game") {
		autoSet = false
		consumeRustGameState()
		release()
		return nil, false
	}
	return release, true
}

// Controller/build/Tdarr and LAN announce are not ported by A2. Keep them as
// explicit Go adapters consuming Rust's committed snapshot. This reuses the
// original autoGame tick (no new polling loop); only Rust writes GAME_MODE.
func consumeRustGameState() {
	b, err := readSharedNodeFile(ctl("game-state.json"))
	if err != nil || len(b) > 65536 {
		return
	}
	var s struct {
		Version  int        `json:"version"`
		Owner    string     `json:"owner"`
		Running  []gameProc `json:"running"`
		Blocking []gameProc `json:"blocking"`
		ChangeID string     `json:"change_id"`
		Reason   string     `json:"reason"`
	}
	if json.Unmarshal(b, &s) != nil || s.Version != 1 || s.Owner != "rust" {
		return
	}
	gamesMu.Lock()
	curGames = s.Running
	curBlocking = s.Blocking
	gamesMu.Unlock()
	refreshGameMenu()
	if s.ChangeID == "" {
		return
	}
	ack, _ := readSharedNodeFile(ctl("game-reconciled"))
	if string(ack) == s.ChangeID {
		return
	}
	p.Reconcile()
	if s.Reason != "manual" {
		notify(s.Reason)
	}
	announceNow()
	if err = os.WriteFile(ctl("game-reconciled"), []byte(s.ChangeID), 0o644); err != nil {
		logLine("game reconcile receipt: " + err.Error())
	}
}
