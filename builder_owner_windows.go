//go:build windows

package main

import (
	"encoding/json"
	"errors"
	"golang.org/x/sys/windows"
	"os"
	"syscall"
	"time"
)

func builderRPC(command map[string]any) error {
	h, err := windows.CreateFile(syscall.StringToUTF16Ptr(`\\.\pipe\ApertureBuilderV1`), windows.GENERIC_READ|windows.GENERIC_WRITE, 0, nil, windows.OPEN_EXISTING, windows.FILE_FLAG_OVERLAPPED|windows.SECURITY_SQOS_PRESENT|windows.SECURITY_IDENTIFICATION, 0)
	if err != nil {
		return errors.New("Rust Builder intent owner unavailable; refresh state, no Go fallback")
	}
	defer windows.CloseHandle(h)
	mode := uint32(windows.PIPE_READMODE_MESSAGE)
	if err = windows.SetNamedPipeHandleState(h, &mode, nil, nil); err != nil {
		return err
	}
	raw, err := json.Marshal(command)
	if err != nil {
		return err
	}
	if _, err = gameRPCIO(h, raw, true); err != nil {
		return err
	}
	b := make([]byte, 4096)
	n, err := gameRPCIO(h, b, false)
	if err != nil {
		return err
	}
	var reply map[string]json.RawMessage
	if err = json.Unmarshal(b[:n], &reply); err != nil {
		return err
	}
	if _, err = gameRPCIO(h, []byte("!"), true); err != nil {
		return err
	}
	if value, ok := reply["Err"]; ok {
		var text string
		_ = json.Unmarshal(value, &text)
		return errors.New(text)
	}
	if _, ok := reply["Ok"]; !ok {
		return errors.New("invalid power owner reply")
	}
	return nil
}

// Every existing BUILDER_ON toggle ingress passes here. No Rust WSL actuator
// is added: A2 Game and this request both use the same existing Controller.
func builderFlagToggle() {
	release, err := gameLease(`Local\MooseNetBuilderOwnerV1`)
	if err != nil {
		notify(err.Error())
		return
	}
	if nodeOwnerRust("builder") {
		release()
		if err = builderRPC(map[string]any{"command": "builder_toggle"}); err != nil {
			notify(err.Error() + "; refresh requested flag before retrying")
			return
		}
		p.Reconcile()
		return
	}
	defer release()
	_, err = os.Stat(ctl("BUILDER_ON"))
	if err == nil {
		err = os.Remove(ctl("BUILDER_ON"))
	} else if os.IsNotExist(err) {
		err = writeSharedNodeFile(ctl("BUILDER_ON"), []byte(time.Now().Format(time.RFC3339)))
	}
	if err != nil {
		notify("Builder request failed: " + err.Error())
		return
	}
	p.Reconcile()
}
