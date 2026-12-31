package domain

import "crypto/x509"

// EnrollmentRequest identifies public material from a standard, self-signed
// PKCS#10 request. It is not a certificate, login proof or pair grant. A captured
// CSR can be replayed; a future trusted issuer must verify enrollment approval
// and a live authenticated transport must independently prove key possession.
type EnrollmentRequest struct {
	Fingerprint  string
	PublicKeyDER []byte
}

func ParseEnrollmentRequest(der []byte) (EnrollmentRequest, error) {
	if len(der) == 0 || len(der) > 4096 {
		return EnrollmentRequest{}, ErrInvalid
	}
	csr, err := x509.ParseCertificateRequest(der)
	if err != nil || csr.SignatureAlgorithm != x509.ECDSAWithSHA256 || csr.CheckSignature() != nil {
		return EnrollmentRequest{}, ErrInvalid
	}
	// The client requests no subject identity or certificate privileges.
	// A future issuer sets its own approved subject, validity, usages and SANs.
	if csr.Subject.CommonName != "OrbiReach Device Enrollment" || len(csr.Subject.Names) != 1 ||
		len(csr.Attributes) != 0 || len(csr.Extensions) != 0 || len(csr.DNSNames) != 0 ||
		len(csr.EmailAddresses) != 0 || len(csr.IPAddresses) != 0 || len(csr.URIs) != 0 {
		return EnrollmentRequest{}, ErrInvalid
	}
	fingerprint, err := P256PublicFingerprint(csr.RawSubjectPublicKeyInfo)
	if err != nil {
		return EnrollmentRequest{}, err
	}
	return EnrollmentRequest{Fingerprint: fingerprint, PublicKeyDER: append([]byte(nil), csr.RawSubjectPublicKeyInfo...)}, nil
}
