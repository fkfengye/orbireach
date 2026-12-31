// Package identitytls translates a successfully authenticated transport into
// public identity metadata. It neither listens on a socket nor grants access.
package identitytls

import (
	"bytes"
	"crypto/tls"
	"crypto/x509"
	"sync/atomic"
	"time"
	"universalremote/internal/domain"
	"universalremote/internal/ports"
)

type ClientIdentity struct {
	fingerprint   string
	certificateID string
	publicKey     []byte
	validUntil    time.Time
	consumed      *atomic.Bool
}

func (i ClientIdentity) Fingerprint() string   { return i.fingerprint }
func (i ClientIdentity) CertificateID() string { return i.certificateID }
func (i ClientIdentity) ValidUntil() time.Time { return i.validUntil }
func (i ClientIdentity) Consume() (ports.PeerEvidence, error) {
	if i.consumed == nil || !i.consumed.CompareAndSwap(false, true) {
		return ports.PeerEvidence{}, domain.ErrUnauthorized
	}
	return ports.PeerEvidence{Fingerprint: i.fingerprint, CertificateID: i.certificateID, PublicKeyDER: i.PublicKeyDER(), ValidUntil: i.validUntil}, nil
}
func (i ClientIdentity) PublicKeyDER() []byte { return append([]byte(nil), i.publicKey...) }

// VerifyClientState must be called with the server-side state of a fresh
// completed TLS handshake, never caller-supplied JSON or certificates alone.
// roots is an explicit, trusted issuer set chosen by the local adapter, not
// enrollment-request input or the machine's ambient trust store. This validates
// transport possession + certificate policy; it is NOT pairing, enrollment
// approval, session consent or a reusable login credential.
func VerifyClientState(state tls.ConnectionState, roots *x509.CertPool, now time.Time) (ClientIdentity, error) {
	deny := func() (ClientIdentity, error) { return ClientIdentity{}, domain.ErrUnauthorized }
	if roots == nil || now.IsZero() || !state.HandshakeComplete || state.DidResume ||
		(state.Version != tls.VersionTLS12 && state.Version != tls.VersionTLS13) ||
		len(state.PeerCertificates) == 0 || len(state.VerifiedChains) == 0 {
		return deny()
	}
	leaf := state.PeerCertificates[0]
	if leaf == nil || leaf.IsCA || leaf.KeyUsage != x509.KeyUsageDigitalSignature ||
		len(leaf.ExtKeyUsage) != 1 || leaf.ExtKeyUsage[0] != x509.ExtKeyUsageClientAuth ||
		len(leaf.UnknownExtKeyUsage) != 0 || now.Before(leaf.NotBefore) || !now.Before(leaf.NotAfter) {
		return deny()
	}
	verifiedLeaf := false
	for _, chain := range state.VerifiedChains {
		if len(chain) > 1 && chain[0] != nil && bytes.Equal(chain[0].Raw, leaf.Raw) {
			verifiedLeaf = true
			break
		}
	}
	if !verifiedLeaf {
		return deny()
	}
	intermediates := x509.NewCertPool()
	for _, cert := range state.PeerCertificates[1:] {
		if cert == nil {
			return deny()
		}
		intermediates.AddCert(cert)
	}
	chains, err := leaf.Verify(x509.VerifyOptions{
		Roots: roots, Intermediates: intermediates, CurrentTime: now,
		KeyUsages: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth},
	})
	if err != nil || len(chains) == 0 {
		return deny()
	}
	fp, err := domain.P256PublicFingerprint(leaf.RawSubjectPublicKeyInfo)
	if err != nil {
		return deny()
	}
	// Bound the public proof to the earliest expiration in all accepted
	// certificate chains, rather than relying solely on the leaf lifetime.
	until := leaf.NotAfter.UTC()
	for _, chain := range chains {
		for _, cert := range chain {
			if cert.NotAfter.Before(until) {
				until = cert.NotAfter.UTC()
			}
		}
	}
	if !now.Before(until) {
		return deny()
	}
	return ClientIdentity{
		fingerprint: fp, certificateID: domain.CertificateDigest(leaf.Raw),
		publicKey:  append([]byte(nil), leaf.RawSubjectPublicKeyInfo...),
		validUntil: until, consumed: &atomic.Bool{},
	}, nil
}
