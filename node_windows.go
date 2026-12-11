//go:build windows

package main

// Windows node services that used to be separate scripts and windows (operator 2026-12-06: "a self contained app
// that can do the work, not a bunch of system tasks and secret windows"):
//
//   - Ops runner: runs Claude's maintenance scripts from ops\inbox, hidden, one at a time, with full logs
//     (replaces the visible Ops-Runner.ps1 window; same folders, same log/done/json layout).
//   - Reconciler: runs Controller.ps1 hidden every minute from the tray (replaces the scheduled task).
//   - MooseNetNode service (LocalSystem): keeps the build door's SSH path alive. Windows sometimes drops the
//     approved portproxy bind (LAN :2222 -> WSL sshd) after a reboot; the service re-binds it. Installed once from
//     the tray menu (one admin prompt).

import (
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"sort"
	"strings"
	"syscall"
	"time"

	"golang.org/x/sys/windows/svc"
	"golang.org/x/sys/windows/svc/mgr"
)

const (
	nodeSvcName   = "MooseNetNode"
	legacyTask    = "MooseNet Builder Controller"
	opsTimeoutMin = 45
)

// handleArgs runs the non-tray entry points. It returns true when the process should exit afterwards.
func handleArgs() bool {
	if len(os.Args) < 2 {
		return false
	}
	switch os.Args[1] {
	case "--service":
		_ = svc.Run(nodeSvcName, &nodeService{})
		return true
	case "--install-service":
		writeResult("install-service", installNodeService())
		return true
	case "--uninstall-service":
		writeResult("uninstall-service", uninstallNodeService())
		return true
	}
	return false
}

func writeResult(what, msg string) {
	_ = os.WriteFile(filepath.Join(p.LogDir(), what+".result"), []byte(time.Now().Format(time.RFC3339)+" "+msg+"\r\n"), 0o644)
}

// ---------------- tray side ----------------

func startBackground() {
	_ = os.MkdirAll(p.LogDir(), 0o755)
	go retireLegacyTask()
	startPowerAndFans()
	startSystemModes()
	go opsRunner()
	go func() {
		t := time.NewTicker(60 * time.Second)
		for ; ; <-t.C {
			touch("RUNNER_IN_TRAY") // Controller.ps1: stop any old Ops-Runner.ps1 window and do not start one
			p.Reconcile()
		}
	}()
}

// The per-minute scheduled task is replaced by the tray's own minute ticker: disable it (kept, not deleted).
func retireLegacyTask() {
	ps := "$t=Get-ScheduledTask -TaskName '" + legacyTask + "' -ErrorAction SilentlyContinue; if ($t -and $t.State -ne 'Disabled') { Disable-ScheduledTask -TaskName '" + legacyTask + "' | Out-Null; 'disabled' }"
	if out := strings.TrimSpace(outHidden("powershell", "-NoProfile", "-Command", ps)); out != "" {
		logLine("legacy controller task: " + out + " (the tray reconciles every minute now)")
	}
}

func outHidden(name string, args ...string) string { return out(name, args...) }

func nodeServiceState() string {
	m, err := mgr.Connect()
	if err != nil {
		return "unknown"
	}
	defer m.Disconnect()
	s, err := m.OpenService(nodeSvcName)
	if err != nil {
		return "not installed"
	}
	defer s.Close()
	st, err := s.Query()
	if err != nil {
		return "unknown"
	}
	if st.State == svc.Running {
		return "running"
	}
	return "stopped"
}

// installNodeServiceElevated re-launches this exe elevated (one UAC prompt) to install the service.
func installNodeServiceElevated() string {
	exe, _ := os.Executable()
	ps := fmt.Sprintf("Start-Process -FilePath '%s' -ArgumentList '--install-service' -Verb RunAs -Wait", strings.ReplaceAll(exe, "'", "''"))
	_ = hidden("powershell", "-NoProfile", "-Command", ps).Run()
	b, _ := os.ReadFile(filepath.Join(p.LogDir(), "install-service.result"))
	if len(b) == 0 {
		return "Node service: install cancelled"
	}
	return "Node service: " + strings.TrimSpace(string(b))
}

func installNodeService() string {
	exe, err := os.Executable()
	if err != nil {
		return "error: " + err.Error()
	}
	m, err := mgr.Connect()
	if err != nil {
		return "error (needs admin): " + err.Error()
	}
	defer m.Disconnect()
	if s, err := m.OpenService(nodeSvcName); err == nil {
		s.Close()
		return "already installed"
	}
	s, err := m.CreateService(nodeSvcName, exe, mgr.Config{
		DisplayName: "MooseNet Node",
		Description: "Constellation Desktop node service: keeps the build-door SSH path (LAN :2222 -> build VM) working and applies the tray's power mode (quiet builds / full boost).",
		StartType:   mgr.StartAutomatic,
	}, "--service")
	if err != nil {
		return "error: " + err.Error()
	}
	defer s.Close()
	_ = s.SetRecoveryActions([]mgr.RecoveryAction{{Type: mgr.ServiceRestart, Delay: 5 * time.Second}, {Type: mgr.ServiceRestart, Delay: 30 * time.Second}}, 3600)
	if err := s.Start(); err != nil {
		return "installed, start failed: " + err.Error()
	}
	return "installed and running"
}

func uninstallNodeService() string {
	m, err := mgr.Connect()
	if err != nil {
		return "error (needs admin): " + err.Error()
	}
	defer m.Disconnect()
	s, err := m.OpenService(nodeSvcName)
	if err != nil {
		return "not installed"
	}
	defer s.Close()
	_, _ = s.Control(svc.Stop)
	if err := s.Delete(); err != nil {
		return "error: " + err.Error()
	}
	return "removed"
}

// opsRunner: same contract as the old Ops-Runner.ps1 (operator-visible files, nothing listens on the network).
func opsRunner() {
	ops := filepath.Join(p.Root(), "ops")
	in, done, logs, ctl := filepath.Join(ops, "inbox"), filepath.Join(ops, "done"), filepath.Join(ops, "logs"), filepath.Join(ops, "control")
	for _, d := range []string{in, done, logs, ctl} {
		_ = os.MkdirAll(d, 0o755)
	}
	stdin := filepath.Join(ops, "empty-stdin.txt")
	if _, err := os.Stat(stdin); err != nil {
		_ = os.WriteFile(stdin, nil, 0o644)
	}
	runLog := func(s string) {
		f, err := os.OpenFile(filepath.Join(logs, "runner.log"), os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
		if err == nil {
			fmt.Fprintf(f, "%s %s\r\n", time.Now().Format(time.RFC3339Nano), s)
			f.Close()
		}
	}
	runLog(fmt.Sprintf("ops-runner up (tray v%s, pid=%d)", version, os.Getpid()))
	for {
		time.Sleep(5 * time.Second)
		if has("RUNNER_OFF") || nodeOwnerRust("ops") {
			continue
		}
		files, _ := filepath.Glob(filepath.Join(in, "*.ps1"))
		sort.Strings(files)
		for _, f := range files {
			runOne(f, done, logs, ctl, stdin, runLog)
		}
	}
}

func runOne(f, done, logs, ctl, stdin string, runLog func(string)) {
	if nodeOwnerRust("ops") {
		return
	}
	release, ok := claimOpsJob()
	if !ok {
		return
	}
	defer release()
	if _, err := os.Stat(f); err != nil {
		return
	} // Rust may have consumed it while waiting
	name := strings.TrimSuffix(filepath.Base(f), ".ps1")
	if _, err := os.Stat(filepath.Join(done, name+".json")); err == nil {
		runLog("refused completed name collision: " + filepath.Base(f))
		return
	}
	if _, err := os.Stat(filepath.Join(done, filepath.Base(f))); err == nil {
		runLog("refused completed name collision: " + filepath.Base(f))
		return
	}
	locked, err := openOpsScript(f)
	if err != nil {
		return
	}
	defer locked.Close()
	sum := fileSHA256(f)
	runLog(fmt.Sprintf("RUN %s sha=%s", filepath.Base(f), sum))
	stdout, _ := os.Create(filepath.Join(logs, name+".log"))
	stderr, _ := os.Create(filepath.Join(logs, name+".log.err"))
	in, _ := os.Open(stdin)
	c := exec.Command("powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", f)
	c.Dir = p.Root()
	c.Stdout, c.Stderr, c.Stdin = stdout, stderr, in
	c.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: 0x08000000}
	busy := filepath.Join(ctl, ".busy")
	_ = os.WriteFile(busy, []byte(filepath.Base(f)), 0o644)
	t0 := time.Now()
	rc := ""
	if err := c.Start(); err != nil {
		rc = "start-failed: " + err.Error()
	} else {
		ch := make(chan error, 1)
		go func() { ch <- c.Wait() }()
		deadline := time.After(opsTimeoutMin * time.Minute)
	loop:
		for {
			select {
			case err := <-ch:
				rc = fmt.Sprint(c.ProcessState.ExitCode())
				_ = err
				break loop
			case <-deadline:
				_ = hidden("taskkill", "/T", "/F", "/PID", fmt.Sprint(c.Process.Pid)).Run()
				rc = "timeout"
				<-ch
				break loop
			case <-time.After(2 * time.Second):
				if _, err := os.Stat(filepath.Join(ctl, "CANCEL")); err == nil {
					_ = os.Remove(filepath.Join(ctl, "CANCEL"))
					_ = hidden("taskkill", "/T", "/F", "/PID", fmt.Sprint(c.Process.Pid)).Run()
					rc = "cancelled"
					<-ch
					break loop
				}
			}
		}
	}
	stdout.Close()
	stderr.Close()
	in.Close()
	locked.Close()
	_ = os.Remove(busy)
	secs := int(time.Since(t0).Seconds())
	j, _ := json.MarshalIndent(map[string]any{"name": filepath.Base(f), "sha256": sum, "rc": rc, "secs": secs, "ended": time.Now().Format(time.RFC3339Nano)}, "", "    ")
	_ = os.WriteFile(filepath.Join(done, name+".json"), j, 0o644)
	_ = os.Rename(f, filepath.Join(done, filepath.Base(f)))
	runLog(fmt.Sprintf("DONE %s rc=%s secs=%d", filepath.Base(f), rc, secs))
}

// ---------------- service side (LocalSystem) ----------------

type nodeService struct{}

func (s *nodeService) Execute(args []string, req <-chan svc.ChangeRequest, st chan<- svc.Status) (bool, uint32) {
	st <- svc.Status{State: svc.StartPending}
	st <- svc.Status{State: svc.Running, Accepts: svc.AcceptStop | svc.AcceptShutdown}
	t := time.NewTicker(60 * time.Second)
	defer t.Stop()
	pt := time.NewTicker(5 * time.Second)
	defer pt.Stop()
	rt := time.NewTicker(1 * time.Second) // rudder gate: catch MSFS start fast
	defer rt.Stop()
	healDoorSSH()
	applyPowerTarget()
	for {
		select {
		case c := <-req:
			switch c.Cmd {
			case svc.Interrogate:
				st <- c.CurrentStatus
			case svc.Stop, svc.Shutdown:
				st <- svc.Status{State: svc.StopPending}
				_ = os.WriteFile(filepath.Join(serviceRoot(), "ops", "control", "POWER_TARGET"), []byte("100"), 0o644)
				appliedPower = ""
				applyPowerTarget() // never leave the CPU capped when the service stops
				rudderSet(true, "service stopping") // never leave the pedals disabled
				return false, 0
			}
		case <-t.C:
			healDoorSSH()
		case <-pt.C:
			applyPowerTarget()
		case <-rt.C:
			rudderGateTick()
		}
	}
}

// Door SSH settings (approved 2026-11-27: pvf1-only firewall rule, LAN :2222 -> 127.0.0.1:2222). Override in
// <node>\ops\control\door-ssh.conf with "lan=<ip>" / "port=<n>" lines.
func doorSSHConf() (lan, port string) {
	lan, port = "192.168.0.12", "2222"
	b, err := os.ReadFile(filepath.Join(serviceRoot(), "ops", "control", "door-ssh.conf"))
	if err == nil {
		for _, l := range strings.Split(string(b), "\n") {
			kv := strings.SplitN(strings.TrimSpace(l), "=", 2)
			if len(kv) == 2 && kv[0] == "lan" {
				lan = strings.TrimSpace(kv[1])
			}
			if len(kv) == 2 && kv[0] == "port" {
				port = strings.TrimSpace(kv[1])
			}
		}
	}
	return
}

func serviceRoot() string { exe, _ := os.Executable(); return filepath.Dir(exe) }

func dialOK(addr string) bool {
	c, err := net.DialTimeout("tcp", addr, 2*time.Second)
	if err != nil {
		return false
	}
	c.Close()
	return true
}

func healDoorSSH() {
	lan, port := doorSSHConf()
	if dialOK(net.JoinHostPort(lan, port)) {
		return // listening on the LAN address: nothing to do
	}
	if !dialOK(net.JoinHostPort("127.0.0.1", port)) {
		return // build VM's sshd is not up (builder off / game mode): nothing to forward to yet
	}
	ifs, _ := net.InterfaceAddrs()
	present := false
	for _, a := range ifs {
		if strings.HasPrefix(a.String(), lan+"/") {
			present = true
		}
	}
	if !present {
		return // LAN address not up yet (early boot)
	}
	_ = hidden("net", "start", "iphlpsvc").Run()
	_ = hidden("netsh", "interface", "portproxy", "delete", "v4tov4", "listenaddress="+lan, "listenport="+port).Run()
	_ = hidden("netsh", "interface", "portproxy", "add", "v4tov4", "listenaddress="+lan, "listenport="+port, "connectaddress=127.0.0.1", "connectport="+port).Run()
	time.Sleep(2 * time.Second)
	ok := dialOK(net.JoinHostPort(lan, port))
	f, err := os.OpenFile(filepath.Join(serviceRoot(), "ops", "logs", "door-ssh-heal.log"), os.O_APPEND|os.O_CREATE|os.O_WRONLY, 0o644)
	if err == nil {
		fmt.Fprintf(f, "%s re-bound portproxy %s:%s ok=%v\r\n", time.Now().Format(time.RFC3339), lan, port, ok)
		f.Close()
	}
}

func fileSHA256(path string) string {
	b, err := os.ReadFile(path)
	if err != nil {
		return ""
	}
	return fmt.Sprintf("%x", sha256.Sum256(b))
}
