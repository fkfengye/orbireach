package ports

import (
	"time"
	"universalremote/internal/domain"
)

// CertificateLedger stores only public, exact-certificate admissions and
// irreversible revocation marks. Unknown certificates never authorize login.
type CertificateLedger interface {
	RecordIssued(domain.CertificateRecord) error
	Lookup(certificateID string) (domain.CertificateRecord, bool, error) // record, revoked, error
	Revoke(certificateID string) error
}

// The trusted local signer is injected; not an HTTP API, CA key store or
// arbitrary message-signing mechanism.
type ClientCertificateSigner interface {
	Issue(publicKeyDER []byte, now time.Time) ([]byte, error)
}
