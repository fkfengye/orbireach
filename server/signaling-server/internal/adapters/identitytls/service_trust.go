package identitytls

import (
	"bytes"
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"net"
	"net/netip"
	"strconv"
	"strings"
	"time"
	"universalremote/internal/domain"
)

// ServiceTrustProfile is explicitly configured by the operator, not discovered
// from a remote peer. Route is a numeric private/loopback address. ServiceName
// is the stable TLS reference identity, independent of the route.
type ServiceTrustProfile struct {
	Route       string `json:"route"`
	Port        int    `json:"port"`
	ServiceName string `json:"serviceName"`
	RootDER     []byte `json:"rootDER"`
}
type ServiceTrustResult struct {
	Status      string `json:"status"`
	Route       string `json:"route"`
	Port        int    `json:"port"`
	ServiceName string `json:"serviceName"`
	RootDigest  string `json:"rootDigest,omitempty"`
	LeafDigest  string `json:"leafDigest,omitempty"`
	Protocol    string `json:"protocol,omitempty"`
}

func validReferenceIdentity(name string) bool {
	if name == "" || len(name) > 253 || strings.HasSuffix(name, ".") {
		return false
	}
	if addr, e := netip.ParseAddr(name); e == nil {
		return addr.Zone() == ""
	}
	for _, label := range strings.Split(name, ".") {
		if len(label) == 0 || len(label) > 63 || label[0] == '-' || label[len(label)-1] == '-' {
			return false
		}
		for _, c := range label {
			if !(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-') {
				return false
			}
		}
	}
	return true
}
func loadServiceRoot(der []byte, now time.Time) (*x509.CertPool, error) {
	if len(der) == 0 || len(der) > 8192 {
		return nil, domain.ErrInvalid
	}
	root, e := x509.ParseCertificate(der)
	if e != nil || !bytes.Equal(root.Raw, der) || !root.IsCA || !root.BasicConstraintsValid || root.KeyUsage&x509.KeyUsageCertSign == 0 ||
		now.Before(root.NotBefore) || !now.Before(root.NotAfter) || len(root.UnhandledCriticalExtensions) > 0 ||
		!bytes.Equal(root.RawIssuer, root.RawSubject) || root.CheckSignatureFrom(root) != nil {
		return nil, domain.ErrInvalid
	}
	pool := x509.NewCertPool()
	pool.AddCert(root)
	return pool, nil
}
func serverAuthOnly(leaf *x509.Certificate) bool {
	if leaf == nil || leaf.IsCA || len(leaf.UnknownExtKeyUsage) > 0 {
		return false
	}
	for _, use := range leaf.ExtKeyUsage {
		if use == x509.ExtKeyUsageServerAuth {
			return true
		}
	}
	return false
}

// VerifyServiceTrust performs a credential-free, one-shot TLS verification.
// The TLS implementation verifies the explicitly configured identity and
// issuer on the same connection. No application bytes, client certificate,
// bearer secret, trust-store mutation, automatic enrollment or legacy retry.
// Standard Go chain verification does not perform online CRL/OCSP checks;
// this is a trust preflight only, not a persistent or production login grant.
func VerifyServiceTrust(ctx context.Context, p ServiceTrustProfile) ServiceTrustResult {
	result := ServiceTrustResult{Status: "invalid-profile", Route: p.Route, Port: p.Port, ServiceName: p.ServiceName}
	addr, e := netip.ParseAddr(p.Route)
	if ctx == nil || e != nil || addr.Zone() != "" || (!addr.IsLoopback() && !addr.IsPrivate()) ||
		p.Port < 1 || p.Port > 65535 || !validReferenceIdentity(p.ServiceName) {
		return result
	}
	roots, e := loadServiceRoot(p.RootDER, time.Now())
	if e != nil {
		return result
	}
	result.RootDigest = domain.CertificateDigest(p.RootDER)
	ctx, cancel := context.WithTimeout(ctx, 5*time.Second)
	defer cancel()
	raw, e := (&net.Dialer{}).DialContext(ctx, "tcp", net.JoinHostPort(addr.String(), strconv.Itoa(p.Port)))
	if e != nil {
		result.Status = "unreachable"
		return result
	}
	defer raw.Close()
	deadline, _ := ctx.Deadline()
	if e = raw.SetDeadline(deadline); e != nil {
		result.Status = "tls-failed"
		return result
	}
	secure := tls.Client(raw, &tls.Config{RootCAs: roots, ServerName: p.ServiceName, MinVersion: tls.VersionTLS12, SessionTicketsDisabled: true})
	defer secure.Close()
	if e = secure.HandshakeContext(ctx); e != nil {
		var certErr *tls.CertificateVerificationError
		if errors.As(e, &certErr) {
			result.Status = "identity-rejected"
		} else {
			result.Status = "tls-failed"
		}
		return result
	}
	state := secure.ConnectionState()
	if !state.HandshakeComplete || state.DidResume || len(state.VerifiedChains) == 0 ||
		len(state.PeerCertificates) == 0 || !serverAuthOnly(state.PeerCertificates[0]) {
		result.Status = "identity-rejected"
		return result
	}
	switch state.Version {
	case tls.VersionTLS12:
		result.Protocol = "TLS 1.2"
	case tls.VersionTLS13:
		result.Protocol = "TLS 1.3"
	default:
		result.Status = "tls-failed"
		return result
	}
	result.LeafDigest = domain.CertificateDigest(state.PeerCertificates[0].Raw)
	result.Status = "verified"
	return result
}
