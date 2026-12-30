package ports

import "time"

// PeerEvidence is public metadata produced by the trusted transport.
// It is not itself an authentication credential. The adapter owns the
// actual connection and supplies exactly one fresh proof per handshake.
type PeerEvidence struct {
	Fingerprint   string
	CertificateID string
	PublicKeyDER  []byte
	ValidUntil    time.Time
}
type VerifiedPeerProof interface {
	// Consume succeeds at most once, including across copies of the proof.
	Consume() (PeerEvidence, error)
}
