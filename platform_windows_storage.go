//go:build windows

package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"

	"golang.org/x/sys/windows"
	"golang.org/x/sys/windows/registry"
)

const runKey = `Software\Microsoft\Windows\CurrentVersion\Run`
const runValue = "MooseNet Tray"

// startupLnk is the older Startup-folder shortcut; the Run key replaces it so the tray starts once, not twice.
func startupLnk() string {
	return filepath.Join(os.Getenv("APPDATA"), `Microsoft\Windows\Start Menu\Programs\Startup`, "MooseNet Builder Tray.lnk")
}

func (w *winPlatform) Autostart() bool {
	k, err := registry.OpenKey(registry.CURRENT_USER, runKey, registry.QUERY_VALUE)
	if err != nil {
		return false
	}
	defer k.Close()
	v, _, err := k.GetStringValue(runValue)
	return err == nil && v != ""
}

func (w *winPlatform) SetAutostart(on bool) string {
	k, _, err := registry.CreateKey(registry.CURRENT_USER, runKey, registry.SET_VALUE)
	if err != nil {
		return "could not open the Windows startup list: " + err.Error()
	}
	defer k.Close()
	if on {
		exe, err := os.Executable()
		if err != nil {
			return "could not find the tray's own path: " + err.Error()
		}
		if err := k.SetStringValue(runValue, `"`+exe+`"`); err != nil {
			return "could not add the tray to Windows startup: " + err.Error()
		}
		// one start path only: retire the Startup-folder shortcut into the node's archive (not deleted)
		if _, e := os.Stat(startupLnk()); e == nil {
			arch := filepath.Join(w.root, "ops", "archive")
			_ = os.MkdirAll(arch, 0o755)
			_ = os.Rename(startupLnk(), filepath.Join(arch, "MooseNet Builder Tray.lnk"))
		}
		return ""
	}
	if err := k.DeleteValue(runValue); err != nil && err != registry.ErrNotExist {
		return "could not remove the tray from Windows startup: " + err.Error()
	}
	return ""
}

// PickFolder opens the standard Windows folder browser on top of other windows. The start folder goes in through
// an environment variable so no path is ever pasted into PowerShell source.
func (w *winPlatform) PickFolder(title, start string) string {
	ps := `Add-Type -AssemblyName System.Windows.Forms
$o = New-Object System.Windows.Forms.Form -Property @{TopMost=$true; ShowInTaskbar=$false; WindowState='Minimized'}
$d = New-Object System.Windows.Forms.FolderBrowserDialog
$d.Description = $env:MN_PICK_TITLE
$d.ShowNewFolderButton = $true
if ($env:MN_PICK_START -and (Test-Path -LiteralPath $env:MN_PICK_START)) { $d.SelectedPath = $env:MN_PICK_START }
if ($d.ShowDialog($o) -eq 'OK') { [Console]::Out.Write($d.SelectedPath) }`
	c := exec.Command("powershell.exe", "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", ps)
	c.SysProcAttr = hidden("x").SysProcAttr
	c.Env = append(os.Environ(), "MN_PICK_TITLE="+title, "MN_PICK_START="+start)
	b, err := c.Output()
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(b))
}

func (w *winPlatform) StorageSupported() bool { return true }

// StorageDir reads where WSL keeps the builder distro's disk (HKCU\...\Lxss\{guid}\BasePath).
func (w *winPlatform) StorageDir() string {
	k, err := registry.OpenKey(registry.CURRENT_USER, `Software\Microsoft\Windows\CurrentVersion\Lxss`, registry.ENUMERATE_SUB_KEYS)
	if err != nil {
		return "unknown"
	}
	defer k.Close()
	subs, _ := k.ReadSubKeyNames(-1)
	for _, s := range subs {
		sk, err := registry.OpenKey(k, s, registry.QUERY_VALUE)
		if err != nil {
			continue
		}
		name, _, _ := sk.GetStringValue("DistributionName")
		base, _, _ := sk.GetStringValue("BasePath")
		sk.Close()
		if strings.EqualFold(name, distro) {
			return strings.TrimPrefix(base, `\\?\`)
		}
	}
	return "unknown"
}

var instanceMutex windows.Handle

func (w *winPlatform) SingleInstance() bool {
	name, _ := windows.UTF16PtrFromString(`Local\MooseNetTraySingleInstance`)
	h, err := windows.CreateMutex(nil, false, name)
	if err == windows.ERROR_ALREADY_EXISTS {
		return false
	}
	instanceMutex = h
	return true
}

// PickExe opens the standard Windows "open file" dialog filtered to programs.
func (w *winPlatform) PickExe(title string) string {
	ps := `Add-Type -AssemblyName System.Windows.Forms
$o = New-Object System.Windows.Forms.Form -Property @{TopMost=$true; ShowInTaskbar=$false; WindowState='Minimized'}
$d = New-Object System.Windows.Forms.OpenFileDialog
$d.Title = $env:MN_PICK_TITLE
$d.Filter = 'Programs (*.exe)|*.exe'
$d.CheckFileExists = $true
foreach ($s in @('C:\Program Files (x86)\Steam\steamapps\common', 'C:\Program Files\Steam\steamapps\common', 'C:\Program Files')) { if (Test-Path -LiteralPath $s) { $d.InitialDirectory = $s; break } }
if ($d.ShowDialog($o) -eq 'OK') { [Console]::Out.Write($d.FileName) }`
	c := exec.Command("powershell.exe", "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", ps)
	c.SysProcAttr = hidden("x").SysProcAttr
	c.Env = append(os.Environ(), "MN_PICK_TITLE="+title)
	b, err := c.Output()
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(b))
}

// Prompt shows a one-line text box; ok=false when cancelled.
func (w *winPlatform) Prompt(title, label, def string) (string, bool) {
	ps := `Add-Type -AssemblyName Microsoft.VisualBasic
$r = [Microsoft.VisualBasic.Interaction]::InputBox($env:MN_P_LABEL, $env:MN_P_TITLE, $env:MN_P_DEF)
if ($r -ne '') { [Console]::Out.Write('OK:' + $r) } elseif ($env:MN_P_DEF -eq '') { [Console]::Out.Write('CANCEL') } else { [Console]::Out.Write('CANCEL') }`
	c := exec.Command("powershell.exe", "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", ps)
	c.SysProcAttr = hidden("x").SysProcAttr
	c.Env = append(os.Environ(), "MN_P_TITLE="+title, "MN_P_LABEL="+label, "MN_P_DEF="+def)
	b, err := c.Output()
	if err != nil || !strings.HasPrefix(string(b), "OK:") {
		return "", false
	}
	return strings.TrimPrefix(string(b), "OK:"), true
}
