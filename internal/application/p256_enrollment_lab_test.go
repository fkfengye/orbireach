package application

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"errors"
	"math/big"
	"testing"
	"time"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/domain"
)

// Standard P-256 CSR -> test-only CA -> live TLS 1.3 handshake in memory.
// This is a lab, not an issuer or production login adapter.
func TestP256EnrollmentCSRAloneDoesNotAuthenticate(t *testing.T) {
	now := time.Now().UTC()
	clock := func() time.Time { return now }
	ca := makeLabCA(t, now, 40)
	server := ca.issue(t, now, 41, true)
	registry, err := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, clock)
	if err != nil {
		t.Fatal(err)
	}
	s := newTrustGuardedService(secret, clock, registry)
	a, err := s.Register(secret, "A", true)
	if err != nil {
		t.Fatal(err)
	}
	b, err := s.Register(secret, "B", true)
	if err != nil {
		t.Fatal(err)
	}
	makeClient := func(serial int64, login Credentials) (tls.Certificate, domain.EnrollmentRequest) {
		t.Helper()
		key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
		if e != nil {
			t.Fatal(e)
		}
		raw, e := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, key)
		if e != nil {
			t.Fatal(e)
		}
		request, e := domain.ParseEnrollmentRequest(raw)
		if e != nil {
			t.Fatal(e)
		}
		if registry.HasIdentity(request.Fingerprint) {
			t.Fatal("CSR parsing enrolled a device")
		}
		if e = bindLabIdentity(s, login.Token, request.Fingerprint); !errors.Is(e, ErrUnauthorized) {
			t.Fatal("CSR used as login proof", e)
		}
		// Fixed test issuer policy: ignore all request claims, only its public key.
		tpl := &x509.Certificate{SerialNumber: big.NewInt(serial), Subject: pkix.Name{CommonName: "disposable test client"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(time.Minute), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
		csr, e := x509.ParseCertificateRequest(raw)
		if e != nil {
			t.Fatal(e)
		}
		der, e := x509.CreateCertificate(rand.Reader, tpl, ca.cert, csr.PublicKey, ca.key)
		if e != nil {
			t.Fatal(e)
		}
		return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key}, request
	}
	ac, ar := makeClient(42, a)
	bc, br := makeClient(43, b)
	wrong := ac
	wrong.PrivateKey = bc.PrivateKey
	if _, err = labHandshake(now, ca, server, wrong); err == nil {
		t.Fatal("public certificate without matching key authenticated")
	}
	bind := func(cert tls.Certificate, request domain.EnrollmentRequest, login Credentials) {
		t.Helper()
		state, e := labHandshake(now, ca, server, cert)
		if e != nil || !state.HandshakeComplete || len(state.VerifiedChains) == 0 || len(state.PeerCertificates) != 1 {
			t.Fatal("TLS proof failed", e)
		}
		proof, e := identitytls.VerifyClientState(state, ca.roots, now)
		if e != nil || proof.Fingerprint() != request.Fingerprint {
			t.Fatal("TLS identity adapter", e)
		}
		for _, invalid := range []tls.ConnectionState{
			{},
			func() tls.ConnectionState { v := state; v.DidResume = true; return v }(),
			func() tls.ConnectionState { v := state; v.VerifiedChains = nil; return v }(),
			func() tls.ConnectionState { v := state; v.Version = tls.VersionTLS11; return v }(),
		} {
			if _, e = identitytls.VerifyClientState(invalid, ca.roots, now); !errors.Is(e, ErrUnauthorized) {
				t.Fatal("invalid TLS state accepted", e)
			}
		}
		if _, e = identitytls.VerifyClientState(state, x509.NewCertPool(), now); !errors.Is(e, ErrUnauthorized) {
			t.Fatal("untrusted issuer accepted", e)
		}
		if _, e = identitytls.VerifyClientState(state, ca.roots, now.Add(time.Hour)); !errors.Is(e, ErrUnauthorized) {
			t.Fatal("expired TLS identity accepted", e)
		}
		d, e := registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, proof.PublicKeyDER(), login.Device.Name)
		if e != nil || d.ID != request.Fingerprint {
			t.Fatal("verified leaf not matching request", e)
		}
		if _, e = s.bindVerifiedIdentity(login.Token, d.ID, proof.ValidUntil()); e != nil {
			t.Fatal(e)
		}
	}
	bind(ac, ar, a)
	bind(bc, br, b)
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("TLS proof implicitly paired peers", err)
	}
	p, err := s.beginPairing(a.Token, b.Device.ID)
	if err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(a.Token, p.ID, true); err != nil {
		t.Fatal(err)
	}
	if err = s.decidePairing(b.Token, p.ID, false); err != nil {
		t.Fatal(err)
	}
	if _, err = s.Request(a.Token, b.Device.ID); !errors.Is(err, ErrUnauthorized) {
		t.Fatal("declined pair granted view", err)
	}
}

func TestTLSIdentityProofUsesEarlierIssuerDeadline(t *testing.T) {
	now := time.Now().UTC()
	ca := makeLabCA(t, now, 90)
	server := ca.issue(t, now, 91, true)
	clientKey, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	tpl := &x509.Certificate{SerialNumber: big.NewInt(92), Subject: pkix.Name{CommonName: "disposable client"}, NotBefore: now.Add(-time.Minute), NotAfter: now.Add(2 * time.Hour), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
	der, e := x509.CreateCertificate(rand.Reader, tpl, ca.cert, &clientKey.PublicKey, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	state, e := labHandshake(now, ca, server, tls.Certificate{Certificate: [][]byte{der}, PrivateKey: clientKey})
	if e != nil {
		t.Fatal(e)
	}
	proof, e := identitytls.VerifyClientState(state, ca.roots, now)
	if e != nil || !proof.ValidUntil().Equal(ca.cert.NotAfter) {
		t.Fatal("issuer deadline not enforced", proof.ValidUntil(), e)
	}
	if _, e = identitytls.VerifyClientState(state, ca.roots, ca.cert.NotAfter.Add(time.Second)); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("expired issuer admitted", e)
	}
}
