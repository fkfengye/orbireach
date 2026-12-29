package domain

import (
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/sha256"
	"crypto/x509"
	"encoding/hex"
)

// P256PublicFingerprint defines a candidate, algorithm-tagged public identity
// format for platform keystores. It does not prove key possession, enroll a
// device or migrate the existing v1 Ed25519 metadata catalog.
const P256PublicIdentityAlgorithm = "ECDSA-P256-SPKI-v1"

func P256PublicFingerprint(der []byte) (string, error) {
	if len(der) != 91 {
		return "", ErrInvalid
	}
	value, err := x509.ParsePKIXPublicKey(der)
	if err != nil {
		return "", ErrInvalid
	}
	key, ok := value.(*ecdsa.PublicKey)
	if !ok || key.Curve != elliptic.P256() || !key.Curve.IsOnCurve(key.X, key.Y) {
		return "", ErrInvalid
	}
	canonical, err := x509.MarshalPKIXPublicKey(key)
	if err != nil || !bytes.Equal(canonical, der) {
		return "", ErrInvalid
	}
	digest := sha256.Sum256(canonical)
	return hex.EncodeToString(digest[:]), nil
}
