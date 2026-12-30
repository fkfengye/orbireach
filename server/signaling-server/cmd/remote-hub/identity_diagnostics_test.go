package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	"net"
	"strings"
	"testing"
	"time"
)

func TestDeploymentReportsConnectionFailuresWithoutPeerData(t *testing.T) {
	path, _, _, _ := fixtureDeployment(t)
	deployment, err := loadDeployment(path)
	if err != nil {
		t.Fatal(err)
	}
	if err := deployment.initialize(); err != nil {
		t.Fatal(err)
	}
	binder, err := deployment.binder()
	if err != nil {
		t.Fatal(err)
	}
	listener, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if err != nil {
		t.Fatal(err)
	}
	defer listener.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 6*time.Second)
	defer cancel()
	var log bytes.Buffer
	deployment.logger = slog.New(slog.NewJSONHandler(&log, nil))
	done := make(chan error, 1)
	go func() { done <- deployment.serve(ctx, listener, binder) }()
	for i := 0; i < 2; i++ {
		sendMalformedGreeting(t, listener.Addr().String())
	}
	cancel()
	if err := <-done; err != nil {
		t.Fatal(err)
	}
	checkConnectionDiagnostics(t, log.Bytes())
}

func sendMalformedGreeting(t *testing.T, address string) {
	t.Helper()
	c, err := net.DialTimeout("tcp", address, time.Second)
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	if err := c.SetDeadline(time.Now().Add(2 * time.Second)); err != nil {
		t.Fatal(err)
	}
	if _, err := c.Write([]byte("not-a-valid-handshake")); err != nil {
		t.Fatal(err)
	}
	// 不同系统在服务端拒绝握手时可能收到 EOF 或连接重置，但不能等到超时。
	if _, err := io.Copy(io.Discard, c); err != nil {
		var op *net.OpError
		if !errors.As(err, &op) || op.Timeout() {
			t.Fatal(err)
		}
	}
}

func checkConnectionDiagnostics(t *testing.T, raw []byte) {
	t.Helper()
	if bytes.Contains(raw, []byte("127.0.0.1")) || bytes.Contains(raw, []byte("not-a-valid")) {
		t.Fatal("raw connection data in diagnostics")
	}
	traces := map[string]bool{}
	for _, line := range strings.Split(strings.TrimSpace(string(raw)), "\n") {
		if line == "" {
			continue
		}
		var record struct {
			TraceID   string
			Reason    string
			ElapsedMS *int
		}
		if err := json.Unmarshal([]byte(line), &record); err != nil {
			t.Fatal(err)
		}
		if record.Reason != "tls" || record.ElapsedMS == nil || *record.ElapsedMS < 0 || len(record.TraceID) != 32 || traces[record.TraceID] {
			t.Fatal("missing classification, elapsed time or unique trace")
		}
		traces[record.TraceID] = true
	}
	if len(traces) != 2 {
		t.Fatalf("got %d connection diagnostics, want 2", len(traces))
	}
}
