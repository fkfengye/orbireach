package domain

import (
	"crypto/sha256"
	"crypto/x509"
	"encoding/hex"
	"time"
)

const CertificateLifetime = 24 * time.Hour

// CertificateRecord is public metadata only. The exact DER fingerprint
// distinguishes a renewed certificate from a revoked older certificate.
type CertificateRecord struct {
	CertificateID string    `json:"certificateId"`
	IdentityID    string    `json:"identityId"`
	NotBefore     time.Time `json:"notBefore"`
	NotAfter      time.Time `json:"notAfter"`
}

func CertificateDigest(der []byte) string {
	digest := sha256.Sum256(der)
	return hex.EncodeToString(digest[:])
}
func ValidCertificateDigest(id string) bool { return validIdentityID(id) }
func (r CertificateRecord) Validate() error {
	if !ValidCertificateDigest(r.CertificateID) || !validIdentityID(r.IdentityID) ||
		r.NotBefore.IsZero() || !r.NotBefore.Before(r.NotAfter) || r.NotAfter.Sub(r.NotBefore) > CertificateLifetime {
		return ErrInvalid
	}
	return nil
}
func (r CertificateRecord) ValidAt(now time.Time) bool {
	return r.Validate() == nil && !now.Before(r.NotBefore) && now.Before(r.NotAfter)
}

// Public validation only; does not prove chain trust or key possession.
func DescribeClientCertificate(der []byte) (CertificateRecord, error) {
	if len(der) == 0 || len(der) > 8192 {
		return CertificateRecord{}, ErrInvalid
	}
	c, e := x509.ParseCertificate(der)
	if e != nil || c.IsCA || c.KeyUsage != x509.KeyUsageDigitalSignature ||
		len(c.ExtKeyUsage) != 1 || c.ExtKeyUsage[0] != x509.ExtKeyUsageClientAuth || len(c.UnknownExtKeyUsage) != 0 ||
		len(c.DNSNames) != 0 || len(c.IPAddresses) != 0 || len(c.EmailAddresses) != 0 || len(c.URIs) != 0 {
		return CertificateRecord{}, ErrInvalid
	}
	id, e := P256PublicFingerprint(c.RawSubjectPublicKeyInfo)
	if e != nil {
		return CertificateRecord{}, e
	}
	r := CertificateRecord{CertificateID: CertificateDigest(der), IdentityID: id, NotBefore: c.NotBefore.UTC(), NotAfter: c.NotAfter.UTC()}
	return r, r.Validate()
}
