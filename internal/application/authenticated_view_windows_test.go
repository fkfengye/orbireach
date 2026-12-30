package application

import (
	"context"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strconv"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
)

func TestNativeAuthenticatedViewing(t *testing.T) {
	probe := os.Getenv("ORBIREACH_AUTHENTICATED_VIEW_PROBE")
	if runtime.GOOS != "windows" || probe == "" {
		t.Skip("run desktop/test-authenticated-view.ps1")
	}
	now := time.Now()
	serviceCA := makeLabCA(t, now, 901)
	clientCA := makeLabCA(t, now, 902)
	server := serviceCA.issue(t, now, 903, true)
	issuer, e := certificateissuer.New(clientCA.cert, clientCA.key)
	if e != nil {
		t.Fatal(e)
	}
	temp := t.TempDir()
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(temp, "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	registry, e := OpenIdentityRegistry(persistence.NewIdentityFile(filepath.Join(temp, "identity.json")), time.Now)
	if e != nil {
		t.Fatal(e)
	}
	binder, e := NewProvisionedDirectoryBinder(registry, ledger, time.Now)
	if e != nil {
		t.Fatal(e)
	}
	root := filepath.Join(temp, "server-root.der")
	if e = os.WriteFile(root, serviceCA.cert.Raw, 0600); e != nil {
		t.Fatal(e)
	}
	csrA, derA := filepath.Join(temp, "a.csr"), filepath.Join(temp, "a.der")
	csrB, derB := filepath.Join(temp, "b.csr"), filepath.Join(temp, "b.der")
	report := filepath.Join(filepath.Dir(probe), "authenticated-view-ui.txt")
	l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
	if e != nil {
		t.Fatal(e)
	}
	defer l.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 100*time.Second)
	defer cancel()
	l.SetDeadline(time.Now().Add(30 * time.Second))
	cmd := exec.CommandContext(ctx, probe, report, root, strconv.Itoa(l.Addr().(*net.TCPAddr).Port), csrA, derA, csrB, derB)
	cmd.Dir = filepath.Dir(probe)
	if e = cmd.Start(); e != nil {
		t.Fatal(e)
	}
	done := make(chan error, 1)
	go func() { done <- cmd.Wait() }()
	var ids []string
	for _, item := range []struct{ csr, der string }{{csrA, derA}, {csrB, derB}} {
		var public []byte
		for i := 0; i < 300; i++ {
			public, e = os.ReadFile(item.csr)
			if e == nil {
				if _, e = domain.ParseEnrollmentRequest(public); e == nil {
					break
				}
			}
			time.Sleep(50 * time.Millisecond)
		}
		req, e := domain.ParseEnrollmentRequest(public)
		if e != nil {
			t.Fatal(e)
		}
		der, e := issuer.Issue(req.PublicKeyDER, time.Now())
		if e != nil {
			t.Fatal(e)
		}
		rec, e := domain.DescribeClientCertificate(der)
		if e != nil {
			t.Fatal(e)
		}
		if e = ledger.RecordIssued(rec); e != nil {
			t.Fatal(e)
		}
		if _, e = registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, req.PublicKeyDER, "fixture device"); e != nil {
			t.Fatal(e)
		}
		ids = append(ids, rec.IdentityID)
		if e = os.WriteFile(item.der+".tmp", der, 0600); e != nil {
			t.Fatal(e)
		}
	}
	// Pairing is a fixture precondition, tested independently in directory UI.
	// This test exercises the independent per-view user consent and media path.
	if e = registry.RecordMutualApproval(ids[0], ids[1]); e != nil {
		t.Fatal(e)
	}
	for _, path := range []string{derA, derB} {
		if e = os.Rename(path+".tmp", path); e != nil {
			t.Fatal(e)
		}
	}
	serverDone := make(chan error, 2)
	go func() {
		for i := 0; i < 2; i++ {
			c, e := l.AcceptTCP()
			if e != nil {
				serverDone <- e
				return
			}
			go func() {
				serverDone <- identitytls.ServeProvisionedLoopbackStatus(ctx, c, server, clientCA.roots, binder, 5*time.Second)
			}()
		}
	}()
	e = <-done
	result, re := os.ReadFile(report)
	t.Log(string(result))
	if e != nil || re != nil {
		t.Fatal(e, re)
	}
	for i := 0; i < 2; i++ {
		<-serverDone
	}
}
