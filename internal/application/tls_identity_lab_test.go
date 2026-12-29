package application

import (
	"crypto/ed25519"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"errors"
	"math/big"
	"net"
	"testing"
	"time"
	"universalremote/internal/domain"
)

// This test-only laboratory uses TLS 1.3 over an in-memory pipe (no TCP
// listener, credentials on disk, or network endpoint). It evaluates a standard
// proof-of-possession approach, not a production CA/enrollment protocol.
type labCA struct {
	cert  *x509.Certificate
	key   ed25519.PrivateKey
	roots *x509.CertPool
}

func makeLabCA(t *testing.T, now time.Time, serial int64) labCA {
	t.Helper()
	pub, key, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	template := &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: "OrbiReach test CA"}, NotBefore: now.Add(-time.Hour), NotAfter: now.Add(time.Hour), IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign}
	der, err := x509.CreateCertificate(rand.Reader, template, template, pub, key)
	if err != nil {
		t.Fatal(err)
	}
	cert, err := x509.ParseCertificate(der)
	if err != nil {
		t.Fatal(err)
	}
	roots := x509.NewCertPool()
	roots.AddCert(cert)
	return labCA{cert, key, roots}
}
func (ca labCA) issue(t *testing.T, now time.Time, serial int64, server bool) tls.Certificate {
	t.Helper()
	pub, key, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	template := &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: "test only"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(time.Minute), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
	if server {
		template.DNSNames = []string{"orbireach.test"}
		template.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}
	}
	der, err := x509.CreateCertificate(rand.Reader, template, ca.cert, pub, ca.key)
	if err != nil {
		t.Fatal(err)
	}
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}
}
func labHandshake(now time.Time, ca labCA, server, client tls.Certificate) (tls.ConnectionState, error) {
	a, b := net.Pipe()
	defer a.Close()
	defer b.Close()
	a.SetDeadline(time.Now().Add(3 * time.Second))
	b.SetDeadline(time.Now().Add(3 * time.Second))
	srv := tls.Server(a, &tls.Config{Certificates: []tls.Certificate{server}, ClientAuth: tls.RequireAndVerifyClientCert, ClientCAs: ca.roots, MinVersion: tls.VersionTLS13, SessionTicketsDisabled: true, Time: func() time.Time { return now }})
	cfg := &tls.Config{RootCAs: ca.roots, ServerName: "orbireach.test", MinVersion: tls.VersionTLS13, Time: func() time.Time { return now }}
	if len(client.Certificate) > 0 {
		cfg.Certificates = []tls.Certificate{client}
	}
	cli := tls.Client(b, cfg)
	done := make(chan error, 1)
	go func() {
		err := srv.Handshake()
		done <- err
		if err != nil {
			a.Close()
		}
	}()
	clientErr := cli.Handshake()
	var drained chan struct{}
	if clientErr != nil {
		b.Close()
	} else {
		// TLS 1.3 client may finish before the server rejects its certificate.
		// Read any alert concurrently so net.Pipe cannot block the server write.
		drained = make(chan struct{})
		go func() { defer close(drained); var one [1]byte; _, _ = cli.Read(one[:]) }()
	}
	serverErr := <-done
	if drained != nil {
		a.Close()
		<-drained
	}
	if serverErr != nil {
		return tls.ConnectionState{}, serverErr
	}
	if clientErr != nil {
		return tls.ConnectionState{}, clientErr
	}
	return srv.ConnectionState(), nil
}
func TestStandardTLSProofAndTrustGateLab(t *testing.T) {
	now := time.Now().UTC()
	ca := makeLabCA(t, now, 1)
	foreign := makeLabCA(t, now, 2)
	srvCert := ca.issue(t, now, 3, true)
	aCert, bCert := ca.issue(t, now, 4, false), ca.issue(t, now, 5, false)
	bad := foreign.issue(t, now, 6, false)
	wrongKey := aCert
	wrongKey.PrivateKey = bCert.PrivateKey
	for name, cert := range map[string]tls.Certificate{"missing": {}, "foreign issuer": bad, "wrong private key": wrongKey} {
		t.Run(name, func(t *testing.T) {
			_, err := labHandshake(now, ca, srvCert, cert)
			if err == nil {
				t.Fatal("invalid authentication accepted")
			}
			if ne, ok := err.(net.Error); ok && ne.Timeout() {
				t.Fatalf("timeout is not evidence of authentication rejection: %v", err)
			}
			t.Logf("authentication rejected: %v", err)
		})
	}
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, func() time.Time { return now })
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, func() time.Time { return now }, registry)
	enroll := func(cert tls.Certificate, name string) Credentials {
		t.Helper()
		state, err := labHandshake(now, ca, srvCert, cert)
		if err != nil || !state.HandshakeComplete || len(state.VerifiedChains) == 0 || len(state.PeerCertificates) != 1 {
			t.Fatal("verified handshake failed", err)
		}
		key, ok := state.PeerCertificates[0].PublicKey.(ed25519.PublicKey)
		if !ok {
			t.Fatal("unexpected key")
		}
		identity, err := registry.RecordVerifiedDevice(key, name)
		if err != nil {
			t.Fatal(err)
		}
		login, err := s.Register(secret, name, true)
		if err != nil {
			t.Fatal(err)
		}
		if err = s.bindVerifiedIdentity(login.Token, identity.ID); err != nil {
			t.Fatal(err)
		}
		return login
	}
	a, b := enroll(aCert, "A"), enroll(bCert, "B")
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("TLS possession alone granted access", err)
	}
	if err = s.approvePair(a.Token, b.Device.ID); err != nil {
		t.Fatal(err)
	}
	if err = s.approvePair(b.Token, a.Device.ID); err != nil {
		t.Fatal(err)
	}
	ss, err := s.Request(a.Token, b.Device.ID)
	if err != nil || ss.State != domain.Requested {
		t.Fatal(ss, err)
	}
	if _, err = s.Decide(b.Token, ss.ID, false); err != nil {
		t.Fatal(err)
	}
	if err = s.Signal(a.Token, ss.ID, "offer", "v=0"); !errors.Is(err, ErrConflict) {
		t.Fatal("declined share allowed", err)
	}
}
