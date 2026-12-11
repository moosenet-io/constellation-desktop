//go:build windows

package main

// Rudder gate (operator 2026-12-11 10:30 PT): "Rudder should ONLY turn on before MSFS starts and turns off when MSFS
// session is over... I only use the rudder for MSFS". The Flight Rudder Pedals (USB VID_06A3 PID_0763) jitter at
// centre (~350 HID reports/s), which keeps Windows from ever seeing the PC as idle. The LocalSystem node service
// enables the pedals while MSFS runs and disables them 30 s after it exits. Fixed VID/PID only: no configurable
// device path, no generic device control. ops\control\RUDDER_GATE_OFF = stop gating and leave the pedals enabled.

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"syscall"
	"time"
	"unsafe"

	"golang.org/x/sys/windows"
)

const rudderHWID = `VID_06A3&PID_0763`

var (
	rudderWant     = -1 // -1 unknown, 0 off, 1 on
	rudderMsfsGone time.Time
)

func msfsRunning() bool {
	snap, err := windows.CreateToolhelp32Snapshot(windows.TH32CS_SNAPPROCESS, 0)
	if err != nil {
		return true // unknown: never disable the pedals on a guess
	}
	defer windows.CloseHandle(snap)
	var e windows.ProcessEntry32
	e.Size = uint32(unsafe.Sizeof(e))
	for err = windows.Process32First(snap, &e); err == nil; err = windows.Process32Next(snap, &e) {
		n := strings.ToLower(windows.UTF16ToString(e.ExeFile[:]))
		if n == "flightsimulator.exe" || n == "flightsimulator2024.exe" {
			return true
		}
	}
	return false
}

func rudderLog(s string) {
	f, err := os.OpenFile(filepath.Join(serviceRoot(), "ops", "logs", "rudder.log"), os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
	if err == nil {
		_, _ = f.WriteString(time.Now().Format(time.RFC3339) + " " + s + "\r\n")
		f.Close()
	}
}

func pnputil(args ...string) string {
	c := exec.Command(filepath.Join(os.Getenv("SystemRoot"), "System32", "pnputil.exe"), args...)
	c.SysProcAttr = &syscall.SysProcAttr{HideWindow: true}
	b, _ := c.CombinedOutput()
	return string(b)
}

// rudderUSBInstances returns the USB device instance IDs of the pedals (all present, enabled or disabled).
func rudderUSBInstances() []string {
	var ids []string
	for _, line := range strings.Split(pnputil("/enum-devices"), "\n") {
		line = strings.TrimSpace(line)
		if i := strings.Index(line, ":"); i > 0 && strings.HasPrefix(strings.ToLower(line), "instance id") {
			id := strings.TrimSpace(line[i+1:])
			if strings.HasPrefix(strings.ToUpper(id), `USB\`+rudderHWID+`\`) {
				ids = append(ids, id)
			}
		}
	}
	return ids
}

func rudderSet(on bool, why string) {
	ids := rudderUSBInstances()
	if len(ids) == 0 {
		rudderLog("pedals not present (" + why + ")")
		return
	}
	verb := "/disable-device"
	if on {
		verb = "/enable-device"
	}
	for _, id := range ids {
		out := strings.Join(strings.Fields(pnputil(verb, id)), " ")
		if len(out) > 200 {
			out = out[:200]
		}
		rudderLog(map[bool]string{true: "ON ", false: "OFF "}[on] + id + " (" + why + "): " + out)
	}
}

// rudderGateTick runs on the service's 5 s tick.
func rudderGateTick() {
	if _, err := os.Stat(filepath.Join(serviceRoot(), "ops", "control", "RUDDER_GATE_OFF")); err == nil {
		if rudderWant != 1 {
			rudderWant = 1
			rudderSet(true, "gate off: RUDDER_GATE_OFF present")
		}
		return
	}
	if msfsRunning() {
		rudderMsfsGone = time.Time{}
		if rudderWant != 1 {
			rudderWant = 1
			rudderSet(true, "MSFS running")
		}
		return
	}
	if rudderMsfsGone.IsZero() {
		rudderMsfsGone = time.Now()
	}
	if rudderWant != 0 && (rudderWant == -1 || time.Since(rudderMsfsGone) >= 30*time.Second) {
		rudderWant = 0
		rudderSet(false, "no MSFS session")
	}
}
