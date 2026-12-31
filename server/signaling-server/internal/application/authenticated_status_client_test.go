package application

import (
	"context"
	"crypto"
	"crypto/ecdsa"
	"crypto/tls"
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

type statusTestSigner struct {
	key            *ecdsa.PrivateKey
	signed, closed *int
}

func (s *statusTestSigner) Public() crypto.PublicKey { return s.key.Public() }
func (s *statusTestSigner) Sign(r io.Reader, d []byte, o crypto.SignerOpts) ([]byte, error) {
	*s.signed++
	return s.key.Sign(r, d, o)
}
func (s *statusTestSigner) Close() error { *s.closed++; return nil }

func TestAuthenticatedStatusClientTrustBeforeCredential(t *testing.T) {
	now := time.Now()
	ca := makeLabCA(t, now, 601)
	foreign := makeLabCA(t, now, 602)
	server := ca.issue(t, now, 603, true)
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
	ucsr, ukey := testCSR(t)
	req, e := domain.ParseEnrollmentRequest(ucsr)
	if e != nil {
		t.Fatal(e)
	}
	under, e := signer.Issue(req.PublicKeyDER, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	for _, v := range []struct {
		name, reference string
		root, der       []byte
		key             *ecdsa.PrivateKey
		opens, signs    int
		success         bool
	}{
		{"matching identity", "orbireach.test", ca.cert.Raw, der, key, 1, 1, true},
		{"wrong name", "wrong.test", ca.cert.Raw, der, key, 0, 0, false},
		{"wrong CA", "orbireach.test", foreign.cert.Raw, der, key, 0, 0, false},
		{"mismatched key", "orbireach.test", ca.cert.Raw, der, ukey, 1, 0, false},
		{"unadmitted certificate", "orbireach.test", ca.cert.Raw, under, ukey, 1, 1, false},
	} {
		t.Run(v.name, func(t *testing.T) {
			l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
			if e != nil {
				t.Fatal(e)
			}
			defer l.Close()
			l.SetDeadline(time.Now().Add(5 * time.Second))
			done := make(chan error, 1)
			go func() {
				c, e := l.AcceptTCP()
				if e == nil {
					e = identitytls.ServeLoopbackStatus(context.Background(), c, server, ca.roots, svc, 5*time.Second)
				}
				done <- e
			}()
			opens, signs, closed := 0, 0, 0
			result, e := identitytls.AuthenticateLoopbackStatus(context.Background(), identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: v.reference, RootDER: v.root}, v.der, func() (identitytls.StatusSigner, error) {
				opens++
				return &statusTestSigner{v.key, &signs, &closed}, nil
			})
			serverErr := <-done
			if opens != v.opens || signs != v.signs || closed != opens {
				t.Fatal("signer lifecycle", opens, signs, closed, e)
			}
			if v.success {
				if e != nil || serverErr != nil || result.Protocol != "TLS 1.3" || result.CertificateID != domain.CertificateDigest(v.der) {
					t.Fatal(result, e, serverErr)
				}
			} else if e == nil || result.Protocol != "" {
				t.Fatal("unexpected success", result, e)
			}
			svc.mu.Lock()
			defer svc.mu.Unlock()
			if len(svc.devices) != 0 || len(svc.tokens) != 0 {
				t.Fatal("connection lease leaked")
			}
		})
	}
	// A provider may report an error after partially acquiring a handle.
	// The connection must reject, retire the returned handle once and not sign.
	t.Run("partial signer open failure", func(t *testing.T) {
		l, err := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if err != nil {
			t.Fatal(err)
		}
		defer l.Close()
		l.SetDeadline(time.Now().Add(5 * time.Second))
		done := make(chan error, 1)
		go func() {
			c, err := l.AcceptTCP()
			if err == nil {
				err = identitytls.ServeLoopbackStatus(context.Background(), c, server, ca.roots, svc, 5*time.Second)
			}
			done <- err
		}()
		opens, signs, closed := 0, 0, 0
		profile := identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: "orbireach.test", RootDER: ca.cert.Raw}
		receipt, err := identitytls.AuthenticateLoopbackStatus(context.Background(), profile, der,
			func() (identitytls.StatusSigner, error) {
				opens++
				return &statusTestSigner{key, &signs, &closed}, ErrUnauthorized
			})
		<-done
		if err == nil || receipt.Protocol != "" || opens != 1 || signs != 0 || closed != 1 {
			t.Fatalf("partial signer must close once without signing: open=%d sign=%d close=%d", opens, signs, closed)
		}
	})
	// Reject malformed route or expired cert before opening credential.
	if _, e = identitytls.AuthenticateLoopbackStatus(context.Background(), identitytls.ServiceTrustProfile{Route: "192.168.1.2", Port: 443, ServiceName: "orbireach.test", RootDER: ca.cert.Raw}, der, func() (identitytls.StatusSigner, error) { t.Fatal("opened on nonloopback"); return nil, nil }); e == nil {
		t.Fatal("nonloopback accepted")
	}
}

func TestAuthenticatedStatusNeverFallsBack(t *testing.T) {
	now := time.Now()
	ca := makeLabCA(t, now, 611)
	server := ca.issue(t, now, 612, true)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	csr, _ := testCSR(t)
	req, e := domain.ParseEnrollmentRequest(csr)
	if e != nil {
		t.Fatal(e)
	}
	der, e := signer.Issue(req.PublicKeyDER, time.Now())
	if e != nil {
		t.Fatal(e)
	}
	for _, version := range []uint16{tls.VersionTLS12, tls.VersionTLS13} {
		l, e := net.ListenTCP("tcp4", &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)})
		if e != nil {
			t.Fatal(e)
		}
		l.SetDeadline(time.Now().Add(5 * time.Second))
		done := make(chan error, 1)
		go func() {
			c, e := l.AcceptTCP()
			if e != nil {
				done <- e
				return
			}
			defer c.Close()
			c.SetDeadline(time.Now().Add(5 * time.Second))
			srv := tls.Server(c, &tls.Config{Certificates: []tls.Certificate{server}, MinVersion: version, MaxVersion: version, ClientAuth: tls.NoClientCert})
			if e = srv.Handshake(); e != nil {
				done <- nil
				return
			}
			var b [1]byte
			n, _ := srv.Read(b[:])
			if n != 0 {
				done <- io.ErrUnexpectedEOF
				return
			}
			done <- nil
		}()
		opened := false
		receipt, e := identitytls.AuthenticateLoopbackStatus(context.Background(), identitytls.ServiceTrustProfile{Route: "127.0.0.1", Port: l.Addr().(*net.TCPAddr).Port, ServiceName: "orbireach.test", RootDER: ca.cert.Raw}, der, func() (identitytls.StatusSigner, error) { opened = true; return nil, ErrUnauthorized })
		l.Close()
		if e == nil || opened || receipt.Protocol != "" {
			t.Fatal("fallback or credential use", version, receipt, e)
		}
		if e = <-done; e != nil {
			t.Fatal(e)
		}
	}
}
