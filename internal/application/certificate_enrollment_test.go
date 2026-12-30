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
	bind := func(p identitytls.ClientIdentity, name string) (Credentials, error) {
		t.Helper()
		d, e := registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, p.PublicKeyDER(), name)
		if e != nil {
			t.Fatal(e)
		}
		c, e := s.Register(secret, name, true)
		if e != nil {
			t.Fatal(e)
		}
		_, e = s.bindVerifiedCertificate(c.Token, d.ID, p.CertificateID(), p.ValidUntil())
		return c, e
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
	bad, e := bind(unadmitted, "unapproved")
	if !errors.Is(e, ErrUnauthorized) {
		t.Fatal("unadmitted CA certificate authenticated", e)
	}
	if _, e = s.bindVerifiedIdentity(bad.Token, unadmitted.Fingerprint(), unadmitted.ValidUntil()); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("legacy bind bypassed ledger", e)
	}
	mutuallyApprove(t, s, a, b)
	ss, e := s.Request(a.Token, b.Device.ID)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = s.Decide(b.Token, ss.ID, true); e != nil {
		t.Fatal(e)
	}
	if e = s.Signal(a.Token, ss.ID, "offer", "v=0"); e != nil {
		t.Fatal(e)
	}
	if e = s.revokeCertificate(bp.CertificateID()); e != nil {
		t.Fatal(e)
	}
	if _, e = s.Poll(b.Token); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("revoked certificate kept login", e)
	}
	p, e := s.Poll(a.Token)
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
	a, e = bind(ap, "A")
	if e != nil {
		t.Fatal(e)
	}
	b, e = bind(renewal, "B")
	if e != nil {
		t.Fatal(e)
	}
	fresh, e := s.Request(a.Token, b.Device.ID)
	if e != nil || fresh.ID == ss.ID || fresh.State != domain.Requested {
		t.Fatal(fresh, e)
	}
	if e = s.Signal(a.Token, fresh.ID, "offer", "v=0"); !errors.Is(e, ErrConflict) {
		t.Fatal("old consent restored", e)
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
	d, e := registry.RecordVerifiedDeviceForAlgorithm(domain.P256PublicIdentityAlgorithm, request.PublicKeyDER, "fixture")
	if e != nil {
		t.Fatal(e)
	}
	svc := newCertificateGuardedService(secret, func() time.Time { return now }, registry, enrollment)
	login, e := svc.Register(secret, "fixture", true)
	if e != nil {
		t.Fatal(e)
	}
	if _, e = svc.bindVerifiedCertificate(login.Token, d.ID, rec.CertificateID, rec.NotAfter); e != nil {
		t.Fatal(e)
	}
	f.failRevoke = true
	if e = svc.revokeCertificate(rec.CertificateID); !errors.Is(e, ErrCertificateLedgerUnavailable) {
		t.Fatal("failed revocation claimed success", e)
	}
	if enrollment.admitted(rec.CertificateID, rec.IdentityID) {
		t.Fatal("failed revoke allowed admission")
	}
	if _, e = svc.Poll(login.Token); !errors.Is(e, ErrUnauthorized) {
		t.Fatal("failed revoke kept live login", e)
	}
}
