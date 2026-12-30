package application

import (
	"time"
	"universalremote/internal/ports"
)

// LocalEnrollmentCoordinator exposes only the local operator decision boundary
// to a trusted in-process composition. It is not a remote endpoint and must
// never be called with unverified remote approval data.
type LocalEnrollmentCoordinator struct{ inner *certificateEnrollment }
type LocalEnrollmentProposal struct {
	ID            string    `json:"id"`
	RequestDigest string    `json:"requestDigest"`
	IdentityID    string    `json:"identityFingerprint"`
	Expires       time.Time `json:"expires"`
}

func NewLocalEnrollmentCoordinator(signer ports.ClientCertificateSigner, ledger ports.CertificateLedger, clock ports.Clock) *LocalEnrollmentCoordinator {
	return &LocalEnrollmentCoordinator{newCertificateEnrollment(signer, ledger, clock)}
}
func (c *LocalEnrollmentCoordinator) Begin(csr []byte) (LocalEnrollmentProposal, error) {
	if c == nil || c.inner == nil {
		return LocalEnrollmentProposal{}, ErrUnauthorized
	}
	p, e := c.inner.begin(csr)
	if e != nil {
		return LocalEnrollmentProposal{}, e
	}
	return LocalEnrollmentProposal{p.ID, p.RequestDigest, p.IdentityID, p.Expires}, nil
}
func (c *LocalEnrollmentCoordinator) Decide(p LocalEnrollmentProposal, approve bool) ([]byte, error) {
	if c == nil || c.inner == nil {
		return nil, ErrUnauthorized
	}
	return c.inner.decide(p.ID, p.RequestDigest, p.IdentityID, approve)
}
