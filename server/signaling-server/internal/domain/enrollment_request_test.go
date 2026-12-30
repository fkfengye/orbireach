package domain

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"os"
	"testing"
)

func TestEnrollmentRequestStrictPublicValidation(t *testing.T) {
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	der, err := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, key)
	if err != nil {
		t.Fatal(err)
	}
	request, err := ParseEnrollmentRequest(der)
	if err != nil {
		t.Fatal(err)
	}
	spki, err := x509.MarshalPKIXPublicKey(&key.PublicKey)
	if err != nil {
		t.Fatal(err)
	}
	expected, _ := P256PublicFingerprint(spki)
	if request.Fingerprint != expected {
		t.Fatal("fingerprint mismatch")
	}
	mutated := append([]byte(nil), der...)
	mutated[len(mutated)-1] ^= 1
	for _, bad := range [][]byte{mutated, der[:len(der)-1], append(append([]byte(nil), der...), 0), make([]byte, 4097)} {
		if _, err = ParseEnrollmentRequest(bad); err == nil {
			t.Fatal("malformed or tampered request accepted")
		}
	}
	for _, tpl := range []*x509.CertificateRequest{
		{Subject: pkix.Name{CommonName: "unrelated"}, SignatureAlgorithm: x509.ECDSAWithSHA256},
		{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, DNSNames: []string{"example.test"}, SignatureAlgorithm: x509.ECDSAWithSHA256},
		{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment", Organization: []string{"other"}}, SignatureAlgorithm: x509.ECDSAWithSHA256},
	} {
		bad, err := x509.CreateCertificateRequest(rand.Reader, tpl, key)
		if err != nil {
			t.Fatal(err)
		}
		if _, err = ParseEnrollmentRequest(bad); err == nil {
			t.Fatal("unexpected request scope accepted")
		}
	}
	wrong, err := ecdsa.GenerateKey(elliptic.P384(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	bad, err := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA384}, wrong)
	if err != nil {
		t.Fatal(err)
	}
	if _, err = ParseEnrollmentRequest(bad); err == nil {
		t.Fatal("wrong key/signature algorithm accepted")
	}
}
func TestWindowsCNGEnrollmentRequestInterop(t *testing.T) {
	path, expected := os.Getenv("ORBIREACH_TEST_CSR"), os.Getenv("ORBIREACH_TEST_FINGERPRINT")
	if path == "" || expected == "" {
		t.Skip("no disposable CNG CSR")
	}
	raw, err := os.ReadFile(path)
	if err != nil {
		t.Fatal(err)
	}
	request, err := ParseEnrollmentRequest(raw)
	if err != nil || request.Fingerprint != expected {
		t.Fatal("CNG signed request mismatch", err)
	}
}
