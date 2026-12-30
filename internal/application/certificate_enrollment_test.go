package application

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"errors"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/adapters/certificateissuer"
	"universalremote/internal/adapters/identitytls"
	"universalremote/internal/adapters/persistence"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

func testCSR(t *testing.T) ([]byte, *ecdsa.PrivateKey) {
	t.Helper()
	k, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	der, e := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, k)
	if e != nil {
		t.Fatal(e)
	}
	return der, k
}

type countingSigner struct {
	inner ports.ClientCertificateSigner
	count int
}

func (s *countingSigner) Issue(der []byte, now time.Time) ([]byte, error) {
	s.count++
	return s.inner.Issue(der, now)
}
func issueApproved(t *testing.T, enrollment *certificateEnrollment, csr []byte) []byte {
	t.Helper()
	p, e := enrollment.begin(csr)
	if e != nil {
		t.Fatal(e)
	}
	der, e := enrollment.decide(p.ID, p.RequestDigest, p.IdentityID, true)
	if e != nil || len(der) == 0 {
		t.Fatal("explicit issue failed", e)
	}
	return der
}
func TestCertificateEnrollmentExplicitOneShotPolicy(t *testing.T) {
	now := time.Now().UTC().Truncate(time.Second)
	ca := makeLabCA(t, now, 101)
	issuer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	signer := &countingSigner{inner: issuer}
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(t.TempDir(), "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	s := newCertificateEnrollment(signer, ledger, func() time.Time { return now })
	csr, _ := testCSR(t)
	p, e := s.begin(csr)
	if e != nil || signer.count != 0 {
		t.Fatal("request implicitly signed", e)
	}
	if _, e = s.begin(csr); !errors.Is(e, ErrConflict) {
		t.Fatal("duplicate request", e)
	}
	if _, e = s.decide(p.ID, "wrong", p.IdentityID, true); !errors.Is(e, ErrUnauthorized) || signer.count != 0 {
		t.Fatal("wrong request digest accepted", e)
	}
	if _, e = s.decide(p.ID, p.RequestDigest, "wrong", true); !errors.Is(e, ErrUnauthorized) || signer.count != 0 {
		t.Fatal("wrong fingerprint accepted", e)
	}
	if b, e := s.decide(p.ID, p.RequestDigest, p.IdentityID, false); b != nil || e != nil || signer.count != 0 {
		t.Fatal("rejected enrollment signed", e)
	}
	if _, e = s.decide(p.ID, p.RequestDigest, p.IdentityID, true); !errors.Is(e, ErrNotFound) {
		t.Fatal("declined proposal reused", e)
	}
	p, e = s.begin(csr)
	if e != nil {
		t.Fatal(e)
	}
	now = now.Add(enrollmentTTL)
	if _, e = s.decide(p.ID, p.RequestDigest, p.IdentityID, true); !errors.Is(e, ErrNotFound) || signer.count != 0 {
		t.Fatal("expired proposal signed", e)
	}
	der := issueApproved(t, s, csr)
	record, e := domain.DescribeClientCertificate(der)
	if e != nil || record.IdentityID != p.IdentityID || !record.NotAfter.Equal(ca.cert.NotAfter) || signer.count != 1 {
		t.Fatal("issuance policy", record, e)
	}
	if !s.admitted(record.CertificateID, record.IdentityID) {
		t.Fatal("committed exact certificate not admitted")
	}
	if s.admitted(record.CertificateID, "different") || s.admitted(domain.CertificateDigest([]byte("unknown")), record.IdentityID) {
		t.Fatal("nonmatching identity admitted")
	}
	now = record.NotAfter
	if s.admitted(record.CertificateID, record.IdentityID) {
		t.Fatal("expired issued certificate admitted")
	}
}
func TestCertificateAdmissionRealTLSRevocationAndRestart(t *testing.T) {
	now := time.Now().UTC().Truncate(time.Second)
	clock := func() time.Time { return now }
	ca := makeLabCA(t, now, 201)
	server := ca.issue(t, now, 202, true)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	path := filepath.Join(t.TempDir(), "ledger")
	ledger, e := persistence.InitializeCertificateLedger(path)
	if e != nil {
		t.Fatal(e)
	}
	enrollment := newCertificateEnrollment(signer, ledger, clock)
	registry, e := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, clock)
	if e != nil {
		t.Fatal(e)
	}
	s := newCertificateGuardedService(secret, clock, registry, enrollment)
	proof := func(der []byte, key *ecdsa.PrivateKey) identitytls.ClientIdentity {
		t.Helper()
		state, e := labHandshake(now, ca, server, tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key})
		if e != nil {
			t.Fatal("real TLS", e)
		}
		p, e := identitytls.VerifyClientState(state, ca.roots, now)
		if e != nil {
			t.Fatal(e)
		}
		return p
	}
	bind := func(p identitytls.ClientIdentity, name string) (*certificateConnection, error) {
		t.Helper()
		return s.openCertificateConnection(p, name, true)
	}

	aCSR, aKey := testCSR(t)
	bCSR, bKey := testCSR(t)
	aDER, bDER := issueApproved(t, enrollment, aCSR), issueApproved(t, enrollment, bCSR)
	ap, bp := proof(aDER, aKey), proof(bDER, bKey)
	a, e := bind(ap, "A")
	if e != nil {
		t.Fatal(e)
	}
	b, e := bind(bp, "B")
	if e != nil {
		t.Fatal(e)
	}
	// A CA-signed certificate not explicitly admitted must still be denied.
	badCSR, badKey := testCSR(t)
	badReq, e := domain.ParseEnrollmentRequest(badCSR)
	if e != nil {
		t.Fatal(e)
	}
	badDER, e := signer.Issue(badReq.PublicKeyDER, now)
	if e != nil {
		t.Fatal(e)
	}
	unadmitted := proof(badDER, badKey)
	_, e = bind(unadmitted, "unapproved")
	if !errors.Is(e, ErrUnauthorized) {
		t.Fatal("unadmitted CA certificate authenticated", e)
	}
	if registry.HasIdentity(unadmitted.Fingerprint()) {
		t.Fatal("unadmitted peer polluted identity catalog")
	}
	if _, e = s.bindVerifiedIdentity("legacy", unadmitted.Fingerprint(), unadmitted.ValidUntil()); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("legacy bind bypassed ledger", e)
	}
	if _, e = s.Register(secret, "legacy", true); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("certificate composition accepted group registration", e)
	}
	if len(s.tokens) != 0 {
		t.Fatal("certificate login minted bearer token")
	}
	if _, e = s.Poll(a.device.ID); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("public device ID used as bearer token", e)
	}
	if _, e = s.pollAs(actorRef{deviceID: b.device.ID, handle: a.handle}); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("cross connection poll accepted", e)
	}
	wrong := actorRef{deviceID: b.device.ID, handle: a.handle}
	for _, check := range []func() error{
		func() error { _, e := s.requestAs(wrong, a.device.ID); return e },
		func() error { _, e := s.decideAs(wrong, "unknown", true); return e },
		func() error { return s.signalAs(wrong, "unknown", "offer", "v=0") },
		func() error { return s.endAs(wrong, "unknown") },
		func() error { _, e := s.beginPairingAs(wrong, a.device.ID); return e },
		func() error { return s.revokeTrustAs(wrong, ap.Fingerprint()) },
		func() error { return s.logoutAs(wrong) },
	} {
		if e := check(); !errors.Is(e, ErrUnauthorized) {
			t.Fatal("cross connection command accepted", e)
		}
	}
	if _, e = b.Poll(); e != nil {
		t.Fatal("wrong actor closed genuine connection", e)
	}

	if _, e = s.openCertificateConnection(ap, "replay", true); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("consumed TLS proof accepted", e)
	}
	proposal, e := a.BeginPairing(b.device.ID)
	if e != nil {
		t.Fatal(e)
	}
	if e = a.DecidePairing(proposal.ID, true); e != nil {
		t.Fatal(e)
	}
	if _, e = a.Request(b.device.ID); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("one-sided pair authorized view", e)
	}
	if e = s.decidePairingAs(actorRef{deviceID: b.device.ID, handle: a.handle}, proposal.ID, true); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("cross connection approval accepted", e)
	}
	if e = b.DecidePairing(proposal.ID, true); e != nil {
		t.Fatal(e)
	}
	ss, e := a.Request(b.device.ID)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = b.Decide(ss.ID, true); e != nil {
		t.Fatal(e)
	}
	if e = a.Signal(ss.ID, "offer", "v=0"); e != nil {
		t.Fatal(e)
	}
	if e = s.revokeCertificate(bp.CertificateID()); e != nil {
		t.Fatal(e)
	}
	if _, e = b.Poll(); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("revoked certificate kept login", e)
	}
	p, e := a.Poll()
	if e != nil || len(p.Events) != 1 || p.Events[0].Session.Reason != "certificate revoked or unavailable" {
		t.Fatal("revoked session", p, e)
	}
	if !registry.Trusted(ap.Fingerprint(), bp.Fingerprint()) {
		t.Fatal("certificate revocation silently mutated device pairing")
	}
	reopened, e := persistence.OpenCertificateLedger(path)
	if e != nil {
		t.Fatal(e)
	}
	enrollment = newCertificateEnrollment(signer, reopened, clock)
	s = newCertificateGuardedService(secret, clock, registry, enrollment)
	if _, e = bind(proof(bDER, bKey), "B"); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("revoked certificate restored across reopen", e)
	}
	// Same stable key may receive a different explicitly approved certificate,
	// but no old certificate, login, session or consent is restored.
	renewal := proof(issueApproved(t, enrollment, bCSR), bKey)
	if renewal.CertificateID() == bp.CertificateID() || renewal.Fingerprint() != bp.Fingerprint() {
		t.Fatal("renewal identity distinction")
	}
	if enrollment.admitted(bp.CertificateID(), bp.Fingerprint()) {
		t.Fatal("renewal reactivated revoked cert")
	}
	a, e = bind(proof(aDER, aKey), "A")
	if e != nil {
		t.Fatal(e)
	}
	b, e = bind(renewal, "B")
	if e != nil {
		t.Fatal(e)
	}
	fresh, e := a.Request(b.device.ID)
	if e != nil || fresh.ID == ss.ID || fresh.State != domain.Requested {
		t.Fatal(fresh, e)
	}
	if e = a.Signal(fresh.ID, "offer", "v=0"); !errors.Is(e, ErrConflict) {
		t.Fatal("old consent restored", e)
	}
	old := a
	a.Close()
	if _, e = old.Poll(); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("closed connection still authorized", e)
	}
	a, e = bind(proof(aDER, aKey), "A")
	if e != nil {
		t.Fatal(e)
	}
	old.Close()
	if _, e = a.Poll(); e != nil {
		t.Fatal("stale close retired new connection", e)
	}
	if _, e = s.requestAs(old.actor(), b.device.ID); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("old connection reused", e)
	}
}

type failingCertificateLedger struct {
	ports.CertificateLedger
	failIssue, failRevoke bool
}

func (f *failingCertificateLedger) RecordIssued(r domain.CertificateRecord) error {
	if f.failIssue {
		return errors.New("simulated write failure")
	}
	return f.CertificateLedger.RecordIssued(r)
}
func (f *failingCertificateLedger) Revoke(id string) error {
	if f.failRevoke {
		return errors.New("simulated revoke failure")
	}
	return f.CertificateLedger.Revoke(id)
}
func TestCertificateLedgerFailureClosesAdmission(t *testing.T) {
	now := time.Now().UTC().Truncate(time.Second)
	ca := makeLabCA(t, now, 301)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(t.TempDir(), "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	f := &failingCertificateLedger{CertificateLedger: ledger}
	enrollment := newCertificateEnrollment(signer, f, func() time.Time { return now })
	csr, _ := testCSR(t)
	approved := issueApproved(t, enrollment, csr)
	rec, e := domain.DescribeClientCertificate(approved)
	if e != nil {
		t.Fatal(e)
	}
	p, e := enrollment.begin(csr)
	if e != nil {
		t.Fatal(e)
	}
	f.failIssue = true
	if der, e := enrollment.decide(p.ID, p.RequestDigest, p.IdentityID, true); der != nil || !errors.Is(e, ErrCertificateLedgerUnavailable) {
		t.Fatal("certificate released before durable write", e)
	}
	f.failIssue = false
	if enrollment.admitted(rec.CertificateID, rec.IdentityID) {
		t.Fatal("degraded ledger admitted prior certificate")
	}
	if _, e = enrollment.decide(p.ID, p.RequestDigest, p.IdentityID, true); !errors.Is(e, ErrCertificateLedgerUnavailable) {
		t.Fatal("failed approval replayed", e)
	}
	enrollment = newCertificateEnrollment(signer, f, func() time.Time { return now })
	// Synthetic transport handoff to validate the application closure on
	// failed durable revoke; actual TLS possession is tested separately.
	registry, e := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, func() time.Time { return now })
	if e != nil {
		t.Fatal(e)
	}
	request, e := domain.ParseEnrollmentRequest(csr)
	if e != nil {
		t.Fatal(e)
	}
	svc := newCertificateGuardedService(secret, func() time.Time { return now }, registry, enrollment)
	login, e := svc.openCertificateConnection(&fixturePeerProof{evidence: ports.PeerEvidence{Fingerprint: rec.IdentityID, CertificateID: rec.CertificateID, PublicKeyDER: request.PublicKeyDER, ValidUntil: rec.NotAfter}}, "fixture", true)
	if e != nil {
		t.Fatal(e)
	}

	f.failRevoke = true
	if e = svc.revokeCertificate(rec.CertificateID); !errors.Is(e, ErrCertificateLedgerUnavailable) {
		t.Fatal("failed revocation claimed success", e)
	}
	if enrollment.admitted(rec.CertificateID, rec.IdentityID) {
		t.Fatal("failed revoke allowed admission")
	}
	if _, e = login.Poll(); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("failed revoke kept live login", e)
	}
}

// This deliberately synthetic proof is confined to storage-fault tests.
type fixturePeerProof struct {
	evidence ports.PeerEvidence
	used     bool
}

func (p *fixturePeerProof) Consume() (ports.PeerEvidence, error) {
	if p.used {
		return ports.PeerEvidence{}, ErrUnauthorized
	}
	p.used = true
	return p.evidence, nil
}

func TestCertificateConnectionOneProofOneLeaseAndScopedClose(t *testing.T) {
	now := time.Now().UTC().Truncate(time.Second)
	clock := func() time.Time { return now }
	ca := makeLabCA(t, now, 401)
	server := ca.issue(t, now, 402, true)
	signer, e := certificateissuer.New(ca.cert, ca.key)
	if e != nil {
		t.Fatal(e)
	}
	ledger, e := persistence.InitializeCertificateLedger(filepath.Join(t.TempDir(), "ledger"))
	if e != nil {
		t.Fatal(e)
	}
	enrollment := newCertificateEnrollment(signer, ledger, clock)
	registry, e := OpenIdentityRegistry(&faultIdentityStore{snapshot: domain.EmptyIdentitySnapshot()}, clock)
	if e != nil {
		t.Fatal(e)
	}
	s := newCertificateGuardedService(secret, clock, registry, enrollment)
	csr, key := testCSR(t)
	der := issueApproved(t, enrollment, csr)
	proof := func() identitytls.ClientIdentity {
		t.Helper()
		state, e := labHandshake(now, ca, server, tls.Certificate{Certificate: [][]byte{der}, PrivateKey: key})
		if e != nil {
			t.Fatal(e)
		}
		p, e := identitytls.VerifyClientState(state, ca.roots, now)
		if e != nil {
			t.Fatal(e)
		}
		return p
	}
	p := proof()
	type result struct {
		c   *certificateConnection
		err error
	}
	results := make(chan result, 2)
	// Two copies share one consume bit; even concurrently only one lease opens.
	for _, v := range []identitytls.ClientIdentity{p, p} {
		go func(v identitytls.ClientIdentity) {
			c, e := s.openCertificateConnection(v, "A", false)
			results <- result{c, e}
		}(v)
	}
	var old *certificateConnection
	denied := 0
	for i := 0; i < 2; i++ {
		r := <-results
		if r.err == nil && r.c != nil {
			old = r.c
		} else if errors.Is(r.err, ErrUnauthorized) {
			denied++
		} else {
			t.Fatal(r.err)
		}
	}
	if old == nil || denied != 1 || len(s.devices) != 1 || len(s.tokens) != 0 {
		t.Fatal("concurrent proof reused", denied)
	}
	old.Close()
	if _, e = s.openCertificateConnection(p, "replay after close", false); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("closed handshake reused", e)
	}
	var scoped *certificateConnection
	expected := errors.New("simulated transport failure")
	if e = s.withCertificateConnection(proof(), "A", false, func(c *certificateConnection) error {
		scoped = c
		if _, e := c.Poll(); e != nil {
			t.Fatal(e)
		}
		return expected
	}); !errors.Is(e, expected) {
		t.Fatal("handler error hidden", e)
	}
	if scoped == nil {
		t.Fatal("handler not entered")
	}
	if _, e = scoped.Poll(); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("handler exit left authorization", e)
	}
	if len(s.devices) != 0 || len(s.tokens) != 0 {
		t.Fatal("closed handlers kept login")
	}
	fresh, e := s.openCertificateConnection(proof(), "A", false)
	if e != nil {
		t.Fatal(e)
	}
	scoped.Close()
	old.Close()
	if _, e = fresh.Poll(); e != nil {
		t.Fatal("stale close retired fresh lease", e)
	}
	lastSeen := s.devices[fresh.device.ID].device.LastSeen
	now = now.Add(time.Second)
	if _, e = s.pollAs(actorRef{deviceID: fresh.device.ID, handle: old.handle}); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("wrong old handle", e)
	}
	if !s.devices[fresh.device.ID].device.LastSeen.Equal(lastSeen) {
		t.Fatal("denied request refreshed heartbeat")
	}
	fresh.Close()
}
func TestCertificateConnectionNoLegacyFallback(t *testing.T) {
	s := newCertificateGuardedService(secret, time.Now, nil, nil)
	legacy := New(secret, nil)
	legacyLogin, e := legacy.Register(secret, "old fixture", false)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = s.Poll(legacyLogin.Token); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("valid old preview bearer accepted in certificate composition", e)
	}

	if _, e := s.Register(secret, "fixture", true); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("missing admission ledger fell back to group token", e)
	}
	if _, e := s.openCertificateConnection(nil, "fixture", true); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("missing proof authenticated", e)
	}
	if len(s.devices) != 0 || len(s.tokens) != 0 {
		t.Fatal("failed admission created login")
	}
}
