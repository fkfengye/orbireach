package domain

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/sha256"
	"crypto/x509"
	"encoding/hex"
	"os"
	"testing"
)

func TestP256PublicFingerprint(t *testing.T) {
	k, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	der, err := x509.MarshalPKIXPublicKey(&k.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	got, err := P256PublicFingerprint(der)
	digest := sha256.Sum256(der)
	if err != nil || got != hex.EncodeToString(digest[:]) {
		t.Fatal(got, err)
	}
	if _, err = P256PublicFingerprint(append(append([]byte{}, der...), 0)); err == nil {
		t.Fatal("trailing data accepted")
	}
	if _, err = P256PublicFingerprint([]byte{1, 2, 3}); err == nil {
		t.Fatal("malformed data accepted")
	}
	other, err := ecdsa.GenerateKey(elliptic.P384(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	wrong, err := x509.MarshalPKIXPublicKey(&other.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = P256PublicFingerprint(wrong); err == nil {
		t.Fatal("wrong curve accepted")
	}
}

// Optional CNG interoperability check uses only a public DER file generated
// from a disposable test key. It is not required for non-Windows unit tests.
func TestWindowsCNGFingerprintInterop(t *testing.T) {
	path, expected := os.Getenv("ORBIREACH_TEST_PUBLIC_DER"), os.Getenv("ORBIREACH_TEST_FINGERPRINT")
	if path == "" || expected == "" {
		t.Skip("no disposable Windows test fixture")
	}
	der, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	got, err := P256PublicFingerprint(der)
	if err != nil || got != expected {
		t.Fatal(got, err)
	}
}
