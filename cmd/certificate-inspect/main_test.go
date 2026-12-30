package main

import (
	"bytes"
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/json"
	"math/big"
	"os"
	"path/filepath"
	"testing"
	"time"
	"universalremote/internal/domain"
)

func TestInspectionPublicDERAndDistinctFingerprints(t *testing.T) {
	key, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	csr, e := x509.CreateCertificateRequest(rand.Reader, &x509.CertificateRequest{Subject: pkix.Name{CommonName: "OrbiReach Device Enrollment"}, SignatureAlgorithm: x509.ECDSAWithSHA256}, key)
	if e != nil {
		t.Fatal(e)
	}
	now := time.Now().UTC().Truncate(time.Second)
	tpl := &x509.Certificate{SerialNumber: big.NewInt(1), Subject: pkix.Name{CommonName: "disposable leaf"}, NotBefore: now, NotAfter: now.Add(time.Hour), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
	cert, e := x509.CreateCertificate(rand.Reader, tpl, tpl, &key.PublicKey, key)
	if e != nil {
		t.Fatal(e)
	}
	run := func(kind string, raw []byte) inspection {
		t.Helper()
		var out bytes.Buffer
		if e := inspect([]string{kind}, bytes.NewReader(raw), &out); e != nil {
			t.Fatal(e)
		}
		var v inspection
		if e := json.Unmarshal(out.Bytes(), &v); e != nil || v.Version != 1 || v.Kind != kind || v.DocumentFingerprint != domain.CertificateDigest(raw) {
			t.Fatal(v, e)
		}
		return v
	}
	a, b := run("csr", csr), run("certificate", cert)
	if a.IdentityFingerprint != b.IdentityFingerprint || a.DocumentFingerprint == b.DocumentFingerprint || a.NotAfter != "" || b.NotAfter != tpl.NotAfter.Format(time.RFC3339) {
		t.Fatal(a, b)
	}
	for _, tt := range []struct {
		args []string
		raw  []byte
	}{
		{[]string{"certificate"}, csr}, {[]string{"csr"}, cert}, {[]string{"csr"}, append(append([]byte(nil), csr...), 1)},
		{[]string{"csr"}, make([]byte, 4097)}, {[]string{"certificate"}, make([]byte, 8193)},
		{[]string{"csr", "path"}, csr}, {[]string{"sign"}, csr},
	} {
		var out bytes.Buffer
		if e := inspect(tt.args, bytes.NewReader(tt.raw), &out); e == nil || out.Len() != 0 {
			t.Fatal("invalid input produced metadata")
		}
	}
}

func TestWindowsInspectionPublicFixtures(t *testing.T) {
	csrPath, dir := os.Getenv("ORBIREACH_TEST_CSR"), os.Getenv("ORBIREACH_TEST_CERT_DIR")
	if csrPath == "" || dir == "" {
		t.Skip("optional Windows UI fixtures")
	}
	raw, e := os.ReadFile(csrPath)
	if e != nil {
		t.Fatal(e)
	}
	req, e := domain.ParseEnrollmentRequest(raw)
	if e != nil {
		t.Fatal(e)
	}
	pub, e := x509.ParsePKIXPublicKey(req.PublicKeyDER)
	if e != nil {
		t.Fatal(e)
	}
	ca, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	other, e := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if e != nil {
		t.Fatal(e)
	}
	now := time.Now().UTC().Truncate(time.Second)
	root := &x509.Certificate{SerialNumber: big.NewInt(90), Subject: pkix.Name{CommonName: "disposable UI root"}, NotBefore: now.Add(-24 * time.Hour), NotAfter: now.Add(24 * time.Hour), IsCA: true, BasicConstraintsValid: true, KeyUsage: x509.KeyUsageCertSign}
	rootDER, e := x509.CreateCertificate(rand.Reader, root, root, &ca.PublicKey, ca)
	if e != nil {
		t.Fatal(e)
	}
	root, e = x509.ParseCertificate(rootDER)
	if e != nil {
		t.Fatal(e)
	}
	for i, fixture := range []struct {
		name       string
		pub        any
		start, end time.Time
	}{
		{"matching.cer", pub, now.Add(-time.Minute), now.Add(time.Hour)},
		{"expired.cer", pub, now.Add(-time.Hour), now.Add(-time.Minute)},
		{"future.cer", pub, now.Add(time.Hour), now.Add(2 * time.Hour)},
		{"mismatch.cer", &other.PublicKey, now.Add(-time.Minute), now.Add(time.Hour)},
	} {
		tpl := &x509.Certificate{SerialNumber: big.NewInt(int64(i + 91)), Subject: pkix.Name{CommonName: "disposable UI leaf"}, NotBefore: fixture.start, NotAfter: fixture.end, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
		der, e := x509.CreateCertificate(rand.Reader, tpl, root, fixture.pub, ca)
		if e != nil {
			t.Fatal(e)
		}
		if e = os.WriteFile(filepath.Join(dir, fixture.name), der, 0600); e != nil {
			t.Fatal(e)
		}
	}
}
