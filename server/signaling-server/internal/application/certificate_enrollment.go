package application

import (
	"errors"
	"sync"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

const enrollmentTTL = 90 * time.Second
const maxEnrollmentProposals = 64

var ErrCertificateLedgerUnavailable = errors.New("certificate ledger unavailable; recovery required")

type enrollmentProposal struct {
	ID, RequestDigest, IdentityID string
	Expires                       time.Time
}
type pendingEnrollment struct {
	proposal  enrollmentProposal
	publicKey []byte
}

// Local composition only. The trusted local operator must compare the exact
// public request digest and full fingerprint before deciding. No HTTP route,
// private-key storage, automatic issuance, pairing or viewing grant.
type certificateEnrollment struct {
	mu       sync.Mutex
	now      ports.Clock
	signer   ports.ClientCertificateSigner
	ledger   ports.CertificateLedger
	pending  map[string]pendingEnrollment
	lastWall time.Time
	degraded bool
}

func newCertificateEnrollment(signer ports.ClientCertificateSigner, ledger ports.CertificateLedger, now ports.Clock) *certificateEnrollment {
	if now == nil {
		now = time.Now
	}
	return &certificateEnrollment{signer: signer, ledger: ledger, now: now, pending: make(map[string]pendingEnrollment)}
}
func (s *certificateEnrollment) clock() (time.Time, error) {
	n := s.now().UTC()
	if n.IsZero() || (!s.lastWall.IsZero() && n.Before(s.lastWall)) {
		s.degraded = true
		clear(s.pending)
	}
	if n.After(s.lastWall) {
		s.lastWall = n
	}
	if s.degraded || s.ledger == nil {
		return n, ErrCertificateLedgerUnavailable
	}
	for id, p := range s.pending {
		if !n.Before(p.proposal.Expires) {
			delete(s.pending, id)
		}
	}
	return n, nil
}
func (s *certificateEnrollment) begin(csr []byte) (enrollmentProposal, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	now, e := s.clock()
	if e != nil {
		return enrollmentProposal{}, e
	}
	if s.signer == nil {
		return enrollmentProposal{}, ErrUnauthorized
	}
	request, e := domain.ParseEnrollmentRequest(csr)
	if e != nil {
		return enrollmentProposal{}, e
	}
	digest := domain.CertificateDigest(csr)
	for _, p := range s.pending {
		if p.proposal.IdentityID == request.Fingerprint {
			return enrollmentProposal{}, ErrConflict
		}
	}
	if len(s.pending) >= maxEnrollmentProposals {
		return enrollmentProposal{}, ErrLimit
	}
	id, e := RandomID(16)
	if e != nil {
		return enrollmentProposal{}, e
	}
	if _, exists := s.pending[id]; exists {
		return enrollmentProposal{}, ErrConflict
	}
	p := enrollmentProposal{id, digest, request.Fingerprint, now.Add(enrollmentTTL)}
	s.pending[id] = pendingEnrollment{p, append([]byte(nil), request.PublicKeyDER...)}
	return p, nil
}
func (s *certificateEnrollment) decide(id, digest, fingerprint string, approve bool) ([]byte, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	now, e := s.clock()
	if e != nil {
		return nil, e
	}
	if s.signer == nil {
		return nil, ErrUnauthorized
	}
	pending, ok := s.pending[id]
	if !ok {
		return nil, ErrNotFound
	}
	if pending.proposal.RequestDigest != digest || pending.proposal.IdentityID != fingerprint {
		return nil, ErrUnauthorized
	}
	// Decision is one-shot even if signing or durable record fails.
	delete(s.pending, id)
	if !approve {
		return nil, nil
	}
	der, e := s.signer.Issue(pending.publicKey, now)
	if e != nil {
		return nil, e
	}
	record, e := domain.DescribeClientCertificate(der)
	if e != nil || record.IdentityID != fingerprint || !record.ValidAt(now) {
		return nil, ErrUnauthorized
	}
	if e = s.ledger.RecordIssued(record); e != nil {
		s.degraded = true
		clear(s.pending)
		return nil, ErrCertificateLedgerUnavailable
	}
	actual, revoked, e := s.ledger.Lookup(record.CertificateID)
	if e != nil || revoked || actual != record {
		s.degraded = true
		clear(s.pending)
		return nil, ErrCertificateLedgerUnavailable
	}
	return append([]byte(nil), der...), nil
}

// Called only with exact certificate identity derived from independently
// authenticated transport. Enrollment metadata and CSR alone are not proof.
func (s *certificateEnrollment) admitted(certificateID, identityID string) bool {
	_, ok := s.admissionDeadline(certificateID, identityID)
	return ok
}
func (s *certificateEnrollment) admissionDeadline(certificateID, identityID string) (time.Time, bool) {
	if !domain.ValidCertificateDigest(certificateID) {
		return time.Time{}, false
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	now, e := s.clock()
	if e != nil {
		return time.Time{}, false
	}
	r, revoked, e := s.ledger.Lookup(certificateID)
	if e != nil && !errors.Is(e, ErrNotFound) {
		s.degraded = true
		clear(s.pending)
	}
	if e != nil || revoked || r.CertificateID != certificateID || r.IdentityID != identityID || !r.ValidAt(now) {
		return time.Time{}, false
	}
	return r.NotAfter, true
}
func (s *certificateEnrollment) revoke(certificateID string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	if _, e := s.clock(); e != nil {
		return e
	}
	if e := s.ledger.Revoke(certificateID); e != nil {
		if errors.Is(e, ErrNotFound) {
			return e
		}
		s.degraded = true
		clear(s.pending)
		return ErrCertificateLedgerUnavailable
	}
	return nil
}
