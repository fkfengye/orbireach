//go:build !windows

package main

import (
	"io"
	"universalremote/internal/domain"
)

func runAuthenticatedDiagnostic(in io.Reader, out io.Writer) error { return domain.ErrUnauthorized }
