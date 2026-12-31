package domain

import (
	"crypto/ecdsa"
	"crypto/elliptic"
	"crypto/rand"
	"crypto/x509"
	"math/big"
	"strings"
	"testing"
	"time"
)

func TestDeviceCodeAndParticipantBoundaries(t *testing.T) {
	for _, invalid := range []string{"", "012345678", "12345678", "12345678a", "１２３４５６７８９"} {
		if ValidDeviceCode(invalid) {
			t.Fatalf("accepted invalid code %q", invalid)
		}
	}
	if !ValidDeviceCode("123456789") {
		t.Fatal("valid code denied")
	}
	s := Session{Host: "host", Viewer: "viewer"}
	for actor, peer := range map[string]string{"host": "viewer", "viewer": "host", "other": ""} {
		if s.Peer(actor) != peer || s.Participant(actor) != (peer != "") {
			t.Fatal("participant boundary")
		}
	}
}

func TestCertificateRecordValidityBoundaries(t *testing.T) {
	now := time.Unix(200, 0).UTC()
	r := CertificateRecord{CertificateID: strings.Repeat("a", 64), IdentityID: strings.Repeat("b", 64), NotBefore: now, NotAfter: now.Add(CertificateLifetime)}
	if r.Validate() != nil || !r.ValidAt(now) || r.ValidAt(now.Add(-time.Second)) || r.ValidAt(r.NotAfter) {
		t.Fatal("validity interval")
	}
	for _, mutate := range []func(*CertificateRecord){
		func(r *CertificateRecord) { r.CertificateID = "bad" },
		func(r *CertificateRecord) { r.IdentityID = strings.Repeat("G", 64) },
		func(r *CertificateRecord) { r.NotBefore = time.Time{} },
		func(r *CertificateRecord) { r.NotAfter = r.NotBefore },
		func(r *CertificateRecord) { r.NotAfter = r.NotBefore.Add(CertificateLifetime + time.Second) },
	} {
		bad := r
		mutate(&bad)
		if bad.Validate() == nil || bad.ValidAt(now) {
			t.Fatal("invalid record accepted")
		}
	}
}

func TestDescribeClientCertificatePublicMetadata(t *testing.T) {
	key, err := ecdsa.GenerateKey(elliptic.P256(), rand.Reader)
	if err != nil {
		t.Fatal(err)
	}
	now := time.Unix(1700000000, 0).UTC()
	template := x509.Certificate{SerialNumber: big.NewInt(1), NotBefore: now, NotAfter: now.Add(time.Hour), KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth}}
	der, err := x509.CreateCertificate(rand.Reader, &template, &template, &key.PublicKey, key)
	if err != nil {
		t.Fatal(err)
	}
	record, err := DescribeClientCertificate(der)
	if err != nil || record.CertificateID != CertificateDigest(der) || !record.ValidAt(now) {
		t.Fatal("public certificate metadata", err)
	}
	for _, bad := range [][]byte{nil, make([]byte, 8193), der[:len(der)-1]} {
		if _, err := DescribeClientCertificate(bad); err == nil {
			t.Fatal("invalid DER accepted")
		}
	}
	for _, mutate := range []func(*x509.Certificate){
		func(c *x509.Certificate) { c.IsCA = true; c.BasicConstraintsValid = true },
		func(c *x509.Certificate) { c.KeyUsage = x509.KeyUsageKeyEncipherment },
		func(c *x509.Certificate) { c.ExtKeyUsage = []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth} },
		func(c *x509.Certificate) { c.DNSNames = []string{"example.test"} },
	} {
		bad := template
		mutate(&bad)
		der, err := x509.CreateCertificate(rand.Reader, &bad, &bad, &key.PublicKey, key)
		if err != nil {
			t.Fatal(err)
		}
		if _, err := DescribeClientCertificate(der); err == nil {
			t.Fatal("invalid certificate purpose accepted")
		}
	}
}
