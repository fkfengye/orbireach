package application

import (
	"context"
	"crypto/tls"
	"errors"
	"io"
	"net"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
)

func TestLoopbackStatusConnectionLifecycle(t *testing.T) {
	now := time.Now()
	ca := makeLabCA(t, now, 501)
	server := ca.issue(t, now, 502, true)
	signer, err := certificateissuer.New(ca.cert, ca.key)
	if err != nil {
		t.Fatal(err)
	}
	ledger, err := persistence.InitializeCertificateLedger(filepath.Join(t.TempDir(), "ledger"))
	if err != nil {
		t.Fatal(err)
	}
	enrollment := newCertificateEnrollment(signer, ledger, time.Now)
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, time.Now)
	if err != nil {
		t.Fatal(err)
	}
	svc := newCertificateGuardedService(secret, time.Now, registry, enrollment)
	fixture := func(approved bool) tls.Certificate {
		t.Helper()
		csr, key := testCSR(t)
		var der []byte
		if approved {
			der = issueApproved(t, enrollment, csr)
		} else {
			req, e := domain.ParseEnrollmentRequest(csr)
			if e != nil {
				t.Fatal(e)
			}
			der, e = signer.Issue(req.PublicKeyDER, time.Now())
			if e != nil {
				t.Fatal(e)
			}
		}
		return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}
	}
	a, b, unknown := fixture(true), fixture(true), fixture(false)
	type peer struct {
		client *tls.Conn
		done   chan error
		cancel context.CancelFunc
	}
	start := func(cert tls.Certificate, idle time.Duration) peer {
		t.Helper()
		l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if e != nil {
			t.Fatal(e)
		}
		defer l.Close()
		raw, e := net.DialTimeout("tcp4", l.Addr().String(), time.Second)
		if e != nil {
			t.Fatal(e)
		}
		raw.SetDeadline(time.Now().Add(5 * time.Second))
		conn, e := l.AcceptTCP()
		if e != nil {
			raw.Close()
			t.Fatal(e)
		}
		ctx, cancel := context.WithCancel(context.Background())
		done := make(chan error, 1)
		go func() { done <- identitytls.ServeLoopbackStatus(ctx, conn, server, ca.roots, svc, idle) }()
		cli := tls.Client(raw, &tls.Config{RootCAs: ca.roots, ServerName: "orbireach.test", Certificates: []tls.Certificate{cert}, MinVersion: tls.VersionTLS13})
		t.Cleanup(func() { cancel(); raw.Close() })
		if e = cli.Handshake(); e != nil {
			t.Fatal(e)
		}
		return peer{cli, done, cancel}
	}
	wait := func(p peer) error {
		t.Helper()
		select {
		case e := <-p.done:
			return e
		case <-time.After(6 * time.Second):
			t.Fatal("handler did not close")
			return nil
		}
	}
	send := func(p peer, op, expected byte) {
		t.Helper()
		if _, e := p.client.Write([]byte{op}); e != nil {
			t.Fatal(e)
		}
		var response [1]byte
		if _, e := io.ReadFull(p.client, response[:]); e != nil || response[0] != expected {
			t.Fatalf("response=%x error=%v", response, e)
		}
	}
	expectClosed := func(p peer) {
		t.Helper()
		var response [1]byte
		if _, e := io.ReadFull(p.client, response[:]); e == nil {
			t.Fatal("unexpected response", response)
		}
	}
	count := func(want int) {
		t.Helper()
		svc.mu.Lock()
		defer svc.mu.Unlock()
		if len(svc.devices) != want || len(svc.tokens) != 0 {
			t.Fatalf("devices=%d tokens=%d want=%d", len(svc.devices), len(svc.tokens), want)
		}
	}
	pending := start(a, time.Second)
	count(0)
	pending.cancel()
	expectClosed(pending)
	wait(pending)
	count(0)
	wrongReady := start(a, time.Second)
	wrongReady.client.Write([]byte{0xff})
	expectClosed(wrongReady)
	if e := wait(wrongReady); !errors.Is(e, ErrInvalid) {
		t.Fatal("wrong readiness accepted", e)
	}
	count(0)
	p := start(a, 4*time.Second)
	send(p, 0x43, 0x4f)
	svc.mu.Lock()
	for _, d := range svc.devices {
		d.events = append(d.events, Event{Type: "fixture"})
	}
	svc.mu.Unlock()
	send(p, 0x51, 0x50)
	svc.mu.Lock()
	for _, d := range svc.devices {
		if len(d.events) != 1 {
			svc.mu.Unlock()
			t.Fatal("status check drained event queue")
		}
	}
	svc.mu.Unlock()
	count(1)
	q := start(b, 4*time.Second)
	send(q, 0x43, 0x4f)
	send(q, 0x51, 0x50)
	count(2)
	duplicate := start(a, time.Second)
	duplicate.client.Write([]byte{0x43})
	expectClosed(duplicate)
	if e := wait(duplicate); !errors.Is(e, ErrConflict) {
		t.Fatal("duplicate", e)
	}
	count(2)
	denied := start(unknown, time.Second)
	denied.client.Write([]byte{0x43})
	expectClosed(denied)
	if e := wait(denied); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("unadmitted", e)
	}
	count(2)
	p.client.Close()
	if e := wait(p); e != nil {
		t.Fatal("EOF", e)
	}
	count(1)
	send(q, 0x51, 0x50)
	q.cancel()
	expectClosed(q)
	wait(q)
	count(0)
	stale := start(a, 350*time.Millisecond)
	send(stale, 0x43, 0x4f)
	expectClosed(stale)
	if e := wait(stale); e == nil {
		t.Fatal("idle timeout not reported")
	}
	count(0)
	invalid := start(a, time.Second)
	send(invalid, 0x43, 0x4f)
	invalid.client.Write([]byte{0xff})
	expectClosed(invalid)
	if e := wait(invalid); e == nil {
		t.Fatal("invalid operation not rejected")
	}
	count(0)
	fresh := start(a, time.Second)
	send(fresh, 0x43, 0x4f)
	send(fresh, 0x51, 0x50)
	if e := svc.revokeCertificate(domain.CertificateDigest(a.Certificate[0])); e != nil {
		t.Fatal(e)
	}
	fresh.client.Write([]byte{0x51})
	expectClosed(fresh)
	if e := wait(fresh); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("revoked connection", e)
	}
	count(0)
}
