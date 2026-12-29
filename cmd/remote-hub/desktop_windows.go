//go:build windows

package main

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"syscall"
	"unsafe"
)

func openLocalBrowser(url string) error {
	root := os.Getenv("SystemRoot")
	if root == "" {
		root = `C:\Windows`
	}
	cmd := exec.Command(filepath.Join(root, "System32", "rundll32.exe"), "url.dll,FileProtocolHandler", url)
	if err := cmd.Start(); err != nil {
		return err
	}
	// Reap the launcher without blocking the HTTP server.
	go func() { _ = cmd.Wait() }()
	return nil
}
func desktopNotice(title, text string, isError bool) {
	t, err := syscall.UTF16PtrFromString(title)
	if err != nil {
		return
	}
	v, err := syscall.UTF16PtrFromString(text)
	if err != nil {
		return
	}
	flags := uintptr(0x40) // MB_ICONINFORMATION
	if isError {
		flags = 0x10
	}
	proc := syscall.NewLazyDLL("user32.dll").NewProc("MessageBoxW")
	res, _, _ := proc.Call(0, uintptr(unsafe.Pointer(v)), uintptr(unsafe.Pointer(t)), flags)
	if res == 0 {
		fmt.Fprintln(os.Stderr, "Could not show Windows status dialog.")
	}
}
