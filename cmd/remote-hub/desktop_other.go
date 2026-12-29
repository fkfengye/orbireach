//go:build !windows

package main

import (
	"fmt"
	"os/exec"
	"runtime"
)

func openLocalBrowser(url string) error {
	tool := "xdg-open"
	if runtime.GOOS == "darwin" {
		tool = "open"
	}
	c := exec.Command(tool, url)
	if err := c.Start(); err != nil {
		return err
	}
	go func() { _ = c.Wait() }()
	return nil
}
func desktopNotice(title, text string, isError bool) { fmt.Println(title, text) }
