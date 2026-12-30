package application

import (
	"context"
	"net"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
)

func TestMaintainedStatusSessionStopsAfterCancellationAndRevocation(t *testing.T) {
	now := time.Now()
	ca := makeLabCA(t, now, 701)
	server := ca.issue(t, now, 702, true)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(t.TempDir(), "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	enrollment := newCertificateEnrollment(signer, ledger, time.Now)
	registry, e := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, time.Now)
	if e != nil {
		t.Fatal(e)
	}
	svc := newCertificateGuardedService(secret, time.Now, registry, enrollment)
	csr, key := testCSR(t)
	der := issueApproved(t, enrollment, csr)
	for _, revoke := range []bool{false, true} {
		l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if e != nil {
			t.Fatal(e)
		}
		ctx, cancel := context.WithTimeout(context.Background(), 9*time.Second)
		l.SetDeadline(time.Now().Add(5 * time.Second))
		serverDone := make(chan error, 1)
		go func() {
			c, e := l.AcceptTCP()
			if e == nil {
				e = identitytls.ServeProvisionedLoopbackStatus(context.Background(), c, server, ca.roots, svc, 5*time.Second)
			}
			serverDone <- e
		}()
		updates := 0
		signs, closed, opens := 0, 0, 0
		e = identitytls.MaintainLoopbackStatus(ctx, identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: "orbireach.test", RootDER: ca.cert.Raw}, der,
			func() (identitytls.StatusSigner, error) { opens++; return &statusTestSigner{key, &signs, &closed}, nil },
			func(r identitytls.AuthenticatedStatusReceipt) error {
				updates++
				if r.Protocol != "TLS 1.3" || r.CertificateID != domain.CertificateDigest(der) || signs != 1 || closed != 1 {
					t.Fatal("bad receipt", r, signs, closed)
				}
				svc.mu.Lock()
				n := len(svc.devices)
				svc.mu.Unlock()
				if n != 1 {
					t.Fatal("no live lease")
				}
				if updates == 2 {
					if revoke {
						if err := svc.revokeCertificate(r.CertificateID); err != nil {
							t.Fatal(err)
						}
					} else {
						cancel()
					}
				}
				return nil
			})
		cancel()
		l.Close()
		<-serverDone
		if e == nil || updates != 2 || opens != 1 || signs != 1 || closed != 1 {
			t.Fatal("lease or heartbeat failure", e, updates, opens, signs, closed)
		}
		svc.mu.Lock()
		n := len(svc.devices)
		svc.mu.Unlock()
		if n != 0 {
			t.Fatal("lease leaked")
		}
	}
}
