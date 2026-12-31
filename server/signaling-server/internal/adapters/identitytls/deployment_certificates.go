package identitytls

import (
	"bytes"
	"crypto/tls"
	"crypto/x509"
	"fmt"
	"time"
)

// Separate explicit roots for service and device authentication. Only direct
// root-signed service certificates are supported in this first deployment.
func ValidateDeploymentCertificates(name string, serviceRoot, clientRoot []byte, server tls.Certificate, now time.Time) (*x509.CertPool, error) {
	if !validReferenceIdentity(name) || len(server.Certificate) != 1 || server.PrivateKey == nil {
		return nil, fmt.Errorf("invalid service identity or certificate chain")
	}
	sp, e := loadServiceRoot(serviceRoot, now)
	if e != nil {
		return nil, fmt.Errorf("invalid service root")
	}
	cp, e := loadServiceRoot(clientRoot, now)
	if e != nil {
		return nil, fmt.Errorf("invalid client root")
	}
	sr, _ := x509.ParseCertificate(serviceRoot)
	cr, _ := x509.ParseCertificate(clientRoot)
	if bytes.Equal(sr.RawSubjectPublicKeyInfo, cr.RawSubjectPublicKeyInfo) {
		return nil, fmt.Errorf("service and client roots must have different keys")
	}
	leaf, e := x509.ParseCertificate(server.Certificate[0])
	if e != nil || leaf.IsCA || leaf.KeyUsage != x509.KeyUsageDigitalSignature ||
		len(leaf.ExtKeyUsage) != 1 || leaf.ExtKeyUsage[0] != x509.ExtKeyUsageServerAuth || len(leaf.UnknownExtKeyUsage) != 0 {
		return nil, fmt.Errorf("server certificate must be serverAuth only")
	}
	if _, e = leaf.Verify(x509.VerifyOptions{Roots: sp, DNSName: name, CurrentTime: now, KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}); e != nil {
		return nil, fmt.Errorf("service certificate chain or name rejected")
	}
	return cp, nil
}
