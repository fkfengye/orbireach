//go:build !windows

package main

import (
	"io"
	"universalremote/internal/domain"
)

func runStatusLogin(in io.Reader, out io.Writer, test bool) error { return domain.ErrUnauthorized }

func runDirectoryLogin(in io.Reader, out io.Writer, test bool) error { return domain.ErrUnauthorized }
