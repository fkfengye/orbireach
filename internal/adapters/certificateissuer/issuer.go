// Package certificateissuer provides a bounded local X.509 signing adapter.
// No key generation, storage, trust-store modification, or listener.
package certificateissuer

import (
	"bytes"
	"crypto"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"math/big"
	"time"
	"universalremote/internal/domain"
)

type Issuer struct {
	ca     *x509.Certificate
	signer crypto.Signer
}

// This development composition requires one explicitly selected self-signed
// root. It does not provide production CA custody, rotation or key provisioning.
func New(ca *x509.Certificate, signer crypto.Signer) (*Issuer, error) {
	if ca == nil || signer == nil || !ca.IsCA || !ca.BasicConstraintsValid || ca.KeyUsage&x509.KeyUsageCertSign == 0 {
		return nil, domain.ErrInvalid
	}
	// Reparse immutable certificate bytes and check the actual signer matches.
	owned, e := x509.ParseCertificate(ca.Raw)
	if e != nil || !owned.IsCA || !owned.BasicConstraintsValid ||
		owned.KeyUsage&x509.KeyUsageCertSign == 0 || owned.CheckSignatureFrom(owned) != nil {
		return nil, domain.ErrInvalid
	}
	pub, e := x509.MarshalPKIXPublicKey(signer.Public())
	if e != nil || !bytes.Equal(pub, owned.RawSubjectPublicKeyInfo) {
		return nil, domain.ErrInvalid
	}
	return &Issuer{owned, signer}, nil
}
func (i *Issuer) Issue(publicKeyDER []byte, now time.Time) ([]byte, error) {
	if i == nil || i.ca == nil || i.signer == nil || now.IsZero() || now.Before(i.ca.NotBefore) || !now.Before(i.ca.NotAfter) {
		return nil, domain.ErrUnauthorized
	}
	if _, e := domain.P256PublicFingerprint(publicKeyDER); e != nil {
		return nil, e
	}
	pub, e := x509.ParsePKIXPublicKey(publicKeyDER)
	if e != nil {
		return nil, e
	}
	// No identity privilege, CA attribute or requested subject comes from CSR.
	// X.509 times use whole seconds; keep the complete interval within the cap.
	start := now.UTC().Truncate(time.Second)
	if start.Before(i.ca.NotBefore) {
		start = i.ca.NotBefore
	}
	end := start.Add(domain.CertificateLifetime)
	if i.ca.NotAfter.Before(end) {
		end = i.ca.NotAfter
	}
	if !now.Before(end) {
		return nil, domain.ErrUnauthorized
	}
	serial, e := rand.Int(rand.Reader, new(big.Int).Lsh(big.NewInt(1), 128))
	if e != nil {
		return nil, e
	}
	if serial.Sign() == 0 {
		return nil, domain.ErrInvalid
	}
	tpl := &x509.Certificate{SerialNumber: serial, Subject: pkix.Name{CommonName: "OrbiReach Device"}, NotBefore: start, NotAfter: end,
		BasicConstraintsValid: true, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
	return x509.CreateCertificate(rand.Reader, tpl, i.ca, pub, i.signer)
}
