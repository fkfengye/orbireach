package identitytls

import (
	"context"
	"crypto/tls"
	"fmt"
	"io"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"testing"
	"time"
)

func TestWindowsServiceTrustConfiguration(t *testing.T) {
	probe := os.Getenv("ORBIREACH_WINDOWS_SERVICE_TRUST_PROBE")
	if runtime.GOOS != "windows" || probe == "" {
		t.Skip("run desktop/test-service-trust.ps1")
	}
	root, cert := testServiceCert(t, "orbireach.test", nil, false)
	dir := filepath.Dir(probe)
	rootFile := filepath.Join(dir, "fixture-root.cer")
	report := filepath.Join(dir, "service-trust-ui.txt")
	if e := os.WriteFile(rootFile, root, 0600); e != nil {
		t.Fatal(e)
	}
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	l.SetDeadline(time.Now().Add(35 * time.Second))
	done := make(chan error, 1)
	go func() {
		for i := 0; i < 3; i++ {
			c, e := l.AcceptTCP()
			if e != nil {
				done <- e
				return
			}
			c.SetDeadline(time.Now().Add(5 * time.Second))
			s := tls.Server(c, &tls.Config{Certificates: []tls.Certificate{cert}, ClientAuth: tls.RequestClientCert, MinVersion: tls.VersionTLS12})
			e = s.Handshake()
			if i == 1 {
				c.Close()
				if e == nil {
					done <- fmt.Errorf("wrong name handshake accepted")
					return
				}
				continue
			}
			if e != nil {
				c.Close()
				done <- e
				return
			}
			var b [1]byte
			n, e := s.Read(b[:])
			if len(s.ConnectionState().PeerCertificates) != 0 || n != 0 || e != io.EOF {
				c.Close()
				done <- fmt.Errorf("unexpected client credential or application bytes")
				return
			}
			c.Close()
		}
		done <- nil
	}()
	ctx, cancel := context.WithTimeout(context.Background(), 40*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, probe, report, rootFile, strconv.Itoa(l.Addr().(*net.TCPAddr).Port))
	cmd.Dir = dir
	err := cmd.Run()
	result, readErr := os.ReadFile(report)
	t.Log(string(result))
	if err != nil || readErr != nil {
		t.Fatal("native configuration probe", err, readErr)
	}
	if e = <-done; e != nil {
		t.Fatal(e)
	}
}
