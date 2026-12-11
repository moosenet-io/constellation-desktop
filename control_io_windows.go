//go:build windows

package main

import (
	"errors"
	"golang.org/x/sys/windows"
	"io"
	"os"
	"path/filepath"
	"syscall"
	"time"
)

// Control snapshots permit atomic replacement. Ops script execution has its
// separate immutable FILE_SHARE_READ lease, intentionally unchanged.
func readSharedNodeFile(path string) ([]byte, error) {
	p, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return nil, err
	}
	h, err := windows.CreateFile(p, windows.GENERIC_READ, windows.FILE_SHARE_READ|windows.FILE_SHARE_WRITE|windows.FILE_SHARE_DELETE, nil, windows.OPEN_EXISTING, windows.FILE_ATTRIBUTE_NORMAL, 0)
	if err != nil {
		return nil, err
	}
	f := os.NewFile(uintptr(h), path)
	defer f.Close()
	return io.ReadAll(f)
}
func writeSharedNodeFile(path string, b []byte) error {
	f, err := os.CreateTemp(filepath.Dir(path), filepath.Base(path)+"-*.tmp")
	if err != nil {
		return err
	}
	tmp := f.Name()
	n, writeErr := f.Write(b)
	if writeErr == nil && n != len(b) {
		writeErr = io.ErrShortWrite
	}
	if writeErr == nil {
		writeErr = f.Sync()
	}
	closeErr := f.Close()
	if writeErr != nil {
		return writeErr
	}
	if closeErr != nil {
		return closeErr
	}
	from, err := windows.UTF16PtrFromString(tmp)
	if err != nil {
		return err
	}
	to, err := windows.UTF16PtrFromString(path)
	if err != nil {
		return err
	}
	start := time.Now()
	return retrySharedReplace(func() error {
		return windows.MoveFileEx(from, to, windows.MOVEFILE_REPLACE_EXISTING|windows.MOVEFILE_WRITE_THROUGH)
	}, func() time.Duration { return time.Since(start) }, func(d time.Duration) error { timer := time.NewTimer(d); defer timer.Stop(); <-timer.C; return nil })
}

// Approved backoff handles a transient OS sharing conflict, not readiness.
func retrySharedReplace(replace func() error, elapsed func() time.Duration, wait func(time.Duration) error) error {
	for attempt := 0; attempt < 5; attempt++ {
		err := replace()
		if err == nil {
			return nil
		}
		if (!errors.Is(err, syscall.Errno(5)) && !errors.Is(err, syscall.Errno(32))) || attempt == 4 {
			return err
		}
		delay := time.Duration(5<<attempt) * time.Millisecond
		if elapsed()+delay >= 120*time.Millisecond {
			return err
		}
		if e := wait(delay); e != nil {
			return e
		}
		if elapsed() >= 120*time.Millisecond {
			return err
		}
	}
	return errors.New("replace attempt limit")
}
